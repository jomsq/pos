using Contracts.Common;
using Contracts.Sales;
using Contracts.Shifts;
using Contracts.Sync;
using Pricing;
using UI.Platform;

namespace Offline;

/// <summary>
/// The desktop's local-first counter operations (<see cref="IOfflineSales"/>). Each call assigns the terminal's own
/// gap-free number from <see cref="ILocalStore"/>, builds the result from the cached catalog with the shared
/// <see cref="Pricing"/> math, persists the operation durably, and queues it for the background <see cref="SyncEngine"/>.
/// </summary>
public sealed class OfflineSales : IOfflineSales
{
    private readonly ILocalStore _store;
    private readonly IOfflineClock _clock;
    private readonly OfflineSaleBuilder _builder;

    public OfflineSales(ILocalStore store, IOfflineClock clock)
    {
        _store = store;
        _clock = clock;
        _builder = new OfflineSaleBuilder(store);
    }

    public async Task<ReceiptDto> RecordSaleAsync(CreateSaleRequest request, CancellationToken cancellationToken = default)
    {
        // Idempotent: a sale already recorded under this id returns its stored receipt without re-queuing.
        var existing = await _store.GetReceiptAsync(request.Id, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        var shift = await RequireOpenShiftAsync(cancellationToken).ConfigureAwait(false);
        var si = await _store.NextSiNumberAsync(cancellationToken).ConfigureAwait(false);
        var context = new OfflineSaleContext(request.Id, si, shift.Number, shift.CashierName, _clock.UtcNow);

        var sale = await _builder.BuildAsync(request, context, cancellationToken).ConfigureAwait(false);

        await _store.EnqueueSaleAsync(
            new SyncOperationDto(request.Id, Seq: 0, SyncOpKind.Sale, Sale: sale.Request),
            $"Sale {sale.Receipt.SiNo}", sale.Receipt.Totals.Total, context.ClientCreatedAt, cancellationToken)
            .ConfigureAwait(false);

        await _store.SaveReceiptAsync(sale.Receipt, shift.Id, cancellationToken).ConfigureAwait(false);
        return sale.Receipt;
    }

    public async Task<ShiftDto> OpenShiftAsync(OpenShiftRequest request, CancellationToken cancellationToken = default)
    {
        var terminal = await _store.GetTerminalAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No cached terminal; cannot open a shift offline.");
        var cashier = await _store.GetCashierAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No current cashier; call SetCashierAsync on PIN login.");

        var number = await _store.NextShiftNumberAsync(cancellationToken).ConfigureAwait(false);
        var openedAt = _clock.UtcNow;
        var openingFloat = CashMath.Total(request.Counts, request.LooseCoins);

        var shift = new ShiftDto(
            Guid.NewGuid(), number, terminal.Id, terminal.Code, cashier.Id, cashier.Name,
            openedAt, ClosedAt: null, openingFloat, ShiftStatus.Open);

        await _store.SetOpenShiftAsync(shift, cancellationToken).ConfigureAwait(false);

        var stamped = new OpenShiftRequest
        {
            Counts = request.Counts,
            LooseCoins = request.LooseCoins,
            Number = number,
            ClientOpenedAt = openedAt,
        };
        await _store.EnqueueAsync(
            new SyncOperationDto(Guid.NewGuid(), Seq: 0, SyncOpKind.OpenShift, OpenShift: stamped),
            $"Open shift {number}", openingFloat, openedAt, cancellationToken).ConfigureAwait(false);

        return shift;
    }

    public Task<ShiftDto?> GetCurrentShiftAsync(CancellationToken cancellationToken = default) =>
        _store.GetOpenShiftAsync(cancellationToken);

    public async Task<XReadingDto> GetLocalXReadingAsync(Guid shiftId, CancellationToken cancellationToken = default)
    {
        var shift = await RequireShiftAsync(shiftId, cancellationToken).ConfigureAwait(false);
        var receipts = await _store.GetShiftReceiptsAsync(shiftId, cancellationToken).ConfigureAwait(false);
        return OfflineReadings.Build(shift, receipts);
    }

    public async Task<CloseShiftResponse> CloseShiftAsync(Guid shiftId, CloseShiftRequest request, CancellationToken cancellationToken = default)
    {
        var reading = await GetLocalXReadingAsync(shiftId, cancellationToken).ConfigureAwait(false);
        var counted = CashMath.Total(request.Counts, request.LooseCoins);
        var variance = CashMath.Variance(counted, reading.ExpectedCash);

        var stamped = new CloseShiftRequest
        {
            Counts = request.Counts,
            LooseCoins = request.LooseCoins,
            FloatLeft = request.FloatLeft,
            Note = request.Note,
            ApprovalToken = null,
            ClientClosedAt = request.ClientClosedAt ?? _clock.UtcNow,
            OfflineApproverId = request.OfflineApproverId,
        };
        await _store.EnqueueAsync(
            new SyncOperationDto(Guid.NewGuid(), Seq: 0, SyncOpKind.CloseShift, CloseShift: stamped),
            $"Close shift {reading.Shift.Number}", counted, stamped.ClientClosedAt!.Value, cancellationToken)
            .ConfigureAwait(false);

        await _store.ClearOpenShiftAsync(cancellationToken).ConfigureAwait(false);
        await _store.ClearHeldSalesAsync(cancellationToken).ConfigureAwait(false);

        return new CloseShiftResponse(reading, counted, variance);
    }

    public async Task<HeldSaleDto> HoldSaleAsync(HoldSaleRequest request, CancellationToken cancellationToken = default)
    {
        var shift = await RequireOpenShiftAsync(cancellationToken).ConfigureAwait(false);
        var cashier = await _store.GetCashierAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No current cashier; call SetCashierAsync on PIN login.");

        var number = await _store.NextHeldNumberAsync(shift.Id, cancellationToken).ConfigureAwait(false);
        var customerName = await ResolveCustomerNameAsync(request.CustomerId, cancellationToken).ConfigureAwait(false);

        var held = new HeldSaleDto(
            request.Id, $"H-{number}", request.CustomerType, request.CustomerId, customerName, request.Note,
            request.Lines.Count, request.Total, _clock.UtcNow, cashier.Name, request.Lines);

        await _store.SaveHeldSaleAsync(held, cancellationToken).ConfigureAwait(false);
        await _store.EnqueueAsync(
            new SyncOperationDto(request.Id, Seq: 0, SyncOpKind.HoldSale, HoldSale: request),
            held.Code, request.Total, _clock.UtcNow, cancellationToken).ConfigureAwait(false);

        return held;
    }

    public Task<IReadOnlyList<HeldSaleDto>> GetHeldSalesAsync(CancellationToken cancellationToken = default) =>
        _store.GetHeldSalesAsync(cancellationToken);

    public async Task DeleteHeldSaleAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _store.DeleteHeldSaleAsync(id, cancellationToken).ConfigureAwait(false);
        await _store.EnqueueAsync(
            new SyncOperationDto(id, Seq: 0, SyncOpKind.DeleteHeldSale, DeleteHeldSaleId: id),
            "Resume/delete held sale", 0m, _clock.UtcNow, cancellationToken).ConfigureAwait(false);
    }

    public Task<ReceiptDto?> GetLastReceiptAsync(CancellationToken cancellationToken = default) =>
        _store.GetLastReceiptAsync(cancellationToken);

    private async Task<ShiftDto> RequireOpenShiftAsync(CancellationToken cancellationToken)
    {
        return await _store.GetOpenShiftAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No open shift; open a shift before selling offline.");
    }

    private async Task<ShiftDto> RequireShiftAsync(Guid shiftId, CancellationToken cancellationToken)
    {
        var shift = await _store.GetOpenShiftAsync(cancellationToken).ConfigureAwait(false);
        if (shift is null || shift.Id != shiftId)
        {
            throw new InvalidOperationException($"Shift {shiftId} is not the open local shift.");
        }

        return shift;
    }

    private async Task<string?> ResolveCustomerNameAsync(Guid? customerId, CancellationToken cancellationToken)
    {
        if (customerId is null)
        {
            return null;
        }

        var customers = await _store.GetCustomersAsync(cancellationToken).ConfigureAwait(false);
        return customers.FirstOrDefault(c => c.Id == customerId.Value)?.Name;
    }
}
