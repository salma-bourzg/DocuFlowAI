using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.PurchaseOrders;

public class IndexModel : PageModel
{
    private readonly AppDbContext _context;

    private readonly AuditTrailWriter _audit;

    public IndexModel(AppDbContext context, AuditTrailWriter audit)
    {
        _context = context;
        _audit = audit;
    }

    public List<PurchaseOrder> PurchaseOrders { get; private set; } = [];
    public string? Search { get; private set; }

    public async Task OnGetAsync(string? search, CancellationToken cancellationToken)
    {
        Search = search?.Trim();
        var query = _context.PurchaseOrders
            .AsNoTracking()
            .Include(order => order.Invoices)
            .Include(order => order.Lines)
            .Include(order => order.Receipts).ThenInclude(receipt => receipt.Lines)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(Search))
        {
            query = query.Where(order => order.OrderNumber.Contains(Search) || order.Supplier.Contains(Search));
        }

        PurchaseOrders = await query
            .OrderByDescending(order => order.OrderDate)
            .ThenByDescending(order => order.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostCancelAsync(int id, string? search, CancellationToken cancellationToken)
    {
        var order = await _context.PurchaseOrders.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (order is null) return NotFound();
        if (order.Status == "Annulé")
        {
            TempData["PurchaseOrderMessage"] = "Ce bon de commande est déjà annulé.";
            return RedirectToPage(new { search });
        }

        order.Status = "Annulé";
        _audit.Add("Annulation", "Bon de commande", order.Id,
            $"Bon {order.OrderNumber} annulé; les références et documents associés sont conservés.");
        await _context.SaveChangesAsync(cancellationToken);
        TempData["PurchaseOrderMessage"] = "Le bon de commande a été annulé; son historique est conservé.";
        return RedirectToPage(new { search });
    }

    public decimal GetBilledTotal(PurchaseOrder order) => order.Invoices
        .Where(invoice => invoice.Status != "Annulée")
        .Where(invoice => string.Equals(invoice.CurrencyCode, order.CurrencyCode, StringComparison.OrdinalIgnoreCase))
        .Sum(invoice => invoice.Total);

    public decimal GetRemainingTotal(PurchaseOrder order) =>
        Math.Max(0, order.ExpectedTotal - GetBilledTotal(order));

    public string GetReceiptProgress(PurchaseOrder order)
    {
        if (order.Lines.Count == 0) return "Articles à définir";
        var receivedLines = order.Receipts.Where(receipt => receipt.Status != "Annulée").SelectMany(receipt => receipt.Lines).ToList();
        var receivedByOrderLine = order.Lines.ToDictionary(
            orderLine => orderLine.Id,
            orderLine => receivedLines.Where(line => line.PurchaseOrderLineId == orderLine.Id)
                .Sum(line => line.QuantityReceived));
        var completeLineCount = order.Lines.Count(orderLine =>
            receivedByOrderLine[orderLine.Id] >= orderLine.QuantityOrdered - 0.001m);
        var hasAnyReceipt = receivedByOrderLine.Values.Any(quantity => quantity > 0m);

        if (!hasAnyReceipt) return "Aucune réception";
        if (completeLineCount == order.Lines.Count) return $"Réception complète · {completeLineCount}/{order.Lines.Count} lignes";

        if (order.Lines.Count == 1)
        {
            var line = order.Lines.Single();
            var received = receivedByOrderLine[line.Id];
            var remaining = Math.Max(0m, line.QuantityOrdered - received);
            return $"Partiellement reçu : {FormatQuantity(received)} / {FormatQuantity(line.QuantityOrdered)} · {FormatQuantity(remaining)} en attente";
        }

        var pendingLineCount = order.Lines.Count(orderLine =>
            receivedByOrderLine[orderLine.Id] < orderLine.QuantityOrdered - 0.001m);
        return $"Partiellement reçu · {completeLineCount}/{order.Lines.Count} lignes complètes · {pendingLineCount} ligne(s) à compléter";
    }

    public string GetDisplayStatus(PurchaseOrder order)
    {
        if (order.Status == "Annulé") return order.Status;
        var billed = GetBilledTotal(order);
        var activeInvoices = order.Invoices.Where(invoice => invoice.Status != "Annulée");
        var hasMismatch = activeInvoices.Any(invoice =>
            invoice.MatchStatus == "Non conforme" ||
            !string.Equals(invoice.Supplier.Trim(), order.Supplier.Trim(), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(invoice.CurrencyCode, order.CurrencyCode, StringComparison.OrdinalIgnoreCase));
        if (hasMismatch || billed > order.ExpectedTotal) return "Écart à vérifier";
        var allLinesReceived = false;
        if (order.Lines.Count > 0)
        {
            var received = order.Receipts.Where(receipt => receipt.Status != "Annulée").SelectMany(receipt => receipt.Lines).ToList();
            var hasAnyReceipt = received.Any(line => line.QuantityReceived > 0m);
            allLinesReceived = order.Lines.All(orderLine =>
                received.Where(line => line.PurchaseOrderLineId == orderLine.Id).Sum(line => line.QuantityReceived) >= orderLine.QuantityOrdered - 0.001m);
            if (hasAnyReceipt && !allLinesReceived) return "Partiellement reçu";
        }
        if (billed >= order.ExpectedTotal && billed > 0) return "Facturé";
        if (billed > 0) return "Partiellement facturé";
        if (allLinesReceived) return "Réceptionné";
        return "Ouvert";
    }

    public string GetStatusClass(PurchaseOrder order) => GetDisplayStatus(order) switch
    {
        "Facturé" => "po-status-billed",
        "Écart à vérifier" => "po-status-review",
        "Réceptionné" => "status-paid",
        "Partiellement reçu" => "po-status-partial",
        _ => "po-status-open"
    };

    private static string FormatQuantity(decimal quantity) =>
        quantity.ToString("0.###", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
}
