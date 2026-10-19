using Application.Common;
using Application.Shifts;
using Contracts.Common;
using Contracts.EServices;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Application.EServices;

public interface IWalletService
{
    Task<IReadOnlyList<WalletDto>> ListAsync(CancellationToken ct);

    /// <summary>Top-up, withdrawal or correction. Needs ManageWallets (Pin: a WalletAdjust token for at least |Delta|).</summary>
    Task<WalletMovementDto> ChangeAsync(WalletKind kind, WalletChangeRequest request, CancellationToken ct);

    /// <summary>Newest first. Needs ManageWallets not Denied.</summary>
    Task<PagedResult<WalletMovementDto>> MovementsAsync(WalletKind kind, int page, int pageSize, CancellationToken ct);
}

public sealed class WalletService(
    IAppDbContext db,
    ICurrentUser currentUser,
    IPermissionService permissions,
    TimeProvider clock,
    ILogger<WalletService> logger) : IWalletService
{
    public const int MaxPageSize = 200;

    public async Task<IReadOnlyList<WalletDto>> ListAsync(CancellationToken ct)
    {
        var settings = await EServiceSettingsStore.GetAsync(db, ct);
        var wallets = await db.Wallets.AsNoTracking().OrderBy(w => w.Kind).ToListAsync(ct);
        return wallets.OrderBy(w => w.Kind).Select(w => EServiceRules.ToDto(w, settings)).ToList();
    }

    public async Task<WalletMovementDto> ChangeAsync(WalletKind kind, WalletChangeRequest request, CancellationToken ct)
    {
        var mode = await permissions.RequireNotDeniedAsync(PermissionKey.ManageWallets, ct);
        var note = request.Note?.Trim() ?? "";
        if (note.Length is < 2 or > 200)
        {
            throw new BadRequestException("note", "Add a note (2 to 200 characters).");
        }

        if (request.Type == WalletMovementType.Transaction)
        {
            throw new BadRequestException("type", "Pick top-up, withdraw or correction.");
        }

        if (request.Amount < 0 || (request.Type != WalletMovementType.Correction && request.Amount <= 0))
        {
            throw new BadRequestException("amount", "Enter an amount above zero.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var wallet = await db.LockWalletAsync(kind, ct) ?? throw new NotFoundException("Wallet not found.");
        var delta = request.Type switch
        {
            WalletMovementType.TopUp => request.Amount,
            WalletMovementType.Withdraw => -request.Amount,
            _ => request.Amount - wallet.Balance,
        };
        var after = wallet.Balance + delta;
        if (after < 0)
        {
            throw new BadRequestException("amount", $"The {wallet.Name} has only {EServiceRules.Peso(wallet.Balance)}.");
        }

        var approval = mode == PermissionMode.Allowed
            ? null
            : await permissions.AuthorizeAsync(PermissionKey.ManageWallets, request.ApprovalToken, null, Math.Abs(delta), ct);

        var now = clock.GetUtcNow().UtcDateTime;
        wallet.Balance = after;
        wallet.UpdatedAt = now;
        var movement = new WalletMovement
        {
            Id = Guid.CreateVersion7(),
            WalletId = wallet.Id,
            Kind = wallet.Kind,
            Type = request.Type,
            Delta = delta,
            BalanceAfter = after,
            Note = note,
            ById = currentUser.UserId,
            ApprovedById = approval?.ApproverId,
            ApprovalEventId = approval?.Id,
            CreatedAt = now,
        };
        db.WalletMovements.Add(movement);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Wallet {Kind} {Type} {Delta} → {Balance} by {UserId}", kind, request.Type, delta, after, currentUser.UserId);
        return await Project(db.WalletMovements.AsNoTracking().Where(m => m.Id == movement.Id)).FirstAsync(ct);
    }

    public async Task<PagedResult<WalletMovementDto>> MovementsAsync(WalletKind kind, int page, int pageSize, CancellationToken ct)
    {
        await permissions.RequireNotDeniedAsync(PermissionKey.ManageWallets, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = db.WalletMovements.AsNoTracking().Where(m => m.Kind == kind);
        var total = await query.CountAsync(ct);
        var items = await Project(query.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(ct);
        return new PagedResult<WalletMovementDto>(items, total, page, pageSize);
    }

    private static IQueryable<WalletMovementDto> Project(IQueryable<WalletMovement> query) =>
        query.Select(m => new WalletMovementDto(m.Id, m.Kind, m.Type, m.Delta, m.BalanceAfter, m.Note, m.RefNo, m.CreatedAt, m.By!.DisplayName));
}
