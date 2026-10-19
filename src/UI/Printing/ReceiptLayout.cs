using Contracts.Common;
using Contracts.EServices;
using Contracts.Sales;
using Contracts.Shifts;
using Microsoft.Extensions.Localization;
using UI.Resources;
using UI.Services;

namespace UI.Printing;

/// <summary>
/// Lays out BIR sales invoices and shift readings as <see cref="ReceiptDocument"/>s.
/// The same document is printed as ESC/POS text (desktop), printed by the browser (web), and previewed on screen.
/// </summary>
public sealed class ReceiptLayout(IStringLocalizer<Strings> l)
{
    private static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;

    public ReceiptDocument BuildReceipt(ReceiptDto receipt, PaperWidth width, bool reprint, decimal vatRate = 0.12m)
    {
        var cols = ReceiptDocument.ColumnsFor(width);
        var h = receipt.Header;
        var lines = new List<ReceiptLine>();

        if (reprint)
        {
            lines.Add(new ReceiptLine(ReceiptLineKind.Boxed, l["Receipt.Reprint"], Align: ReceiptAlign.Center, Bold: true));
        }

        AddHeader(lines, h);

        lines.Add(Separator());
        lines.Add(Center(l["Receipt.SalesInvoice"], bold: true));
        lines.Add(Pair(l["Receipt.SiNo"], receipt.SiNo));
        lines.Add(Pair(l["Receipt.Date"], Fmt.ReceiptDate(receipt.CreatedAt)));
        lines.Add(Pair(l["Receipt.Cashier"], receipt.CashierName + " · " + receipt.TerminalCode));
        lines.Add(Separator());

        foreach (var item in receipt.Lines)
        {
            lines.Add(Text(item.Name));
            lines.Add(Pair(Fmt.Qty(item.Qty) + " " + item.Unit + " x " + Fmt.Amount(item.UnitPrice), Fmt.Amount(item.LineTotal)));
            if (!string.IsNullOrEmpty(item.TierName))
            {
                var tier = item.Savings > 0
                    ? l["Receipt.TierSave", item.TierName, Fmt.Amount(item.Savings)].Value
                    : item.TierName;
                lines.Add(Text(" " + tier));
            }
        }

        var t = receipt.Totals;
        lines.Add(Separator());
        lines.Add(Pair(width == PaperWidth.Mm80 ? l["Receipt.NoOfItems"] : l["Receipt.Items"], Fmt.Qty(t.UnitCount)));
        lines.Add(Pair(l["Receipt.TotalAtRetail"], Fmt.Amount(t.RetailGross)));
        if (t.TierSavings != 0)
        {
            lines.Add(Pair(l["Receipt.TierSavings"], "-" + Fmt.Amount(t.TierSavings)));
        }

        if (t.LessVat != 0)
        {
            lines.Add(Pair(l["Receipt.LessVat"], "-" + Fmt.Amount(t.LessVat)));
        }

        if (t.DiscountAmount != 0)
        {
            var label = receipt.DiscountKind switch
            {
                DiscountKind.ScPwd => l["Receipt.DiscountScPwd"],
                DiscountKind.Bnpc => l["Receipt.DiscountBnpc"],
                _ => l["Receipt.Discount"],
            };
            lines.Add(Pair(label, "-" + Fmt.Amount(t.DiscountAmount)));
        }

        lines.Add(new ReceiptLine(ReceiptLineKind.Pair, l["Receipt.Total"], "P" + Fmt.Amount(t.Total), Bold: true, Size: ReceiptTextSize.Double));

        foreach (var p in receipt.Payments)
        {
            var method = MethodName(p.Method);
            lines.Add(Pair(method, Fmt.Amount(p.Tendered ?? p.Amount)));
            if (!string.IsNullOrEmpty(p.ReferenceNo))
            {
                lines.Add(Text(" " + l["Receipt.RefNo", p.ReferenceNo].Value));
            }

            if (!string.IsNullOrEmpty(p.ApprovalCode) || !string.IsNullOrEmpty(p.CardLast4))
            {
                lines.Add(Text(" " + l["Receipt.CardInfo", p.ApprovalCode ?? "-", p.CardLast4 ?? "----"].Value));
            }
        }

        lines.Add(new ReceiptLine(ReceiptLineKind.Pair, l["Receipt.Change"], Fmt.Amount(receipt.Change), Bold: true));

        lines.Add(Separator());
        lines.Add(Pair(l["Receipt.VatableSales"], Fmt.Amount(t.VatableSales)));
        lines.Add(Pair(l["Receipt.VatAmount", Fmt.Rate(vatRate)], Fmt.Amount(t.VatAmount)));
        lines.Add(Pair(l["Receipt.VatExemptSales"], Fmt.Amount(t.VatExemptSales)));
        lines.Add(Pair(l["Receipt.ZeroRatedSales"], Fmt.Amount(t.ZeroRatedSales)));
        lines.Add(Separator());

        if (receipt.DiscountKind is DiscountKind.ScPwd or DiscountKind.Bnpc)
        {
            if (receipt.DiscountIdType is { } idType)
            {
                lines.Add(Text(l["Receipt.ScPwdType", IdTypeName(idType)]));
            }

            lines.Add(Text(l["Receipt.ScPwdId", receipt.DiscountIdNumber ?? ""]));
            lines.Add(Text(l["Receipt.ScPwdName", receipt.DiscountIdName ?? ""]));
            lines.Add(Text(Blank(l["Receipt.Signature"], cols)));
            lines.Add(Separator());
        }

        lines.Add(Text(string.IsNullOrWhiteSpace(receipt.CustomerName)
            ? Blank(l["Receipt.Customer"], cols)
            : l["Receipt.Customer"] + " " + receipt.CustomerName));
        lines.Add(Text(Blank(l["Receipt.Address"], cols)));
        lines.Add(Text(Blank(l["Receipt.Tin"], cols)));
        lines.Add(Separator());

        var siCode = "SI-" + receipt.SiNo;
        lines.Add(new ReceiptLine(ReceiptLineKind.Barcode, siCode, Align: ReceiptAlign.Center));
        lines.Add(Separator());

        lines.Add(Center(l["Receipt.PosBy", h.PosProviderName]));
        lines.Add(Center(l["Receipt.AccredNo", h.AccreditationNo]));
        lines.Add(Center(l["Receipt.PtuNo", h.PtuNo ?? ""]));
        lines.Add(Center(l["Receipt.ServesAsInvoice"], bold: true));
        lines.Add(new ReceiptLine(ReceiptLineKind.Blank));
        lines.Add(Center(h.ReceiptFooter));

        return new ReceiptDocument(width, lines);
    }

