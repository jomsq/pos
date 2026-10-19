using Contracts.Common;

namespace Application.Common;

/// <summary>The signed-in user of the current request.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid UserId { get; }
    UserRole Role { get; }

    /// <summary>Terminal from the token (PIN login) or from the X-Terminal-Key header.</summary>
    Guid? TokenTerminalId { get; }

    string? TerminalKey { get; }
}
