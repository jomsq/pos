using System.Globalization;
using System.Net;
using System.Text;
using Application.Email;
using Contracts.Inventory;

namespace Application.Purchasing;

/// <summary>Builds the email a supplier receives for a purchase order. Every value is HTML-encoded.</summary>
public static class PurchaseOrderEmail
{
    public const string Category = "Purchase order";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Subject(string poNumber, string storeName) => $"Purchase order {poNumber} from {storeName}";

    public static string Money(decimal value) => "₱" + value.ToString("#,##0.00", Invariant);

    public static string Qty(decimal value) => value.ToString("0.###", Invariant);

    public static string Date(DateOnly? date) => date?.ToString("MMM d, yyyy", Invariant) ?? "Not set";

    public static EmailMessage Build(PurchaseOrderDto po, string storeName)
    {
        if (string.IsNullOrWhiteSpace(po.SupplierEmail))
        {
            throw new ArgumentException("The supplier has no email address.", nameof(po));
        }

        var terms = string.IsNullOrWhiteSpace(po.PaymentTerms) ? "As agreed" : po.PaymentTerms;
        return new EmailMessage(
            po.SupplierEmail,
            po.SupplierName,
            Subject(po.Number, storeName),
            Html(po, storeName, terms),
            Text(po, storeName, terms),
            Category);
    }

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? "");

    private static string Html(PurchaseOrderDto po, string storeName, string terms)
    {
        const string cell = "padding:6px 10px;border-bottom:1px solid #D3D7CF;";
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html><body style=\"font-family:Arial,Helvetica,sans-serif;color:#111513;font-size:14px;\">");
        html.Append("<p>Good day, ").Append(E(po.SupplierName)).Append(".</p>");
        html.Append("<p>Please supply the items below for purchase order <strong>").Append(E(po.Number))
            .Append("</strong> from <strong>").Append(E(storeName)).Append("</strong>.</p>");
        html.Append("<table cellspacing=\"0\" style=\"border-collapse:collapse;border:1px solid #D3D7CF;\">");
        html.Append("<thead><tr style=\"background:#E8EAE4;\">")
            .Append("<th align=\"left\" style=\"").Append(cell).Append("\">Product</th>")
            .Append("<th align=\"right\" style=\"").Append(cell).Append("\">Qty</th>")
            .Append("<th align=\"right\" style=\"").Append(cell).Append("\">Cost / unit</th>")
            .Append("<th align=\"right\" style=\"").Append(cell).Append("\">Total</th>")
            .Append("</tr></thead><tbody>");

        foreach (var line in po.Lines)
        {
            html.Append("<tr>")
                .Append("<td style=\"").Append(cell).Append("\">").Append(E(line.ProductName))
                .Append("<br><span style=\"color:#5C6560;font-size:12px;\">").Append(E(line.Sku)).Append("</span></td>")
                .Append("<td align=\"right\" style=\"").Append(cell).Append("\">").Append(E($"{Qty(line.OrderedQty)} {line.UnitName}")).Append("</td>")
                .Append("<td align=\"right\" style=\"").Append(cell).Append("\">").Append(E(Money(line.CostPerUnit))).Append("</td>")
                .Append("<td align=\"right\" style=\"").Append(cell).Append("\">").Append(E(Money(line.LineTotal))).Append("</td>")
                .Append("</tr>");
        }

        html.Append("</tbody><tfoot><tr>")
            .Append("<td colspan=\"3\" align=\"right\" style=\"").Append(cell).Append("\"><strong>PO total</strong></td>")
            .Append("<td align=\"right\" style=\"").Append(cell).Append("\"><strong>").Append(E(Money(po.Total))).Append("</strong></td>")
            .Append("</tr></tfoot></table>");

        html.Append("<p>Expected delivery: <strong>").Append(E(Date(po.ExpectedDate))).Append("</strong><br>")
            .Append("Payment terms: <strong>").Append(E(terms)).Append("</strong></p>");
        if (!string.IsNullOrWhiteSpace(po.Note))
        {
            html.Append("<p>Note: ").Append(E(po.Note)).Append("</p>");
        }

        html.Append("<p>Thank you,<br>").Append(E(storeName)).Append("</p></body></html>");
        return html.ToString();
    }

    private static string Text(PurchaseOrderDto po, string storeName, string terms)
    {
        var text = new StringBuilder();
        text.Append("Good day, ").Append(po.SupplierName).AppendLine(".").AppendLine();
        text.Append("Please supply the items below for purchase order ").Append(po.Number)
            .Append(" from ").Append(storeName).AppendLine(".").AppendLine();
        foreach (var line in po.Lines)
        {
            text.Append("- ").Append(line.ProductName).Append(" (").Append(line.Sku).Append("): ")
                .Append(Qty(line.OrderedQty)).Append(' ').Append(line.UnitName)
                .Append(" x ").Append(Money(line.CostPerUnit)).Append(" = ").AppendLine(Money(line.LineTotal));
        }

        text.AppendLine().Append("PO total: ").AppendLine(Money(po.Total));
        text.Append("Expected delivery: ").AppendLine(Date(po.ExpectedDate));
        text.Append("Payment terms: ").AppendLine(terms);
        if (!string.IsNullOrWhiteSpace(po.Note))
        {
            text.Append("Note: ").AppendLine(po.Note);
        }

        text.AppendLine().AppendLine("Thank you,").Append(storeName);
        return text.ToString();
    }
}
