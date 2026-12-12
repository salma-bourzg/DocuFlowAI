using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Invoices;

public class DetailsModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly AuditTrailWriter _audit;
    private readonly ThreeWayMatchService _matcher;
    public Invoice Invoice { get; private set; } = null!;
    public List<MatchFinding> MatchFindings { get; private set; } = [];

    public DetailsModel(AppDbContext context, AuditTrailWriter audit, ThreeWayMatchService matcher)
    {
        _context = context;
        _audit = audit;
        _matcher = matcher;
    }

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        if (id is null) return NotFound();

        var invoice = await _context.Invoices
            .Include(item => item.PurchaseOrder)
            .ThenInclude(order => order!.Invoices)
            .Include(item => item.Lines)
            .ThenInclude(line => line.PurchaseOrderLine)
            .Include(item => item.PurchaseOrder)
            .ThenInclude(order => order!.Receipts)
            .ThenInclude(receipt => receipt.Lines)
            .SingleOrDefaultAsync(item => item.Id == id.Value, cancellationToken);

        if (invoice is null) return NotFound();
        Invoice = invoice;
        if (!string.IsNullOrWhiteSpace(invoice.MatchFindingsJson))
        {
            try { MatchFindings = JsonSerializer.Deserialize<List<MatchFinding>>(invoice.MatchFindingsJson) ?? []; }
            catch (JsonException) { MatchFindings = []; }
        }
        return Page();
    }

    public async Task<IActionResult> OnPostCancelAsync(int id, CancellationToken cancellationToken)
    {
        var invoice = await _context.Invoices.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (invoice is null) return NotFound();
        if (invoice.Status == "Payée")
        {
            TempData["InvoiceMessage"] = "Une facture déjà payée ne peut pas être annulée depuis cette page.";
            return RedirectToPage(new { id });
        }
        if (invoice.Status == "Annulée")
        {
            TempData["InvoiceMessage"] = "Cette facture est déjà annulée.";
            return RedirectToPage(new { id });
        }

        invoice.Status = "Annulée";
        invoice.MatchStatus = "Annulé";
        invoice.DiscrepancyDecisionStatus = "Sans objet";
        _audit.Add("Annulation", "Facture", invoice.Number,
            $"Facture {invoice.Number} annulée; le fichier et les lignes sont conservés dans l’historique.");
        await _context.SaveChangesAsync(cancellationToken);
        if (invoice.PurchaseOrderId.HasValue)
        {
            await _matcher.ReevaluatePurchaseOrderAsync(invoice.PurchaseOrderId.Value, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }
        TempData["InvoiceMessage"] = "La facture a été annulée; elle reste consultable dans l’historique.";
        return RedirectToPage(new { id });
    }
}
