using System.Net;
using System.Net.Http.Headers;

namespace UI.Services.Auth;

/// <summary>Adds the Bearer token, refreshes once on 401 and retries the request.</summary>
public sealed class AuthHandler(TokenService tokens) : DelegatingHandler
{
    private static readonly string[] AnonymousPaths = ["api/auth/login", "api/auth/pin-login", "api/auth/refresh"];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.IsAbsoluteUri == true ? request.RequestUri.AbsolutePath.TrimStart('/') : request.RequestUri?.OriginalString.TrimStart('/') ?? "";
        if (AnonymousPaths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            return await base.SendAsync(request, cancellationToken);
        }

        byte[]? body = null;
        HttpContentHeaders? contentHeaders = null;
        if (request.Content is not null)
        {
            body = await request.Content.ReadAsByteArrayAsync(cancellationToken);
            contentHeaders = request.Content.Headers;
            request.Content = CopyContent(body, contentHeaders);
        }

        var stored = await tokens.GetAsync(cancellationToken);
        var access = stored?.AccessToken;
        if (access is null && stored is not null)
        {
            access = await tokens.RefreshAsync(null, cancellationToken);
        }

        if (access is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        }

        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized || stored is null)
        {
            return response;
        }

        var fresh = await tokens.RefreshAsync(access, cancellationToken);
        if (fresh is null)
        {
            return response;
        }

        response.Dispose();
        using var retry = new HttpRequestMessage(request.Method, request.RequestUri);
        foreach (var header in request.Headers)
        {
            retry.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fresh);
        if (body is not null && contentHeaders is not null)
        {
            retry.Content = CopyContent(body, contentHeaders);
        }

        return await base.SendAsync(retry, cancellationToken);
    }

    private static ByteArrayContent CopyContent(byte[] body, HttpContentHeaders headers)
    {
        var content = new ByteArrayContent(body);
        foreach (var header in headers)
        {
            content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        return content;
    }
}
