using Application.Common;
using Contracts.Sales;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Sales;

public interface IReceiptBuilder
{
    Task<ReceiptDto> BuildAsync(Guid saleId, CancellationToken ct);

    /// <summary>The BIR header printed on receipts and slips at a terminal: store settings plus the terminal's ids.</summary>
    Task<ReceiptHeaderDto> HeaderAsync(Domain.Entities.Terminal terminal, CancellationToken ct);
}

public sealed class ReceiptBuilder(IAppDbContext db) : IReceiptBuilder
{
    public async Task<ReceiptDto> BuildAsync(Guid saleId, CancellationToken ct)
    {
        var sale = await db.Sales.AsNoTracking()
            .Include(s => s.Lines)
            .Include(s => s.Payments)
            .Include(s => s.Terminal)
            .Include(s => s.Cashier)
            .Include(s => s.Customer)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == saleId, ct)
            ?? throw new NotFoundException("Sale not found.");

        var terminal = sale.Terminal!;
        var header = await HeaderAsync(terminal, ct);

        var lines = sale.Lines.OrderBy(l => l.LineNo).Select(l => new ReceiptLineDto(
            l.NameSnapshot, l.Qty, l.Unit, l.RetailPrice, l.UnitPrice, l.LineTotal, l.TierName,
            CartCalculator.LineTotal(l.Qty, l.RetailPrice) - l.LineTotal)).ToList();

        var totals = new CartTotalsDto(
            sale.UnitCount, sale.LineCount, sale.RetailGross, sale.TierSavings, sale.LessVat, sale.DiscountAmount,
            sale.VatableSales, sale.VatAmount, sale.VatExemptSales, sale.ZeroRatedSales, sale.Total, sale.CustomerSavings);

        var payments = sale.Payments.OrderBy(p => p.Id).Select(p => new PaymentDto(
            p.Method, p.Amount, p.Tendered, p.Change, p.ReferenceNo, p.ApprovalCode, p.CardLast4)).ToList();

        return new ReceiptDto(
            sale.Id, CashMath.FormatSiNo(sale.SiNumber), terminal.Code, sale.Cashier?.DisplayName ?? "", sale.CreatedAt,
            sale.CustomerType, sale.Customer?.Name, lines, totals, payments, sale.Change, sale.DiscountKind,
            sale.DiscountIdNumber, sale.DiscountIdName, sale.ReprintCount, header, sale.DiscountIdType);
    }

    public async Task<ReceiptHeaderDto> HeaderAsync(Domain.Entities.Terminal terminal, CancellationToken ct)
    {
        var settings = await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id).FirstAsync(ct);
        return new ReceiptHeaderDto(
            settings.StoreName, settings.OperatorName, settings.Address, settings.VatRegTin,
            terminal.MachineId, terminal.SerialNo, terminal.PtuNo,
            settings.PosProviderName, settings.AccreditationNo, settings.ReceiptFooter);
    }
}
