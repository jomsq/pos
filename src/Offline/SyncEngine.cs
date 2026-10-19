using System.Globalization;
using Contracts.Catalog;
using Contracts.Sync;
using UI.Platform;

namespace Offline;

/// <summary>Tuning for <see cref="SyncEngine"/>. The defaults suit production; tests pass a null interval.</summary>
public sealed record SyncEngineOptions
{
    /// <summary>How many operations to send per batch.</summary>
    public int BatchSize { get; init; } = 50;

    /// <summary>How often the background loop tries to sync, or null to run no background loop (tests drive it).</summary>
    public TimeSpan? AutoSyncInterval { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Attempts for a single batch post before giving up this round (transient failures).</summary>
    public int MaxBatchAttempts { get; init; } = 3;

    /// <summary>Base delay between batch attempts; grows linearly with the attempt number.</summary>
    public TimeSpan RetryBackoff { get; init; } = TimeSpan.FromMilliseconds(250);
}

/// <summary>
/// The offline sync engine the desktop host binds to <see cref="ISyncService"/>. It pulls the catalog snapshot,
/// diffs price changes, and drains the local operation queue FIFO in batches, applying each op's result.
/// <para>
/// Thread-safety: a single semaphore serialises whole sync rounds (the background loop and a "Retry now" tap can
/// never overlap). State is swapped under a lock and the <see cref="Changed"/> event is raised outside it.
/// </para>
/// </summary>
public sealed class SyncEngine : ISyncService, IAsyncDisposable
{
    private readonly ILocalStore _store;
    private readonly Func<string, CancellationToken, Task<CatalogSnapshotDto?>> _pullCatalog;
    private readonly Func<SyncBatchRequest, CancellationToken, Task<SyncBatchResultDto?>> _postBatch;
    private readonly IOfflineClock _clock;
    private readonly Func<CancellationToken, Task<bool>> _isOnline;
    private readonly SyncEngineOptions _options;

    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private readonly object _stateLock = new();
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _loop;

    private SyncState _state = new(SyncPhase.Idle, 0, null, false, [], []);

    public SyncEngine(
        ILocalStore store,
        Func<string, CancellationToken, Task<CatalogSnapshotDto?>> pullCatalog,
        Func<SyncBatchRequest, CancellationToken, Task<SyncBatchResultDto?>> postBatch,
        IOfflineClock clock,
        Func<CancellationToken, Task<bool>> isOnline,
        SyncEngineOptions? options = null)
    {
        _store = store;
        _pullCatalog = pullCatalog;
        _postBatch = postBatch;
        _clock = clock;
        _isOnline = isOnline;
        _options = options ?? new SyncEngineOptions();
    }

    public SyncState State
    {
        get
        {
            lock (_stateLock)
            {
                return _state;
            }
        }
    }

    public event Action? Changed;

    public async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        await RefreshStateFromStoreAsync(SyncPhase.Idle, cancellationToken).ConfigureAwait(false);

        if (await SafeIsOnlineAsync(cancellationToken).ConfigureAwait(false))
        {
            await SyncNowAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_options.AutoSyncInterval is { } interval)
        {
            _loop = Task.Run(() => BackgroundLoopAsync(interval, _lifetime.Token), _lifetime.Token);
        }
    }

    public async Task SyncNowAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var token = linked.Token;

