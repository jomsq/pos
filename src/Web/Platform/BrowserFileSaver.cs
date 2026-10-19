using Microsoft.JSInterop;
using UI.Platform;

namespace Web.Platform;

/// <summary>Saves a file through the browser: a Blob URL and a temporary download link (pos-web.js saveFile).</summary>
public sealed class BrowserFileSaver(WebJs js) : IFileSaver
{
    public async Task<FileSaveResult> SaveAsync(string fileName, string contentType, byte[] bytes, CancellationToken cancellationToken = default)
    {
        try
        {
            var module = await js.Web;

            // byte[] crosses to JS as a Uint8Array without base64.
            var ok = await module.InvokeAsync<bool>("saveFile", cancellationToken, fileName, contentType, bytes);
            return ok ? FileSaveResult.Ok : new FileSaveResult(false, Error: "download blocked");
        }
        catch (JSException ex)
        {
            return new FileSaveResult(false, Error: ex.Message);
        }
    }
}
