using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Application.Common;

public interface ITerminalResolver
{
    /// <summary>The active terminal for a raw X-Terminal-Key value; 401 when missing or unknown.</summary>
    Task<Terminal> GetByKeyAsync(string? terminalKey, CancellationToken ct);

    /// <summary>The terminal of the current request: from the token, else from the X-Terminal-Key header.</summary>
    Task<Terminal> GetCurrentAsync(CancellationToken ct);
}

public sealed class TerminalResolver(IAppDbContext db, ICurrentUser currentUser) : ITerminalResolver
{
    public async Task<Terminal> GetByKeyAsync(string? terminalKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(terminalKey))
        {
            throw new UnauthorizedException("This counter is not registered (missing terminal key).");
        }

        var hash = SecureTokens.Hash(terminalKey.Trim());
        return await db.Terminals.FirstOrDefaultAsync(t => t.KeyHash == hash && t.IsActive, ct)
            ?? throw new UnauthorizedException("This counter is not registered (unknown terminal key).");
    }

    public async Task<Terminal> GetCurrentAsync(CancellationToken ct)
    {
        if (currentUser.TokenTerminalId is { } id)
        {
            var terminal = await db.Terminals.FirstOrDefaultAsync(t => t.Id == id && t.IsActive, ct);
            if (terminal is not null)
            {
                return terminal;
            }
        }

        if (!string.IsNullOrWhiteSpace(currentUser.TerminalKey))
        {
            return await GetByKeyAsync(currentUser.TerminalKey, ct);
        }

        throw new BadRequestException("terminal", "This action needs a counter. Sign in with a PIN on a registered counter.");
    }
}
