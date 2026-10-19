using System.Globalization;
using System.Net;
using System.Text;
using Contracts.Inventory;
using Contracts.Settings;
using Microsoft.Extensions.Localization;
using UI.Platform;
using UI.Resources;
using UI.Services;

namespace UI.Printing;

/// <summary>
/// Builds the HTML documents printed through <see cref="IDocumentPrinter"/>: barcode labels and purchase orders.
/// Sizes are exact mm with an @page rule. Every text value is HTML-encoded (product and supplier names are user input),
/// and the documents contain no scripts.
/// </summary>
public sealed class DocumentLayout(IStringLocalizer<Strings> l)
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private const string Fonts =
        "@font-face{font-family:'Archivo';font-weight:700;src:url(/_content/UI/fonts/archivo-latin-700-normal.woff2) format('woff2')}" +
        "@font-face{font-family:'Archivo';font-weight:800;src:url(/_content/UI/fonts/archivo-latin-800-normal.woff2) format('woff2')}" +
        "@font-face{font-family:'Archivo';font-weight:400;src:url(/_content/UI/fonts/archivo-latin-400-normal.woff2) format('woff2')}" +
        "@font-face{font-family:'IBM Plex Mono';font-weight:500;src:url(/_content/UI/fonts/ibm-plex-mono-latin-500-normal.woff2) format('woff2')}";

    public string BuildLabels(IReadOnlyList<LabelItem> labels, LabelSize size)
    {
        var spec = LabelLayout.Spec(size);
        var sb = new StringBuilder(4096 + labels.Count * 1200);
        Head(sb, l["Labels.PrintTitle"], spec.Page);
        sb.Append("html,body{margin:0;padding:0;background:#fff;color:#000}")
            .Append("body{font-family:'Archivo',Arial,Helvetica,sans-serif;-webkit-print-color-adjust:exact;print-color-adjust:exact}")
            .Append(".label{width:").Append(Mm(spec.WidthMm)).Append(";height:").Append(Mm(spec.HeightMm))
            .Append(";box-sizing:border-box;padding:").Append(Mm(spec.PaddingMm))
            .Append(";display:flex;flex-direction:column;justify-content:space-between;overflow:hidden}")
            .Append(".name{font-size:").Append(Mm(spec.NameMm)).Append(";font-weight:700;line-height:1.15;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}")
            .Append(".row{display:flex;align-items:baseline;justify-content:space-between;gap:1mm}")
            .Append(".price{font-size:").Append(Mm(spec.PriceMm)).Append(";font-weight:800;line-height:1}")
            .Append(".tier{font-size:").Append(Mm(spec.TierMm)).Append(";font-weight:700;white-space:nowrap}")
            .Append(".bars{height:").Append(Mm(spec.BarsMm)).Append(";display:flex;justify-content:center}.bars svg{display:block;height:100%}")
            .Append(".nobars{height:").Append(Mm(spec.BarsMm)).Append(";display:flex;align-items:center;justify-content:center;font-size:").Append(Mm(spec.CodeMm)).Append(";border:0.2mm dashed #000}")
            .Append(".code{font-family:'IBM Plex Mono',ui-monospace,monospace;font-size:").Append(Mm(spec.CodeMm)).Append(";letter-spacing:.08em;text-align:center;line-height:1.1}");
        if (spec.IsSheet)
        {
            var sheetHeight = spec.Rows * spec.HeightMm;
            var top = Math.Max(0, (297 - sheetHeight) / 2);
            var left = Math.Max(0, (210 - spec.Columns * spec.WidthMm) / 2);
            sb.Append(".sheet{width:210mm;height:296.5mm;box-sizing:border-box;padding:").Append(Mm(top)).Append(' ').Append(Mm(left))
                .Append(";display:grid;grid-template-columns:repeat(").Append(spec.Columns).Append(',').Append(Mm(spec.WidthMm))
                .Append(");grid-auto-rows:").Append(Mm(spec.HeightMm)).Append(";overflow:hidden;break-after:page;page-break-after:always}")
                .Append(".sheet:last-child{break-after:auto;page-break-after:auto}");
        }
        else
        {
            sb.Append(".label{break-after:page;page-break-after:always}.label:last-child{break-after:auto;page-break-after:auto}");
        }

        sb.Append("</style></head><body>");
        var barWidth = spec.WidthMm - 2 * spec.PaddingMm;
        for (var page = 0; page * spec.PerPage < labels.Count; page++)
        {
            if (spec.IsSheet)
            {
                sb.Append("<div class=\"sheet\">");
            }

            foreach (var label in labels.Skip(page * spec.PerPage).Take(spec.PerPage))
            {
                AppendLabel(sb, label, spec, barWidth);
            }

            if (spec.IsSheet)
            {
                sb.Append("</div>");
            }
        }

        sb.Append("</body></html>");
        return sb.ToString();
    }

    public string BuildPurchaseOrder(PurchaseOrderDto po, StoreSettingsDto? store, PrintPageSize page = PrintPageSize.A4)
    {
        var sb = new StringBuilder(8192);
        Head(sb, po.Number, page);
        sb.Append("html,body{margin:0;padding:0;background:#fff;color:#111}")
            .Append("body{font-family:'Archivo',Arial,Helvetica,sans-serif;font-size:10.5pt;line-height:1.4;padding:16mm 15mm;box-sizing:border-box}")
            .Append("h1{font-size:20pt;margin:0 0 1mm;font-weight:800;letter-spacing:.02em}")
            .Append(".top{display:flex;justify-content:space-between;gap:10mm;margin-bottom:8mm}")
            .Append(".store{font-weight:800;font-size:13pt}.muted{color:#555}.mono{font-family:'IBM Plex Mono',ui-monospace,monospace}")
            .Append(".meta{text-align:right}.meta .no{font-size:15pt;font-weight:800}")
            .Append(".boxes{display:flex;gap:8mm;margin-bottom:6mm}.box{flex:1;border:0.3mm solid #999;border-radius:2mm;padding:3mm 4mm}")
            .Append(".eyebrow{font-size:8pt;font-weight:700;letter-spacing:.08em;text-transform:uppercase;color:#555;margin-bottom:1mm}")
            .Append("table{width:100%;border-collapse:collapse}th{font-size:8pt;text-transform:uppercase;letter-spacing:.06em;color:#555;text-align:left;border-bottom:0.4mm solid #111;padding:2mm}")
            .Append("td{padding:2.2mm 2mm;border-bottom:0.2mm solid #ccc;vertical-align:top}.r{text-align:right}.b{font-weight:800}")
            .Append(".total td{border-bottom:0;font-size:12pt;padding-top:4mm}.note{margin-top:6mm}.sign{margin-top:18mm;display:flex;gap:20mm}")
            .Append(".sign div{flex:1;border-top:0.3mm solid #111;padding-top:1.5mm;font-size:9pt;color:#555}")
            .Append("</style></head><body>");

        sb.Append("<div class=\"top\"><div>");
        if (store is not null)
        {
            sb.Append("<div class=\"store\">").Append(E(store.StoreName)).Append("</div>");
            if (!string.IsNullOrWhiteSpace(store.Address))
            {
                sb.Append("<div class=\"muted\">").Append(E(store.Address)).Append("</div>");
            }

            if (!string.IsNullOrWhiteSpace(store.VatRegTin))
            {
                sb.Append("<div class=\"muted\">").Append(E(l["Po.PrintTin", store.VatRegTin])).Append("</div>");
            }
        }

        sb.Append("</div><div class=\"meta\"><h1>").Append(E(l["Po.PrintHeading"])).Append("</h1>")
            .Append("<div class=\"no mono\">").Append(E(po.Number)).Append("</div>")
            .Append("<div class=\"muted\">").Append(E(l["Po.PrintDate", Fmt.ToLocal(po.CreatedAt).ToString("MMM d, yyyy", Invariant)])).Append("</div>")
            .Append("</div></div>");

        sb.Append("<div class=\"boxes\"><div class=\"box\"><div class=\"eyebrow\">").Append(E(l["Po.PrintSupplier"])).Append("</div>")
            .Append("<div class=\"b\">").Append(E(po.SupplierName)).Append("</div>");
        if (!string.IsNullOrWhiteSpace(po.SupplierEmail))
        {
            sb.Append("<div class=\"muted\">").Append(E(po.SupplierEmail)).Append("</div>");
        }

        sb.Append("</div><div class=\"box\"><div class=\"eyebrow\">").Append(E(l["Po.PrintTerms"])).Append("</div><div>")
            .Append(E(string.IsNullOrWhiteSpace(po.PaymentTerms) ? "—" : po.PaymentTerms)).Append("</div>")
            .Append("<div class=\"eyebrow\" style=\"margin-top:2mm\">").Append(E(l["Po.PrintExpected"])).Append("</div><div>")
            .Append(E(po.ExpectedDate is { } date ? date.ToString("ddd, MMM d, yyyy", Invariant) : "—")).Append("</div></div></div>");

        sb.Append("<table><thead><tr><th>").Append(E(l["Po.ColProduct"])).Append("</th><th>").Append(E(l["Po.PrintSku"]))
            .Append("</th><th class=\"r\">").Append(E(l["Po.ColOrder"])).Append("</th><th class=\"r\">").Append(E(l["Po.ColCost"]))
            .Append("</th><th class=\"r\">").Append(E(l["Po.ColTotal"])).Append("</th></tr></thead><tbody>");
        foreach (var line in po.Lines)
        {
            sb.Append("<tr><td class=\"b\">").Append(E(line.ProductName)).Append("</td><td class=\"mono\">").Append(E(line.Sku))
                .Append("</td><td class=\"r\">").Append(E(Fmt.Qty(line.OrderedQty) + " " + Units.Plural(line.UnitName, line.OrderedQty)))
                .Append(line.QtyInBase > 1 ? "<div class=\"muted\">" + E(l["Po.PackOf", Fmt.Qty(line.QtyInBase)]) + "</div>" : "")
                .Append("</td><td class=\"r\">").Append(E(Fmt.Peso(line.CostPerUnit)))
                .Append("</td><td class=\"r b\">").Append(E(Fmt.Peso(line.LineTotal))).Append("</td></tr>");
        }

        sb.Append("<tr class=\"total\"><td colspan=\"4\" class=\"r\">").Append(E(l["Po.Total"])).Append("</td><td class=\"r b\">")
            .Append(E(Fmt.Peso(po.Total))).Append("</td></tr></tbody></table>");

        if (!string.IsNullOrWhiteSpace(po.Note))
        {
            sb.Append("<div class=\"note\"><div class=\"eyebrow\">").Append(E(l["Po.Note"])).Append("</div>").Append(E(po.Note)).Append("</div>");
        }

        sb.Append("<div class=\"sign\"><div>").Append(E(l["Po.PrintPreparedBy", po.CreatedByName])).Append("</div><div>")
            .Append(E(l["Po.PrintReceivedBy"])).Append("</div></div></body></html>");
        return sb.ToString();
    }

    /// <summary>
    /// A receipt-style document (Z-reading, receipt reprint) for the system print dialog in the back office:
    /// the same fixed-width text the counter printer gets, in a narrow column at the top of the page.
    /// </summary>
    public string BuildReceiptPage(ReceiptDocument document, string title, PrintPageSize page = PrintPageSize.A4)
    {
        var widthMm = document.PaperWidth == Contracts.Common.PaperWidth.Mm80 ? 80 : 58;
        var sb = new StringBuilder(8192);
        Head(sb, title, page);
        sb.Append("html,body{margin:0;padding:0;background:#fff;color:#000}")
            .Append("body{padding:12mm 0;display:flex;justify-content:center}")
            .Append(".slip{width:").Append(widthMm).Append("mm;font-family:'IBM Plex Mono',ui-monospace,monospace;font-size:")
            .Append(widthMm == 80 ? "8.6pt" : "8.2pt").Append(";line-height:1.35;white-space:pre}")
            .Append(".b{font-weight:700}")
            .Append("</style></head><body><div class=\"slip\">");
        foreach (var line in document.Lines)
        {
            var bold = line.Bold || line.Size != ReceiptTextSize.Normal;
            foreach (var text in document.Render(line))
            {
                sb.Append(bold ? "<div class=\"b\">" : "<div>").Append(E(text.Length == 0 ? " " : text)).Append("</div>");
            }
        }

        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    private void AppendLabel(StringBuilder sb, LabelItem label, LabelSpec spec, double barWidth)
    {
        sb.Append("<div class=\"label\">");
        if (spec.PriceFirst)
        {
            AppendPriceRow(sb, label);
            sb.Append("<div class=\"name\">").Append(E(label.Name)).Append("</div>");
        }
        else
        {
            sb.Append("<div class=\"name\">").Append(E(label.Name)).Append("</div>");
            AppendPriceRow(sb, label);
        }

        var pattern = BarcodeBuilder.Build(label.Barcode);
        if (pattern is null)
        {
            sb.Append("<div class=\"nobars\">").Append(E(l["Labels.NoBarcodeShort"])).Append("</div>");
        }
        else
        {
            sb.Append("<div class=\"bars\">").Append(BarcodeBuilder.ToSvg(pattern, barWidth, spec.BarsMm)).Append("</div>")
                .Append("<div class=\"code\">").Append(E(pattern.Text)).Append("</div>");
        }

        sb.Append("</div>");
    }

    private static void AppendPriceRow(StringBuilder sb, LabelItem label)
    {
        sb.Append("<div class=\"row\"><span class=\"price\">").Append(E(label.Price)).Append("</span>");
        if (!string.IsNullOrEmpty(label.Tier))
        {
            sb.Append("<span class=\"tier\">").Append(E(label.Tier)).Append("</span>");
        }

        sb.Append("</div>");
    }

    private static void Head(StringBuilder sb, string title, PrintPageSize page) =>
        sb.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>").Append(E(title)).Append("</title><style>")
            .Append("@page{size:").Append(PrintPageSizes.Css(page)).Append(";margin:0}")
            .Append(Fonts)
            .Append("*{box-sizing:border-box}");

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? "");

    private static string Mm(double value) => value.ToString("0.##", Invariant) + "mm";
}
