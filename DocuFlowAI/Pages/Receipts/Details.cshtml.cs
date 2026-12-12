using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Receipts;

public class DetailsModel(AppDbContext context, AuditTrailWriter audit, ThreeWayMatchService matcher) : PageModel
{
    public Receipt Receipt { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
    {
        var receipt = await context.Receipts.AsNoTracking()
            .Include(item => item.PurchaseOrder)
            .Include(item => item.Lines).ThenInclude(line => line.PurchaseOrderLine)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (receipt is null) return NotFound();
        Receipt = receipt;
        return Page();
    }

    public async Task<IActionResult> OnPostCancelAsync(int id, CancellationToken cancellationToken)
    {
        var receipt = await context.Receipts
            .Include(item => item.PurchaseOrder).ThenInclude(order => order.Invoices)
            .Include(item => item.PurchaseOrder).ThenInclude(order => order.Lines)
            .Include(item => item.PurchaseOrder).ThenInclude(order => order.Receipts).ThenInclude(item => item.Lines)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (receipt is null) return NotFound();
        if (receipt.Status == "Annulée")
        {
            TempData["ReceiptMessage"] = "Cette réception était déjà annulée.";
            return RedirectToPage(new { id });
        }

        var wasComplete = !PurchaseOrderStatusCalculator.HasOutstandingQuantities(receipt.PurchaseOrder);
        receipt.Status = "Annulée";
        PurchaseOrderStatusCalculator.Recalculate(receipt.PurchaseOrder);
        if (wasComplete && PurchaseOrderStatusCalculator.HasOutstandingQuantities(receipt.PurchaseOrder))
            audit.Add("Reliquat rouvert", "Bon de commande", receipt.PurchaseOrder.OrderNumber,
                $"Un reliquat de livraison a été rouvert après l’annulation de la réception {receipt.ReceiptNumber}.");
        audit.Add("Annulation", "Réception", receipt.ReceiptNumber,
            $"Réception {receipt.ReceiptNumber} annulée; les quantités ne comptent plus dans le rapprochement.");
        await context.SaveChangesAsync(cancellationToken);
        await matcher.ReevaluatePurchaseOrderAsync(receipt.PurchaseOrderId, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        TempData["ReceiptMessage"] = "La réception a été annulée et les factures liées ont été réévaluées.";
        return RedirectToPage(new { id });
    }
}
