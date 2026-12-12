using DocuFlowAI.Models;

namespace DocuFlowAI.Services;

public static class InvoicePurchaseOrderLinker
{
    public static PurchaseOrder? FindOrder(
        IEnumerable<PurchaseOrder> orders,
        string? invoiceNumber,
        string? supplier,
        string? recognizedText,
        IEnumerable<(string? Reference, string? Description)> invoiceLines)
    {
        var availableOrders = orders.Where(order => order.Status != "Annulé").ToList();
        var normalizedText = Normalize(recognizedText);
        var ordersMentionedInDocument = availableOrders
            .Where(order => !string.IsNullOrWhiteSpace(order.OrderNumber) &&
                normalizedText.Contains(Normalize(order.OrderNumber), StringComparison.Ordinal))
            .ToList();
        if (ordersMentionedInDocument.Count == 1)
            return ordersMentionedInDocument[0];
        if (ordersMentionedInDocument.Count > 1)
            return null;

        var lines = invoiceLines.ToList();
        var normalizedNumber = Normalize(invoiceNumber);
        var numberMatches = availableOrders
            .Where(order => Normalize(order.OrderNumber) == normalizedNumber &&
                SameValue(order.Supplier, supplier) &&
                (lines.Count == 0 || lines.Any(invoiceLine =>
                    order.Lines.Any(orderLine => Matches(orderLine, invoiceLine.Reference, invoiceLine.Description)))))
            .ToList();
        if (numberMatches.Count == 1)
            return numberMatches[0];

        if (string.IsNullOrWhiteSpace(supplier) || lines.Count == 0)
            return null;

        var matchingOrders = availableOrders.Where(order =>
            SameValue(order.Supplier, supplier) &&
            lines.Any(invoiceLine => order.Lines.Any(orderLine => Matches(orderLine, invoiceLine.Reference, invoiceLine.Description))))
            .ToList();

        return matchingOrders.Count == 1 ? matchingOrders[0] : null;
    }

    public static PurchaseOrderLine? FindLine(
        IEnumerable<PurchaseOrderLine> orderLines,
        string? reference,
        string? description)
    {
        var matches = FindMatchingLines(orderLines, reference, description);
        return matches.Count == 1 ? matches[0] : null;
    }

    public static List<PurchaseOrderLine> FindMatchingLines(
        IEnumerable<PurchaseOrderLine> orderLines,
        string? reference,
        string? description)
    {
        var lines = orderLines.ToList();
        var normalizedReference = Normalize(reference);
        if (normalizedReference.Length >= 4)
        {
            var referenceMatches = lines
                .Where(line => Normalize(line.ItemReference) == normalizedReference)
                .ToList();
            if (referenceMatches.Count > 0)
                return referenceMatches;
        }

        var normalizedDescription = Normalize(description);
        if (normalizedDescription.Length < 6)
            return [];

        var descriptionMatches = lines.Where(line =>
        {
            var orderDescription = Normalize(line.Description);
            return orderDescription == normalizedDescription ||
                orderDescription.StartsWith(normalizedDescription, StringComparison.Ordinal) ||
                normalizedDescription.StartsWith(orderDescription, StringComparison.Ordinal);
        }).ToList();

        return descriptionMatches;
    }

    private static bool Matches(PurchaseOrderLine orderLine, string? reference, string? description) =>
        FindMatchingLines([orderLine], reference, description).Count > 0;

    private static bool SameValue(string? left, string? right) =>
        Normalize(left).Length > 0 && Normalize(left) == Normalize(right);

    private static string Normalize(string? value) => new((value ?? "")
        .Where(char.IsLetterOrDigit)
        .Select(char.ToUpperInvariant)
        .ToArray());
}
