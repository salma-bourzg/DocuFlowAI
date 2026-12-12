using System.Text.Json;
using DocuFlowAI.Data;
using DocuFlowAI.Models;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Services;

public sealed record MatchFinding(string Category, string Message);
public sealed record ThreeWayMatchResult(string Status, IReadOnlyList<MatchFinding> Findings)
{
    public string FindingsJson => JsonSerializer.Serialize(Findings);
}

public sealed class ThreeWayMatchService(AppDbContext context, AuditTrailWriter audit)
{
    public async Task<ThreeWayMatchResult> EvaluateAsync(Invoice invoice, CancellationToken cancellationToken = default)
    {
        var findings = new List<MatchFinding>();
        var hasIncompleteData = false;
        var hasViolation = false;

        if (invoice.PurchaseOrderId is null)
        {
            findings.Add(new("Incomplet", "Aucun bon de commande n’est associé à la facture."));
            return new("Incomplet", findings);
        }

        var order = await context.PurchaseOrders.AsNoTracking()
            .Include(item => item.Lines)
            .Include(item => item.Receipts).ThenInclude(item => item.Lines)
            .SingleOrDefaultAsync(item => item.Id == invoice.PurchaseOrderId, cancellationToken);
        if (order is null)
        {
            findings.Add(new("Incomplet", "Le bon de commande associé n’existe plus."));
            return new("Incomplet", findings);
        }

        if (!string.Equals(order.Supplier.Trim(), invoice.Supplier.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(new("Non conforme", "Le fournisseur de la facture diffère de celui du bon."));
            hasViolation = true;
        }

        if (!string.Equals(order.CurrencyCode, invoice.CurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(new("Non conforme", $"La devise de la facture ({invoice.CurrencyCode}) diffère de celle du bon ({order.CurrencyCode})."));
            hasViolation = true;
        }

        if (order.Lines.Count == 0)
        {
            findings.Add(new("Incomplet", "Le bon ne contient pas encore de lignes d’articles."));
            hasIncompleteData = true;
        }
        if (invoice.Lines.Count == 0)
        {
            findings.Add(new("Incomplet", "La facture ne contient pas de lignes d’articles à rapprocher."));
            hasIncompleteData = true;
        }

        var allReceiptLines = order.Receipts.Where(receipt => receipt.Status != "Annulée")
            .SelectMany(receipt => receipt.Lines).ToList();
        if (allReceiptLines.Count == 0)
        {
            findings.Add(new("Incomplet", "Aucune réception n’est enregistrée pour ce bon."));
            hasIncompleteData = true;
        }

        if (string.Equals(order.CurrencyCode, invoice.CurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            var previouslyBilled = await context.Invoices.AsNoTracking()
                .Where(item => item.PurchaseOrderId == order.Id && item.Id != invoice.Id && item.Status != "Annulée" && item.CurrencyCode == order.CurrencyCode)
                .SumAsync(item => (decimal?)item.Total, cancellationToken) ?? 0m;
            if (previouslyBilled + invoice.Total > order.ExpectedTotal + 0.01m)
            {
                findings.Add(new("Non conforme", $"Le montant cumulé facturé dépasse le budget du bon de {previouslyBilled + invoice.Total - order.ExpectedTotal:N2} {order.CurrencyCode}."));
                hasViolation = true;
            }
        }

        if (order.Lines.Count > 0 && invoice.Lines.Count > 0)
        {
            var previousLines = await context.InvoiceLines.AsNoTracking()
                .Where(item => item.PurchaseOrderLineId.HasValue && item.InvoiceId != invoice.Id && item.Invoice.Status != "Annulée")
                .Select(item => new { item.PurchaseOrderLineId, item.Quantity })
                .ToListAsync(cancellationToken);
            var previousByOrderLine = previousLines
                .GroupBy(item => item.PurchaseOrderLineId!.Value)
                .ToDictionary(group => group.Key, group => group.Sum(item => item.Quantity));

            foreach (var invoiceLine in invoice.Lines)
            {
                var matchingLines = invoiceLine.PurchaseOrderLineId.HasValue
                    ? order.Lines.Where(item => item.Id == invoiceLine.PurchaseOrderLineId.Value).ToList()
                    : FindMatchingLines(order.Lines, invoiceLine);

                if (matchingLines.Count != 1)
                {
                    findings.Add(new(matchingLines.Count == 0 ? "Non conforme" : "Incomplet",
                        matchingLines.Count == 0
                            ? $"L’article « {invoiceLine.Description} » ne figure pas sur le bon."
                            : $"L’article « {invoiceLine.Description} » correspond à plusieurs lignes du bon; une association manuelle est nécessaire."));
                    hasViolation |= matchingLines.Count == 0;
                    hasIncompleteData |= matchingLines.Count > 1;
                    continue;
                }

                var orderLine = matchingLines[0];
                invoiceLine.PurchaseOrderLineId = orderLine.Id;
                if (Math.Abs(invoiceLine.UnitPrice - orderLine.UnitPrice) > 0.01m)
                {
                    findings.Add(new("Non conforme", $"Le prix unitaire de « {orderLine.Description} » diffère du bon."));
                    hasViolation = true;
                }

                var receivedQuantity = allReceiptLines
                    .Where(item => item.PurchaseOrderLineId == orderLine.Id)
                    .Sum(item => item.QuantityReceived);
                if (allReceiptLines.Count > 0)
                {
                    previousByOrderLine.TryGetValue(orderLine.Id, out var alreadyInvoicedQuantity);
                    var availableQuantity = Math.Max(0m, receivedQuantity - alreadyInvoicedQuantity);
                    if (invoiceLine.Quantity > availableQuantity + 0.001m)
                    {
                        findings.Add(new("Non conforme", $"La quantité facturée de « {orderLine.Description} » ({invoiceLine.Quantity:N3}) dépasse la quantité reçue encore disponible ({availableQuantity:N3})."));
                        hasViolation = true;
                    }
                }
            }

            var calculatedTotal = invoice.Lines.Sum(item => item.TotalAmount > 0m
                ? item.TotalAmount
                : item.Quantity * item.UnitPrice * (1m + (item.TaxRate ?? 0m) / 100m));
            if (calculatedTotal > 0m && Math.Abs(calculatedTotal - invoice.Total) > 0.05m)
            {
                findings.Add(new("Non conforme", $"Le total des lignes ({calculatedTotal:N2} {invoice.CurrencyCode}) diffère du total de la facture ({invoice.Total:N2} {invoice.CurrencyCode})."));
                hasViolation = true;
            }
        }

        var status = hasViolation ? "Non conforme" : hasIncompleteData ? "Incomplet" : "Conforme";
        return new(status, findings);
    }

    public async Task ReevaluatePurchaseOrderAsync(int purchaseOrderId, CancellationToken cancellationToken = default)
    {
        var invoices = await context.Invoices
            .Where(item => item.PurchaseOrderId == purchaseOrderId && item.Status != "Annulée")
            .Include(item => item.Lines)
            .ToListAsync(cancellationToken);

        foreach (var invoice in invoices)
        {
            var previousStatus = invoice.MatchStatus;
            var result = await EvaluateAsync(invoice, cancellationToken);
            invoice.MatchStatus = result.Status;
            invoice.MatchFindingsJson = result.FindingsJson;
            invoice.MatchEvaluatedAtUtc = DateTime.UtcNow;
            invoice.DiscrepancyDecisionStatus = result.Status == "Non conforme"
                ? invoice.DiscrepancyDecisionStatus is "Approuvée" or "Rejetée" ? invoice.DiscrepancyDecisionStatus : "En attente"
                : "Sans objet";
            if (previousStatus == "Non conforme" && result.Status == "Conforme")
                audit.Add("Écart résolu", "Facture", invoice.Number,
                    $"L’écart de la facture {invoice.Number} est résolu après la mise à jour des réceptions.");
            else if (previousStatus != "Non conforme" && result.Status == "Non conforme")
                audit.Add("Nouvel écart", "Facture", invoice.Number,
                    $"Un écart de rapprochement est apparu pour la facture {invoice.Number} après une mise à jour de réception.");
        }

        var order = await context.PurchaseOrders
            .Include(item => item.Invoices)
            .Include(item => item.Lines)
            .Include(item => item.Receipts).ThenInclude(receipt => receipt.Lines)
            .SingleOrDefaultAsync(item => item.Id == purchaseOrderId, cancellationToken);
        if (order is not null) PurchaseOrderStatusCalculator.Recalculate(order);
    }

    private static List<PurchaseOrderLine> FindMatchingLines(IEnumerable<PurchaseOrderLine> orderLines, InvoiceLine invoiceLine)
    {
        if (!string.IsNullOrWhiteSpace(invoiceLine.ItemReference))
        {
            var byReference = orderLines.Where(item =>
                string.Equals(Normalize(item.ItemReference), Normalize(invoiceLine.ItemReference), StringComparison.Ordinal)).ToList();
            if (byReference.Count > 0) return byReference;
        }

        return orderLines.Where(item =>
            string.Equals(Normalize(item.Description), Normalize(invoiceLine.Description), StringComparison.Ordinal)).ToList();
    }

    private static string Normalize(string? value) => new((value ?? "")
        .Where(char.IsLetterOrDigit)
        .Select(char.ToUpperInvariant)
        .ToArray());
}
