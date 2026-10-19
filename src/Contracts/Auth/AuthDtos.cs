using System.ComponentModel.DataAnnotations;
using Contracts.Common;

namespace Contracts.Auth;

public sealed record LoginRequest(
    [property: Required, EmailAddress] string Email,
    [property: Required] string Password);

public sealed record PinLoginRequest(
    [property: Required] Guid UserId,
    [property: Required, RegularExpression("^[0-9]{4}$")] string Pin);

public sealed record RefreshRequest([property: Required] string RefreshToken);

public sealed record LogoutRequest([property: Required] string RefreshToken);

public sealed record UserInfo(Guid Id, string DisplayName, string Initials, UserRole Role);

public sealed record AuthResponse(string AccessToken, string RefreshToken, DateTime ExpiresAt, UserInfo User);

/// <summary>A person shown as a tile on the counter login screen.</summary>
public sealed record CounterUserDto(Guid Id, string DisplayName, string Initials, UserRole Role);

public sealed record TerminalDto(
    Guid Id,
    string Code,
    string Name,
    string? MachineId,
    string? SerialNo,
    string? PtuNo,
    PaperWidth PaperWidth,
    string? PrinterName,
    bool AutoCut,
    bool DrawerViaPrinter,
    bool OwnsSequence = false);

public sealed record RegisterTerminalResponse(TerminalDto Terminal, string TerminalKey);

public sealed record UpdateTerminalRequest(
    [property: Required, StringLength(80)] string Name,
    [property: StringLength(40)] string? MachineId,
    [property: StringLength(40)] string? SerialNo,
    [property: StringLength(40)] string? PtuNo,
    PaperWidth PaperWidth,
    [property: StringLength(200)] string? PrinterName,
    bool AutoCut,
    bool DrawerViaPrinter);

/// <summary>Manager or owner approves an action at the counter by entering their PIN.</summary>
public sealed record ApprovalRequest(
    ApprovalAction Action,
    [property: Required] Guid ApproverId,
    [property: Required, RegularExpression("^[0-9]{4}$")] string Pin,
    [property: StringLength(200)] string? Reason,
    decimal? Amount,
    [property: StringLength(500)] string? Context);

/// <summary>Single-use token, valid for a short time, passed to the endpoint that performs the action.</summary>
public sealed record ApprovalResponse(string ApprovalToken, DateTime ExpiresAt, string ApproverName);
