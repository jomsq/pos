namespace Application.Common;

/// <summary>An expected error that the API turns into ProblemDetails with the given status.</summary>
public abstract class AppException(int statusCode, string title, string? detail) : Exception(detail ?? title)
{
    public int StatusCode { get; } = statusCode;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
}

public sealed class NotFoundException(string detail) : AppException(404, "Not found", detail);

public sealed class ConflictException(string detail) : AppException(409, "Conflict", detail);

public sealed class ForbiddenException(string detail) : AppException(403, "Forbidden", detail);

public sealed class UnauthorizedException(string detail) : AppException(401, "Unauthorized", detail);

public sealed class LockedException(string detail, DateTime lockedUntil) : AppException(423, "Locked", detail)
{
    public DateTime LockedUntil { get; } = lockedUntil;
}

/// <summary>A business rule failed for a specific field (400 with an errors dictionary).</summary>
public sealed class BadRequestException : AppException
{
    public BadRequestException(string field, string message)
        : base(400, "One or more validation errors occurred.", message)
    {
        Errors = new Dictionary<string, string[]> { [field] = [message] };
    }

    /// <summary>Several fields at once, e.g. every failing row of an import keyed "line N".</summary>
    public BadRequestException(IReadOnlyDictionary<string, string[]> errors, string message)
        : base(400, "One or more validation errors occurred.", message)
    {
        Errors = errors;
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}