        await _syncGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!await SafeIsOnlineAsync(token).ConfigureAwait(false))
            {
                // Offline: never mark anything; just reflect the phase and the current pending count.
                await RefreshStateFromStoreAsync(SyncPhase.Offline, token).ConfigureAwait(false);
                return;
            }

            SetPhase(SyncPhase.Syncing);
            await PullCatalogAsync(token).ConfigureAwait(false);
            await DrainQueueAsync(token).ConfigureAwait(false);

            await RefreshStateFromStoreAsync(SyncPhase.Idle, token, markSynced: true).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Transient failure: stay put, surface the error phase, mark nothing.
            await RefreshStateFromStoreAsync(SyncPhase.Error, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _syncGate.Release();
        }
    }

    public async Task<IReadOnlyList<PendingOp>> GetPendingAsync(CancellationToken cancellationToken = default)
    {
        var pending = await _store.GetPendingAsync(cancellationToken).ConfigureAwait(false);
        return pending
            .Select(q => new PendingOp(q.Operation.ClientId, q.Operation.Seq, q.Operation.Kind, q.Label, q.Amount, q.CreatedAt))
            .ToList();
    }

    public void AcknowledgePriceChanges()
    {
        // Clear in memory at once for a snappy UI; persist the clear in the background.
        lock (_stateLock)
        {
            _state = _state with { PriceChanges = [] };
        }

        RaiseChanged();
        _ = Task.Run(async () =>
        {
            try
            {
                await _store.ClearPriceChangesAsync(_lifetime.Token).ConfigureAwait(false);
            }
            catch
            {
                // Best effort; the next pull re-raises any still-unacknowledged changes.
            }
        });
    }

    // --- Internals ----------------------------------------------------------

    private async Task PullCatalogAsync(CancellationToken token)
    {
        var mark = await _store.GetSyncMarkAsync(token).ConfigureAwait(false);
        var snapshot = await _pullCatalog(mark.Version.ToString(CultureInfo.InvariantCulture), token).ConfigureAwait(false);
        if (snapshot is null)
        {
            return;
        }

        var changes = await DiffPricesAsync(snapshot, token).ConfigureAwait(false);
        await _store.SaveCatalogAsync(snapshot, token).ConfigureAwait(false);
        if (changes.Count > 0)
        {
            await _store.AddPriceChangesAsync(changes, token).ConfigureAwait(false);
        }
    }

    /// <summary>Compares each incoming product's retail and tier prices to the cached ones.</summary>
    private async Task<IReadOnlyList<PriceChangeDto>> DiffPricesAsync(CatalogSnapshotDto snapshot, CancellationToken token)
    {
        var changes = new List<PriceChangeDto>();
        foreach (var incoming in snapshot.Products)
        {
            var cached = await _store.GetProductAsync(incoming.Id, token).ConfigureAwait(false);
            if (cached is null)
            {
                continue; // A brand-new product is not a "price changed while offline" event.
            }

            if (cached.RetailPrice != incoming.RetailPrice)
            {
                changes.Add(new PriceChangeDto(incoming.Id, incoming.Name, "Retail", cached.RetailPrice, incoming.RetailPrice));
            }

            foreach (var tier in incoming.Tiers)
            {
                var old = cached.Tiers.FirstOrDefault(t => string.Equals(t.Name, tier.Name, StringComparison.OrdinalIgnoreCase));
                if (old is not null && old.Price != tier.Price)
                {
                    changes.Add(new PriceChangeDto(incoming.Id, incoming.Name, tier.Name, old.Price, tier.Price));
                }
            }
        }

        return changes;
    }

    private async Task DrainQueueAsync(CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var pending = await _store.GetPendingAsync(token).ConfigureAwait(false);
            if (pending.Count == 0)
            {
                return;
            }

            var batch = pending.Take(_options.BatchSize).ToList();
            var request = new SyncBatchRequest(batch.Select(q => q.Operation).ToList());

            var result = await PostWithRetryAsync(request, token).ConfigureAwait(false);
            var byId = result.Results.ToDictionary(r => r.ClientId);

            foreach (var op in batch)
            {
                if (!byId.TryGetValue(op.Operation.ClientId, out var r))
                {
                    continue; // Server did not answer for this op; leave it pending for the next round.
                }

                switch (r.Status)
                {
                    case SyncOpStatus.Accepted:
                    case SyncOpStatus.AlreadyApplied:
                        await _store.MarkDoneAsync(op.Operation.ClientId, token).ConfigureAwait(false);
                        break;
                    case SyncOpStatus.Rejected:
                        await _store.MarkRejectedAsync(op.Operation.ClientId, r.Message ?? "Rejected", token).ConfigureAwait(false);
                        break;
                }
            }

            // If nothing in this batch advanced, stop to avoid a tight loop on un-answered ops.
            if (!batch.Any(op => byId.ContainsKey(op.Operation.ClientId)))
            {
                return;
            }
        }
    }

    private async Task<SyncBatchResultDto> PostWithRetryAsync(SyncBatchRequest request, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var result = await _postBatch(request, token).ConfigureAwait(false);
                if (result is not null)
                {
                    return result;
                }
            }
            catch when (attempt < _options.MaxBatchAttempts)
            {
                // fall through to backoff
            }

            if (attempt >= _options.MaxBatchAttempts)
            {
                throw new SyncTransientException("Batch post failed after retries.");
            }

            await Task.Delay(_options.RetryBackoff * attempt, token).ConfigureAwait(false);
        }
    }

    private async Task BackgroundLoopAsync(TimeSpan interval, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, token).ConfigureAwait(false);
                await SyncNowAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // SyncNowAsync already captured the error into state; keep looping.
            }
        }
    }

    private async Task<bool> SafeIsOnlineAsync(CancellationToken token)
    {
        try
        {
            return await _isOnline(token).ConfigureAwait(false);
        }
        catch
        {
            return false;
        }
    }

    private async Task RefreshStateFromStoreAsync(SyncPhase phase, CancellationToken token, bool markSynced = false)
    {
        var pending = await _store.GetPendingAsync(token).ConfigureAwait(false);
        var rejected = await _store.GetRejectedMessagesAsync(token).ConfigureAwait(false);
        var priceChanges = await _store.GetPriceChangesAsync(token).ConfigureAwait(false);
        var terminal = await _store.GetTerminalAsync(token).ConfigureAwait(false);
        var settings = await _store.GetSettingsAsync(token).ConfigureAwait(false);
        var catalogReady = terminal is not null && settings is not null;

        DateTime? lastSyncAt;
        if (markSynced)
        {
            var version = await _store.GetCatalogVersionAsync(token).ConfigureAwait(false);
            lastSyncAt = _clock.UtcNow;
            await _store.SetSyncMarkAsync(version, lastSyncAt.Value, token).ConfigureAwait(false);
        }
        else
        {
            lastSyncAt = (await _store.GetSyncMarkAsync(token).ConfigureAwait(false)).LastSyncAt;
        }

        SetState(new SyncState(phase, pending.Count, lastSyncAt, catalogReady, rejected, priceChanges));
    }

    private void SetPhase(SyncPhase phase)
    {
        lock (_stateLock)
        {
            _state = _state with { Phase = phase };
        }

        RaiseChanged();
    }

    private void SetState(SyncState state)
    {
        lock (_stateLock)
        {
            _state = state;
        }

        RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke();

    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch
            {
                // ignore shutdown races
            }
        }

        _lifetime.Dispose();
        _syncGate.Dispose();
    }
}

/// <summary>A transient sync failure (network/offline). Signals the round to stop without marking ops.</summary>
public sealed class SyncTransientException(string message) : Exception(message);
