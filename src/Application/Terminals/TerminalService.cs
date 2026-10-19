using Application.Common;
using Contracts.Auth;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Application.Terminals;

public interface ITerminalService
{
    Task<IReadOnlyList<TerminalDto>> ListAsync(CancellationToken ct);
    Task<RegisterTerminalResponse> RegisterAsync(Guid id, CancellationToken ct);
    Task<TerminalDto> GetCurrentAsync(string? terminalKey, CancellationToken ct);
    Task<IReadOnlyList<CounterUserDto>> GetCounterUsersAsync(string? terminalKey, CancellationToken ct);
    Task<TerminalDto> UpdateAsync(Guid id, UpdateTerminalRequest request, CancellationToken ct);
}

public sealed class TerminalService(
    IAppDbContext db, ITerminalResolver resolver, ICatalogVersion catalogVersion, ILogger<TerminalService> logger) : ITerminalService
{
    public static TerminalDto ToDto(Terminal t) =>
        new(t.Id, t.Code, t.Name, t.MachineId, t.SerialNo, t.PtuNo, t.PaperWidth, t.PrinterName, t.AutoCut, t.DrawerViaPrinter, t.OwnsSequence);

    public async Task<IReadOnlyList<TerminalDto>> ListAsync(CancellationToken ct)
    {
        var list = await db.Terminals.AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<RegisterTerminalResponse> RegisterAsync(Guid id, CancellationToken ct)
    {
        var terminal = await db.Terminals.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new NotFoundException("Terminal not found.");

        var key = SecureTokens.Create();
        terminal.KeyHash = SecureTokens.Hash(key);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Issued a new key for terminal {TerminalCode}", terminal.Code);
        return new RegisterTerminalResponse(ToDto(terminal), key);
    }

    public async Task<TerminalDto> GetCurrentAsync(string? terminalKey, CancellationToken ct) =>
        ToDto(await resolver.GetByKeyAsync(terminalKey, ct));

    public async Task<IReadOnlyList<CounterUserDto>> GetCounterUsersAsync(string? terminalKey, CancellationToken ct)
    {
        await resolver.GetByKeyAsync(terminalKey, ct);
        return await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.PinHash != null)
            .OrderBy(u => u.Role).ThenBy(u => u.DisplayName)
            .Select(u => new CounterUserDto(u.Id, u.DisplayName, u.Initials, u.Role))
            .ToListAsync(ct);
    }

    public async Task<TerminalDto> UpdateAsync(Guid id, UpdateTerminalRequest request, CancellationToken ct)
    {
        var terminal = await db.Terminals.FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new NotFoundException("Terminal not found.");

        terminal.Name = request.Name.Trim();
        terminal.MachineId = Clean(request.MachineId);
        terminal.SerialNo = Clean(request.SerialNo);
        terminal.PtuNo = Clean(request.PtuNo);
        terminal.PaperWidth = request.PaperWidth;
        terminal.PrinterName = Clean(request.PrinterName);
        terminal.AutoCut = request.AutoCut;
        terminal.DrawerViaPrinter = request.DrawerViaPrinter;
        await catalogVersion.BumpAsync(ct);
        await db.SaveChangesAsync(ct);
        return ToDto(terminal);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