    /// <summary>X-reading printed when a shift closes.</summary>
    public ReceiptDocument BuildXReading(XReadingDto x, ReceiptHeaderDto? header, decimal? counted, decimal? variance, PaperWidth width)
    {
        var lines = new List<ReceiptLine>();
        if (header is not null)
        {
            AddHeader(lines, header);
            lines.Add(Separator());
        }

        lines.Add(Center(l["XReading.Title"], bold: true));
        lines.Add(Pair(l["XReading.Shift"], x.Shift.Number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)));
        lines.Add(Pair(l["XReading.Counter"], x.Shift.TerminalCode));
        lines.Add(Pair(l["Receipt.Cashier"], x.Shift.CashierName));
        lines.Add(Pair(l["XReading.Opened"], Fmt.ReceiptDate(x.Shift.OpenedAt)));
        lines.Add(Pair(l["XReading.Closed"], Fmt.ReceiptDate(x.Shift.ClosedAt ?? DateTime.UtcNow)));
        lines.Add(Separator());
        lines.Add(Pair(l["Shift.StartingFloat"], Fmt.Amount(x.OpeningFloat)));
        lines.Add(Pair(l["Shift.CashSales"], Fmt.Amount(x.CashSales)));
        lines.Add(Pair(l["Shift.CashRefunds"], "-" + Fmt.Amount(x.CashRefunds)));
        lines.Add(Pair(l["Shift.PaidOuts"], "-" + Fmt.Amount(x.PaidOuts)));
        if (x.EServicesCount > 0 || x.EServicesDrawerNet != 0)
        {
            lines.Add(Pair(l["Shift.EServicesNet"], Signed(x.EServicesDrawerNet)));
        }

