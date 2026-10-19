using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;
using UI.Platform;

namespace Desktop.Services;

/// <summary>
/// Saves a file to the user's Downloads folder (never overwriting: "name (1).csv"), then opens it with the default
/// app (Excel for CSV). macOS needs the com.apple.security.files.downloads.read-write entitlement.
/// </summary>
public sealed class DesktopFileSaver : IFileSaver
{
    public async Task<FileSaveResult> SaveAsync(string fileName, string contentType, byte[] bytes, CancellationToken cancellationToken = default)
    {
        try
        {
            var folder = DownloadsFolder();
            Directory.CreateDirectory(folder);
            var path = UniquePath(folder, SafeName(fileName));
            await File.WriteAllBytesAsync(path, bytes, cancellationToken);

            try
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                    Launcher.Default.OpenAsync(new OpenFileRequest(Path.GetFileName(path), new ReadOnlyFile(path, contentType))));
            }
            catch (Exception)
            {
                // Saved is what matters; opening is a convenience (no app for .csv, sandbox refusal).
            }

            return new FileSaveResult(true, path);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new FileSaveResult(false, Error: ex.Message);
        }
    }

    private static string DownloadsFolder()
    {
#if MACCATALYST
        // Inside the sandbox this is the container's Downloads link to ~/Downloads (granted by the entitlement).
        var urls = Foundation.NSFileManager.DefaultManager.GetUrls(Foundation.NSSearchPathDirectory.DownloadsDirectory, Foundation.NSSearchPathDomain.User);
        if (urls.Length > 0 && urls[0].Path is { Length: > 0 } macPath)
        {
            return macPath;
        }
#endif
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    /// <summary>Only the file name from the server: no folders, no characters Windows rejects.</summary>
    private static string SafeName(string name)
    {
        var file = Path.GetFileName(name.Replace('\\', '/'));
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            file = file.Replace(c, '_');
        }

        return string.IsNullOrWhiteSpace(file) ? "download.csv" : file;
    }

    private static string UniquePath(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 1; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{stem} ({i}){ext}");
        }

        return path;
    }
}
