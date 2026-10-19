using Contracts.Common;
using UI.Platform;

namespace UI.Services.Auth;

/// <summary>Sends the counter's terminal key (X-Terminal-Key) when this app has one.</summary>
public sealed class TerminalKeyHandler(ITerminalStore terminals) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var identity = await terminals.GetAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(identity?.Key) && !request.Headers.Contains(PosHeaders.TerminalKey))
        {
            request.Headers.TryAddWithoutValidation(PosHeaders.TerminalKey, identity.Key);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
