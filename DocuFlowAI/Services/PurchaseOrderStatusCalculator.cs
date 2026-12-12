using DocuFlowAI.Models;

namespace DocuFlowAI.Services;

public static class PurchaseOrderStatusCalculator
{
    public static bool HasOutstandingQuantities(PurchaseOrder order)
    {
        if (order.Lines.Count == 0) return false;
        var activeReceiptLines = order.Receipts.Where(receipt => receipt.Status != "Annulée")
            .SelectMany(receipt => receipt.Lines).ToList();
        return order.Lines.Any(line => activeReceiptLines
            .Where(receiptLine => receiptLine.PurchaseOrderLineId == line.Id)
            .Sum(receiptLine => receiptLine.QuantityReceived) < line.QuantityOrdered - 0.001m);
    }

    public static void Recalculate(PurchaseOrder order)
    {
        if (order.Status == "Annulé") return;

        var invoices = order.Invoices.Where(invoice => invoice.Status != "Annulée").ToList();
        var hasMismatch = invoices.Any(invoice => invoice.MatchStatus == "Non conforme" ||
            !string.Equals(invoice.Supplier.Trim(), order.Supplier.Trim(), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(invoice.CurrencyCode, order.CurrencyCode, StringComparison.OrdinalIgnoreCase));
        if (hasMismatch)
        {
            order.Status = "Écart à vérifier";
            return;
        }

        var billedTotal = invoices
            .Where(invoice => string.Equals(invoice.CurrencyCode, order.CurrencyCode, StringComparison.OrdinalIgnoreCase))
            .Sum(invoice => invoice.Total);
        if (billedTotal > order.ExpectedTotal + 0.01m)
        {
            order.Status = "Écart à vérifier";
            return;
        }

        var activeReceiptLines = order.Receipts
            .Where(receipt => receipt.Status != "Annulée")
            .SelectMany(receipt => receipt.Lines)
            .ToList();
        var anyReceived = activeReceiptLines.Any(line => line.QuantityReceived > 0m);
        var allReceived = order.Lines.Count > 0 && order.Lines.All(line =>
            activeReceiptLines.Where(receiptLine => receiptLine.PurchaseOrderLineId == line.Id)
                .Sum(receiptLine => receiptLine.QuantityReceived) >= line.QuantityOrdered - 0.001m);

        if (anyReceived && !allReceived)
            order.Status = "Partiellement réceptionné";
        else if (billedTotal >= order.ExpectedTotal && billedTotal > 0m)
            order.Status = "Facturé";
        else if (billedTotal > 0m)
            order.Status = "Partiellement facturé";
        else if (allReceived)
            order.Status = "Réceptionné";
        else if (anyReceived)
            order.Status = "Partiellement réceptionné";
        else
            order.Status = "Ouvert";
    }
}
