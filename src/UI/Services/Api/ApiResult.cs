using System.Net;

namespace UI.Services.Api;

public enum ApiStatus
{
    Ok,

    /// <summary>204: the call worked but there is nothing (no open shift, no last sale).</summary>
    NoContent,

    NotFound,

    /// <summary>400 with field errors.</summary>
    Invalid,

    Unauthorized,
    Forbidden,
    Conflict,

    /// <summary>423: e.g. PIN locked after too many attempts.</summary>
    Locked,

    /// <summary>The API could not be reached (no network, server down, timeout).</summary>
    Offline,

    /// <summary>Any other failure (5xx, unexpected response).</summary>
    Error,

    Cancelled,
}

/// <summary>Body of an RFC 7807 error response.</summary>
public sealed record Problem(string? Title, string? Detail, IReadOnlyDictionary<string, string[]> Errors)
{
    public static readonly Problem Empty = new(null, null, new Dictionary<string, string[]>());

    /// <summary>Errors for a field; the key match ignores case so "name" and "Name" both work.</summary>
    public IReadOnlyList<string> For(string field) =>
        Errors.FirstOrDefault(e => string.Equals(e.Key, field, StringComparison.OrdinalIgnoreCase)).Value ?? [];

    public string? Message => !string.IsNullOrWhiteSpace(Detail) ? Detail : Title;
}

/// <summary>Result of an API call that lets a page show loading, error, empty and offline states.</summary>
public sealed record ApiResult<T>(ApiStatus Status, T? Value, Problem Problem, HttpStatusCode? HttpStatus = null)
{
    public bool IsOk => Status == ApiStatus.Ok && Value is not null;

    public bool IsOffline => Status == ApiStatus.Offline;

    public static ApiResult<T> Success(T value) => new(ApiStatus.Ok, value, Problem.Empty, HttpStatusCode.OK);

    public static ApiResult<T> Fail(ApiStatus status, Problem? problem = null, HttpStatusCode? http = null) =>
        new(status, default, problem ?? Problem.Empty, http);
}

/// <summary>Result of a call without a response body.</summary>
public sealed record ApiResult(ApiStatus Status, Problem Problem, HttpStatusCode? HttpStatus = null)
{
    public bool IsOk => Status is ApiStatus.Ok or ApiStatus.NoContent;

    public static ApiResult Success() => new(ApiStatus.Ok, Problem.Empty);
}
