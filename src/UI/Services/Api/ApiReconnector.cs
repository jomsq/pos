namespace UI.Services.Api;

/// <summary>
/// Once an API call fails to reach the server, nothing else may call the API again (checkout and sync wait for
/// "online"), so this polls <c>GET api/health</c> every few seconds until the server answers, then reports it
/// reachable. One loop at a time; it stops when the server answers or the app shuts down.
/// </summary>
public sealed class ApiReconnector : IDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly ApiHealth _health;
    private readonly Func<CancellationToken, Task<bool>> _probe;
    private readonly TimeSpan _interval;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _gate = new();
    private bool _running;

    public ApiReconnector(ApiHealth health, IHttpClientFactory httpFactory)
        : this(health, ct => ProbeAsync(httpFactory, ct), DefaultInterval)
    {
    }

    /// <param name="probe">True when the server answered at all.</param>
    public ApiReconnector(ApiHealth health, Func<CancellationToken, Task<bool>> probe, TimeSpan interval)
    {
        _health = health;
        _probe = probe;
        _interval = interval;
        _health.Changed += OnHealthChanged;
        if (!_health.IsReachable)
        {
            Start();
        }
    }

    public void Dispose()
    {
        _health.Changed -= OnHealthChanged;

        // Cancel without disposing: the loop may still read the token after this returns.
        _lifetime.Cancel();
    }

    private void OnHealthChanged()
    {
        if (!_health.IsReachable)
        {
            Start();
        }
    }

    private void Start()
    {
        lock (_gate)
        {
            if (_running || _lifetime.IsCancellationRequested)
            {
                return;
            }

            _running = true;
        }

        _ = RunAsync(_lifetime.Token);
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(_interval, ct).ConfigureAwait(false);
                if (!_health.IsReachable && await SafeProbeAsync(ct).ConfigureAwait(false))
                {
                    _health.ReportReachable();
                }

                // Decide under the lock so a failure reported right now either keeps this loop going or
                // starts a new one, never neither.
                lock (_gate)
                {
                    if (_health.IsReachable || ct.IsCancellationRequested)
                    {
                        _running = false;
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                _running = false;
            }
        }
    }

    private async Task<bool> SafeProbeAsync(CancellationToken ct)
    {
        try
        {
            return await _probe(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    // Any HTTP response means the server is up; an older API without /api/health answers 404, which counts.
    private static async Task<bool> ProbeAsync(IHttpClientFactory httpFactory, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            var client = httpFactory.CreateClient(ApiClients.Anonymous);
            using var response = await client.GetAsync("api/health", HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            return true;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
