using System.Text.Json;
using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Admin;

public class ExceptionsModel(AppDbContext context, AuditTrailWriter audit) : PageModel
{
    public List<Invoice> PendingInvoices { get; private set; } = [];
    public List<PurchaseOrder> PartialPurchaseOrders { get; private set; } = [];
    public List<AuditEvent> ResolvedItems { get; private set; } = [];

    public decimal GetReceivedQuantity(PurchaseOrder order, PurchaseOrderLine line) => order.Receipts
        .Where(receipt => receipt.Status != "Annulée")
        .SelectMany(receipt => receipt.Lines)
        .Where(receiptLine => receiptLine.PurchaseOrderLineId == line.Id)
        .Sum(receiptLine => receiptLine.QuantityReceived);

    public decimal GetRemainingQuantity(PurchaseOrder order, PurchaseOrderLine line) =>
        Math.Max(0m, line.QuantityOrdered - GetReceivedQuantity(order, line));

    public async Task OnGetAsync(CancellationToken cancellationToken) => await LoadPendingAsync(cancellationToken);

    public static List<MatchFinding> ParseFindings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<MatchFinding>>(json) ?? []; }
        catch (JsonException) { return [new("Information", "Les détails de l’analyse ne sont pas lisibles.")]; }
    }

    public async Task<IActionResult> OnPostDecideAsync(int id, string decision, string reason, CancellationToken cancellationToken)
    {
        decision = (decision ?? "").Trim().ToLowerInvariant();
        reason = (reason ?? "").Trim();
        var invoice = await context.Invoices.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (invoice is null) return NotFound();
        if (invoice.MatchStatus != "Non conforme" || invoice.DiscrepancyDecisionStatus != "En attente")
        {
            TempData["ExceptionMessage"] = "Cette facture a déjà été traitée ou ne requiert pas de validation Admin.";
            return RedirectToPage();
        }
        if (decision is not ("approve" or "reject") || reason.Length < 5 || reason.Length > 1000)
        {
            ModelState.AddModelError(string.Empty, "Choisis une décision et saisis un motif d’au moins 5 caractères.");
            await LoadPendingAsync(cancellationToken);
            return Page();
        }

        var approved = decision == "approve";
        invoice.DiscrepancyDecisionStatus = approved ? "Approuvée" : "Rejetée";
        invoice.DiscrepancyDecisionBy = User.Identity?.Name;
        invoice.DiscrepancyDecisionReason = reason;
        invoice.DiscrepancyDecisionAtUtc = DateTime.UtcNow;
        invoice.DiscrepancyReason = reason;
        if (approved)
        {
            invoice.DiscrepancyApprovedBy = User.Identity?.Name;
            invoice.DiscrepancyApprovedAtUtc = DateTime.UtcNow;
        }

        audit.Add(approved ? "Validation d’écart" : "Rejet d’écart", "Facture", invoice.Number,
            $"Facture {invoice.Number} { (approved ? "approuvée" : "rejetée") } par un administrateur.", reason);
        await context.SaveChangesAsync(cancellationToken);
        TempData["ExceptionMessage"] = approved ? "L’écart a été approuvé." : "La facture a été rejetée.";
        return RedirectToPage();
    }

    private async Task LoadPendingAsync(CancellationToken cancellationToken)
    {
        PendingInvoices = await context.Invoices.AsNoTracking()
            .Where(item => item.Status != "Annulée" && item.MatchStatus == "Non conforme" && item.DiscrepancyDecisionStatus == "En attente")
            .Include(item => item.PurchaseOrder)
            .OrderBy(item => item.Date).ThenBy(item => item.Id)
            .ToListAsync(cancellationToken);

        var orders = await context.PurchaseOrders.AsNoTracking()
            .Where(order => order.Status != "Annulé")
            .Include(order => order.Lines)
            .Include(order => order.Receipts).ThenInclude(receipt => receipt.Lines)
            .ToListAsync(cancellationToken);

        PartialPurchaseOrders = orders
            .Where(order => order.Lines.Count > 0
                && order.Receipts.Where(receipt => receipt.Status != "Annulée").SelectMany(receipt => receipt.Lines).Any(line => line.QuantityReceived > 0m)
                && order.Lines.Any(line => GetRemainingQuantity(order, line) > 0.001m))
            .OrderBy(order => order.OrderDate)
            .ThenBy(order => order.OrderNumber)
            .ToList();

        ResolvedItems = await context.AuditEvents.AsNoTracking()
            .Where(item => item.Action == "Écart résolu" || item.Action == "Reliquat soldé" ||
                item.Action == "Validation d’écart" || item.Action == "Rejet d’écart")
            .OrderByDescending(item => item.OccurredAtUtc)
            .Take(20)
            .ToListAsync(cancellationToken);
    }
}