        lines.Add(Pair(l["Shift.Expected"], Fmt.Amount(x.ExpectedCash), bold: true));
        if (counted is not null)
        {
            lines.Add(Pair(l["Shift.Counted"], Fmt.Amount(counted.Value), bold: true));
        }

        if (variance is not null)
        {
            lines.Add(Pair(l["Shift.Variance"], (variance.Value < 0 ? "-" : "") + Fmt.Amount(Math.Abs(variance.Value)), bold: true));
        }

        lines.Add(Separator());
        foreach (var p in x.Payments)
        {
            lines.Add(Pair(MethodName(p.Method) + " (" + p.Count + ")", Fmt.Amount(p.Amount)));
        }

        lines.Add(Separator());
        lines.Add(Pair(l["Shift.Transactions"], x.TransactionCount.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        lines.Add(Pair(l["Shift.GrossSales"], Fmt.Amount(x.GrossSales)));
        lines.Add(Pair(l["Shift.TierSavings"], Fmt.Amount(x.TierSavings)));
        lines.Add(Pair(l["Shift.ScPwdDiscounts", x.ScPwdCount], Fmt.Amount(x.ScPwdDiscounts)));
        lines.Add(Pair(l["Shift.VoidedLines", x.VoidedLineCount], Fmt.Amount(x.VoidedLineTotal)));
        lines.Add(Pair(l["Shift.Refunds", x.RefundCount], Fmt.Amount(x.RefundTotal)));
        if (x.NonCashRefunds != 0)
        {
            lines.Add(Pair(l["Shift.NonCashRefunds"], Fmt.Amount(x.NonCashRefunds)));
        }

        lines.Add(Pair(l["Receipt.VatableSales"], Fmt.Amount(x.VatableSales)));
        lines.Add(Pair(l["Shift.Vat"], Fmt.Amount(x.VatAmount)));
        lines.Add(Pair(l["Receipt.VatExemptSales"], Fmt.Amount(x.VatExemptSales)));
        lines.Add(Pair(l["Shift.SiRange"], (x.FirstSiNo ?? "-") + " - " + (x.LastSiNo ?? "-")));
        if (x.EServicesCount > 0)
        {
            lines.Add(Separator());
            lines.Add(Pair(l["Shift.EServicesCount"], x.EServicesCount.ToString(Invariant)));
            lines.Add(Pair(l["ZReading.EServicesIncome"], Fmt.Amount(x.EServicesIncome)));
        }

        lines.Add(Separator());
        lines.Add(Center(l["XReading.NotInvoice"]));
        return new ReceiptDocument(width, lines);
    }

    /// <summary>Short page for Settings › Hardware › Print test receipt.</summary>
    public ReceiptDocument BuildTestPage(string storeName, string terminalCode, PaperWidth width, DateTime now)
    {
        var cols = ReceiptDocument.ColumnsFor(width);
        return new ReceiptDocument(width,
        [
            Center(storeName, bold: true),
            Center(l["TestPrint.Title"], bold: true),
            Separator(),
            Pair(l["XReading.Counter"], terminalCode),
            Pair(l["Receipt.Date"], Fmt.ReceiptDate(now)),
            Pair(l["TestPrint.Columns"], cols.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Text(new string('1', cols)),
            new ReceiptLine(ReceiptLineKind.Pair, l["Receipt.Total"], "P0.00", Bold: true, Size: ReceiptTextSize.Double),
            new ReceiptLine(ReceiptLineKind.Barcode, "SI-00000000"),
            Separator(),
            Center(l["TestPrint.Ok"]),
        ]);
    }

    /// <summary>Refund slip: the returned lines at the price paid, the refund's share of the discount and its VAT split.</summary>
    public ReceiptDocument BuildRefundSlip(RefundDto refund, PaperWidth width, bool reprint, decimal vatRate = 0.12m)
    {
        var cols = ReceiptDocument.ColumnsFor(width);
        var lines = new List<ReceiptLine>();
        if (reprint)
        {
            lines.Add(new ReceiptLine(ReceiptLineKind.Boxed, l["Receipt.Reprint"], Align: ReceiptAlign.Center, Bold: true));
        }

        AddHeader(lines, refund.Header);
        lines.Add(Separator());
        lines.Add(Center(l["RefundSlip.Title"], bold: true));
        lines.Add(Pair(l["RefundSlip.No"], refund.Number));
        lines.Add(Pair(l["RefundSlip.OriginalSi"], refund.SiNo));
        lines.Add(Pair(l["RefundSlip.SaleDate"], Fmt.ReceiptDate(refund.SaleCreatedAt)));
        lines.Add(Pair(l["Receipt.Date"], Fmt.ReceiptDate(refund.CreatedAt)));
        lines.Add(Pair(l["Receipt.Cashier"], refund.CashierName + " · " + refund.TerminalCode));
        if (!string.IsNullOrWhiteSpace(refund.ApprovedByName))
        {
            lines.Add(Pair(l["Slip.ApprovedBy"], refund.ApprovedByName));
        }

        lines.Add(Separator());
        foreach (var item in refund.Lines)
        {
            lines.Add(Text(item.Name));
            lines.Add(Pair(Fmt.Qty(item.Qty) + " " + item.Unit + " x " + Fmt.Amount(item.UnitPrice), Fmt.Amount(item.Amount)));
            if (!string.IsNullOrEmpty(item.TierName))
            {
                lines.Add(Text(" " + item.TierName));
            }
        }

        var t = refund.Totals;
        lines.Add(Separator());
        if (t.LessVat != 0)
        {
            lines.Add(Pair(l["Receipt.LessVat"], "-" + Fmt.Amount(t.LessVat)));
        }

        if (t.DiscountAmount != 0)
        {
            lines.Add(Pair(l["RefundSlip.DiscountShare"], "-" + Fmt.Amount(t.DiscountAmount)));
        }

        lines.Add(new ReceiptLine(ReceiptLineKind.Pair, l["RefundSlip.Total"], "P" + Fmt.Amount(t.Total), Bold: true, Size: ReceiptTextSize.Double));
        lines.Add(Pair(l["RefundSlip.Method"], MethodName(refund.Method)));
        if (!string.IsNullOrEmpty(refund.ReferenceNo))
        {
            lines.Add(Text(" " + l["Receipt.RefNo", refund.ReferenceNo].Value));
        }

        lines.Add(Pair(l["RefundSlip.Reason"], ReasonName(refund.Reason)));
        lines.Add(Pair(l["RefundSlip.Restocked"], refund.ReturnToStock ? l["Common.Yes"] : l["Common.No"]));
        lines.Add(Separator());
        lines.Add(Pair(l["Receipt.VatableSales"], Fmt.Amount(t.VatableSales)));
        lines.Add(Pair(l["Receipt.VatAmount", Fmt.Rate(vatRate)], Fmt.Amount(t.VatAmount)));
        lines.Add(Pair(l["Receipt.VatExemptSales"], Fmt.Amount(t.VatExemptSales)));
        lines.Add(Pair(l["Receipt.ZeroRatedSales"], Fmt.Amount(t.ZeroRatedSales)));
        lines.Add(Separator());
        lines.Add(Text(Blank(l["RefundSlip.CustomerSign"], cols)));
        lines.Add(Separator());
        lines.Add(new ReceiptLine(ReceiptLineKind.Barcode, "RF-" + refund.Number, Align: ReceiptAlign.Center));
        lines.Add(Center(l["RefundSlip.KeepWithInvoice"]));
        lines.Add(Center(l["XReading.NotInvoice"]));
        return new ReceiptDocument(width, lines);
    }

    /// <summary>Slip for cash taken out of the drawer (paid-out).</summary>
    public ReceiptDocument BuildPaidOutSlip(PaidOutDto paidOut, ReceiptHeaderDto? header, PaperWidth width)
    {
        var cols = ReceiptDocument.ColumnsFor(width);
        var lines = new List<ReceiptLine>();
        if (header is not null)
        {
            lines.Add(new ReceiptLine(ReceiptLineKind.Text, header.StoreName, Align: ReceiptAlign.Center, Bold: true, Size: ReceiptTextSize.Tall));
            lines.Add(Separator());
        }

        lines.Add(Center(l["PaidOutSlip.Title"], bold: true));
        lines.Add(Pair(l["XReading.Counter"], paidOut.TerminalCode));
        lines.Add(Pair(l["Receipt.Date"], Fmt.ReceiptDate(paidOut.CreatedAt)));
        lines.Add(Pair(l["Receipt.Cashier"], paidOut.CashierName));
        if (!string.IsNullOrWhiteSpace(paidOut.ApprovedByName))
        {
            lines.Add(Pair(l["Slip.ApprovedBy"], paidOut.ApprovedByName));
        }

        lines.Add(Separator());
        lines.Add(Text(paidOut.Description));
        lines.Add(new ReceiptLine(ReceiptLineKind.Pair, l["PaidOutSlip.Amount"], "P" + Fmt.Amount(paidOut.Amount), Bold: true, Size: ReceiptTextSize.Double));
        lines.Add(Separator());
        lines.Add(Text(Blank(l["PaidOutSlip.ReceivedBy"], cols)));
        lines.Add(Separator());
        lines.Add(Center(l["XReading.NotInvoice"]));
        return new ReceiptDocument(width, lines);
    }

    /// <summary>
    /// BIR-style end-of-day (Z) reading with the stored figures. Labels follow docs/phase3-api.md and must be confirmed
    /// with the POS accreditation provider before applying for a PTU.
    /// </summary>
    public ReceiptDocument BuildZReading(ZReadingDto z, PaperWidth width)
    {
        var lines = new List<ReceiptLine>();
        if (z.IsPreview)
        {
            lines.Add(new ReceiptLine(ReceiptLineKind.Boxed, l["ZReading.Preview"], Align: ReceiptAlign.Center, Bold: true));
        }
        else if (z.ReprintCount > 0)
        {
            lines.Add(new ReceiptLine(ReceiptLineKind.Boxed, l["Receipt.Reprint"], Align: ReceiptAlign.Center, Bold: true));
        }

        AddHeader(lines, z.Header);
        lines.Add(Separator());
        lines.Add(Center(l["ZReading.Title"], bold: true));
        lines.Add(Pair(l["ZReading.ZCounter"], z.ZCounter.ToString("D4", Invariant)));
        lines.Add(Pair(l["ZReading.ResetCounter"], z.ResetCounter.ToString(Invariant)));
        lines.Add(Pair(l["XReading.Counter"], z.TerminalCode));
        lines.Add(Pair(l["ZReading.BusinessDate"], z.BusinessDate.ToString("MM/dd/yyyy", Invariant)));
        lines.Add(Pair(l["ZReading.ReportDate"], Fmt.ReceiptDate(z.ReportAt)));
        lines.Add(Pair(l["ZReading.Start"], z.StartAt is { } start ? Fmt.ReceiptDate(start) : "-"));
        lines.Add(Pair(l["ZReading.End"], Fmt.ReceiptDate(z.EndAt)));
        lines.Add(Separator());
        lines.Add(Pair(l["ZReading.BeginSi"], z.BeginSiNo ?? "-"));
        lines.Add(Pair(l["ZReading.EndSi"], z.EndSiNo ?? "-"));
        lines.Add(Pair(l["ZReading.BeginReturn"], z.BeginReturnNo ?? "-"));
        lines.Add(Pair(l["ZReading.EndReturn"], z.EndReturnNo ?? "-"));
        lines.Add(Pair(l["Shift.Transactions"], z.TransactionCount.ToString(Invariant)));
        lines.Add(Pair(l["ZReading.Returns"], z.ReturnCount.ToString(Invariant)));
        lines.Add(Pair(l["ZReading.Shifts"], z.ShiftCount.ToString(Invariant)));

        lines.Add(Separator());
        lines.Add(Center(l["ZReading.Accumulated"], bold: true));
        lines.Add(Pair(l["ZReading.PreviousAccumulated"], Signed(z.PreviousAccumulatedSales)));
        lines.Add(Pair(l["ZReading.SalesForTheDay"], Signed(z.SalesForTheDay)));
        lines.Add(Pair(l["ZReading.PresentAccumulated"], Signed(z.PresentAccumulatedSales), bold: true));

        lines.Add(Separator());
        lines.Add(Center(l["ZReading.Breakdown"], bold: true));
        lines.Add(Pair(l["Receipt.VatableSales"], Signed(z.VatableSales)));
        lines.Add(Pair(l["Shift.Vat"], Signed(z.VatAmount)));
        lines.Add(Pair(l["Receipt.VatExemptSales"], Signed(z.VatExemptSales)));
        lines.Add(Pair(l["Receipt.ZeroRatedSales"], Signed(z.ZeroRatedSales)));

        lines.Add(Separator());
        lines.Add(Pair(l["ZReading.Gross"], Signed(z.GrossAmount)));
        lines.Add(Pair(l["ZReading.LessDiscount"], Signed(z.LessDiscount)));
        lines.Add(Pair(l["ZReading.LessReturn"], Signed(z.LessReturn)));
        lines.Add(Pair(l["ZReading.LessVatAdjustment"], Signed(z.LessVatAdjustment)));
        lines.Add(Pair(l["ZReading.Net"], Signed(z.NetAmount), bold: true));

        lines.Add(Separator());
        lines.Add(Center(l["ZReading.Discounts"], bold: true));
        lines.Add(Pair(l["ZReading.SeniorDiscount", z.SeniorCount], Signed(z.SeniorDiscount)));
        lines.Add(Pair(l["ZReading.PwdDiscount", z.PwdCount], Signed(z.PwdDiscount)));
        if (z.ScPwdUnspecifiedDiscount != 0)
        {
            lines.Add(Pair(l["ZReading.UnspecifiedDiscount"], Signed(z.ScPwdUnspecifiedDiscount)));
        }

        lines.Add(Pair(l["ZReading.OtherDiscount"], Signed(z.OtherDiscount)));

        lines.Add(Separator());
        lines.Add(Center(l["ZReading.VatAdjustments"], bold: true));
        lines.Add(Pair(l["ZReading.SeniorVat"], Signed(z.SeniorVatExemption)));
        lines.Add(Pair(l["ZReading.PwdVat"], Signed(z.PwdVatExemption)));
        if (z.ScPwdUnspecifiedVatExemption != 0)
        {
            lines.Add(Pair(l["ZReading.UnspecifiedVat"], Signed(z.ScPwdUnspecifiedVatExemption)));
        }

        lines.Add(Pair(l["ZReading.VatOnReturns"], Signed(z.VatOnReturns)));

        lines.Add(Separator());
        lines.Add(Center(l["ZReading.Transactions"], bold: true));
        foreach (var p in z.Payments)
        {
            lines.Add(Pair(MethodName(p.Method) + " (" + p.Count.ToString(Invariant) + ")", Signed(p.Amount)));
        }

        foreach (var r in z.Refunds)
        {
            lines.Add(Pair(l["ZReading.RefundBy", MethodName(r.Method), r.Count], Signed(r.Amount)));
        }

        lines.Add(Pair(l["ZReading.OpeningFund"], Signed(z.OpeningFund)));
        lines.Add(Pair(l["Shift.PaidOuts"], Signed(z.PaidOuts)));
        lines.Add(Pair(l["ZReading.CashInDrawer"], Signed(z.CashInDrawer)));
        lines.Add(Pair(l["ZReading.ShortOver"], Signed(z.ShortOver), bold: true));
        lines.Add(Pair(l["Shift.VoidedLines", z.VoidedLineCount], Signed(z.VoidedLineTotal)));

        if (z.EServices is { Count: > 0 } eservices)
        {
            lines.Add(Separator());
            lines.Add(Center(l["ZReading.EServices"], bold: true));
            foreach (var e in eservices)
            {
                lines.Add(Pair(l["ZReading.EServiceLine", EServiceName(e.Type), e.Count], Signed(e.Amount)));
                lines.Add(Pair(" " + l["ZReading.EServiceIncome"], Signed(e.Fees + e.Margin)));
                lines.Add(Pair(" " + l["ZReading.EServiceDrawer"], Signed(e.DrawerDelta)));
            }

            lines.Add(Pair(l["ZReading.EServicesIncome"], Signed(eservices.Sum(e => e.Fees + e.Margin)), bold: true));
            lines.Add(Text(l["ZReading.EServicesNote"]));
        }

        lines.Add(Separator());
        lines.Add(Pair(l["ZReading.PreparedBy"], z.CreatedByName));
        if (!string.IsNullOrWhiteSpace(z.ApprovedByName))
        {
            lines.Add(Pair(l["Slip.ApprovedBy"], z.ApprovedByName));
        }

        if (z.ReprintCount > 0)
        {
            lines.Add(Pair(l["ZReading.Reprints"], z.ReprintCount.ToString(Invariant)));
        }

        lines.Add(Separator());
        lines.Add(Center(l["Receipt.PosBy", z.Header.PosProviderName]));
        lines.Add(Center(l["Receipt.AccredNo", z.Header.AccreditationNo]));
        lines.Add(Center(l["Receipt.PtuNo", z.Header.PtuNo ?? ""]));
        lines.Add(Center(l["XReading.NotInvoice"]));
        return new ReceiptDocument(width, lines);
    }

    /// <summary>
    /// Slip for one e-service (GCash cash in/out, load, bill payment). It is not a sales invoice: no SI number, and the
    /// figures are not part of gross or net sales.
    /// </summary>
    public ReceiptDocument BuildEServiceSlip(EServiceDto e, ReceiptHeaderDto? header, PaperWidth width, bool reprint = false)
    {
        var cols = ReceiptDocument.ColumnsFor(width);
        var lines = new List<ReceiptLine>();
        if (reprint)
        {
            lines.Add(new ReceiptLine(ReceiptLineKind.Boxed, l["Receipt.Reprint"], Align: ReceiptAlign.Center, Bold: true));
        }

        if (header is not null)
        {
            lines.Add(new ReceiptLine(ReceiptLineKind.Text, header.StoreName, Align: ReceiptAlign.Center, Bold: true, Size: ReceiptTextSize.Tall));
            if (!string.IsNullOrWhiteSpace(header.Address))
            {
                lines.Add(Center(header.Address));
            }

            lines.Add(Separator());
        }

        lines.Add(Center(l["ESlip.Title." + e.Type], bold: true));
        lines.Add(new ReceiptLine(ReceiptLineKind.Boxed, l["ESlip.NotInvoice"], Align: ReceiptAlign.Center, Bold: true));
        lines.Add(Pair(l["XReading.Counter"], e.TerminalCode));
        lines.Add(Pair(l["Receipt.Date"], Fmt.ReceiptDate(e.CreatedAt)));
        lines.Add(Pair(l["Receipt.Cashier"], e.CashierName));
        lines.Add(Separator());

        switch (e.Type)
        {
            case EServiceType.CashIn:
            case EServiceType.CashOut:
                AddIf(lines, l["ESlip.GCashNo"], e.CustomerNumber);
                AddIf(lines, l["ESlip.Name"], e.CustomerName);
                break;
            case EServiceType.Load:
                AddIf(lines, l["ESlip.MobileNo"], e.CustomerNumber);
                if (e.Network is { } network)
                {
                    lines.Add(Pair(l["ESlip.Network"], NetworkName(network)));
                }

                AddIf(lines, l["ESlip.Product"], e.ProductLabel);
                break;
            default:
                AddIf(lines, l["ESlip.Biller"], e.BillerName);
                AddIf(lines, l["ESlip.AccountNo"], e.AccountNo);
                AddIf(lines, l["ESlip.AccountName"], e.AccountName);
                if (e.DueDate is { } due)
                {
                    lines.Add(Pair(l["ESlip.DueDate"], due.ToString("MM/dd/yyyy", Invariant)));
                }

                break;
        }

        AddIf(lines, l["ESlip.RefNo"], e.ReferenceNo);
        lines.Add(Separator());
        lines.Add(Pair(l["ESlip.Amount." + e.Type], Fmt.Amount(e.Amount)));
        if (e.Fee != 0)
        {
            lines.Add(Pair(e.Type == EServiceType.Bills ? l["ESlip.ConvenienceFee"] : l["ESlip.Fee"], Fmt.Amount(e.Fee)));
        }

        if (e.Type == EServiceType.CashOut && e.FeeMode is { } mode)
        {
            lines.Add(Text(mode == CashOutFeeMode.Deduct ? l["ESlip.FeeDeducted"] : l["ESlip.FeeOnTop"]));
        }

        if (e.Collect != 0)
        {
            lines.Add(new ReceiptLine(ReceiptLineKind.Pair, l["ESlip.Collected"], "P" + Fmt.Amount(e.Collect), Bold: true, Size: e.Give == 0 ? ReceiptTextSize.Double : ReceiptTextSize.Normal));
        }

        if (e.Give != 0)
        {
            lines.Add(new ReceiptLine(ReceiptLineKind.Pair, l["ESlip.Given"], "P" + Fmt.Amount(e.Give), Bold: true, Size: ReceiptTextSize.Double));
        }

        lines.Add(Separator());
        if (e.Type == EServiceType.Bills)
        {
            lines.Add(Text(l["ESlip.Posting"]));
        }

        if (e.Type == EServiceType.CashOut)
        {
            lines.Add(Text(Blank(l["ESlip.ReceivedBy"], cols)));
            lines.Add(Separator());
        }

        lines.Add(Center(l["ESlip.Keep"]));
        lines.Add(Center(l["ESlip.NotInvoiceFooter"], bold: true));
        return new ReceiptDocument(width, lines);
    }

    public string EServiceName(EServiceType type) => l["EService.Type." + type];

    public string NetworkName(MobileNetwork network) => l["EService.Network." + network];

    private static void AddIf(List<ReceiptLine> lines, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            lines.Add(Pair(label, value));
        }
    }

    public string ReasonName(RefundReason reason) => reason switch
    {
        RefundReason.DamagedSpoiled => l["Refund.ReasonDamaged"],
        RefundReason.WrongItem => l["Refund.ReasonWrongItem"],
        _ => l["Refund.ReasonChangedMind"],
    };

    public string IdTypeName(ScPwdType type) => type == ScPwdType.Senior ? l["Discount.IdSenior"] : l["Discount.IdPwd"];

    /// <summary>"1,234.50", or "-35.00" for a negative amount (plain ASCII for the printer).</summary>
    private static string Signed(decimal value) => (value < 0 ? "-" : "") + Fmt.Amount(Math.Abs(value));

    public string MethodName(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => l["Pay.Cash"],
        PaymentMethod.GCash => l["Pay.GCash"],
        PaymentMethod.Maya => l["Pay.Maya"],
        _ => l["Pay.Card"],
    };

    private void AddHeader(List<ReceiptLine> lines, ReceiptHeaderDto h)
    {
        lines.Add(new ReceiptLine(ReceiptLineKind.Text, h.StoreName, Align: ReceiptAlign.Center, Bold: true, Size: ReceiptTextSize.Tall));
        if (!string.IsNullOrWhiteSpace(h.OperatorName))
        {
            lines.Add(Center(l["Receipt.Operator", h.OperatorName]));
        }

        if (!string.IsNullOrWhiteSpace(h.Address))
        {
            lines.Add(Center(h.Address));
        }

        lines.Add(Center(l["Receipt.VatRegTin", h.VatRegTin]));
        lines.Add(Center(l["Receipt.MinSn", h.MachineId ?? "-", h.SerialNo ?? "-"]));
    }

    private static ReceiptLine Separator() => new(ReceiptLineKind.Separator);

    private static ReceiptLine Text(string text) => new(ReceiptLineKind.Text, text);

    private static ReceiptLine Center(string text, bool bold = false) => new(ReceiptLineKind.Text, text, Align: ReceiptAlign.Center, Bold: bold);

    private static ReceiptLine Pair(string left, string right, bool bold = false) => new(ReceiptLineKind.Pair, left, right, Bold: bold);

    /// <summary>"Address: ______" filled to the paper width.</summary>
    private static string Blank(string label, int cols) => label + " " + new string('_', Math.Max(4, Math.Min(cols, 32) - label.Length - 1));
}
