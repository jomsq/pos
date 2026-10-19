namespace UI.Platform;

/// <summary>
/// Saves a downloaded file (CSV export, import template) for the user.
/// Web: a Blob download through the browser. Desktop: written to the user's Downloads folder, then opened.
/// </summary>
public interface IFileSaver
{
    Task<FileSaveResult> SaveAsync(string fileName, string contentType, byte[] bytes, CancellationToken cancellationToken = default);
}

/// <summary>Location is the saved path on desktop (null on web, where the browser decides).</summary>
public sealed record FileSaveResult(bool Succeeded, string? Location = null, string? Error = null)
{
    public static readonly FileSaveResult Ok = new(true);
}
