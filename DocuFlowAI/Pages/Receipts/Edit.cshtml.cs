using System.ComponentModel.DataAnnotations;
using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Receipts;

public class EditModel(AppDbContext context, AuditTrailWriter audit, ThreeWayMatchService matcher) : PageModel
{
    [BindProperty] public ReceiptInput Input { get; set; } = new();
    public Receipt Receipt { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
    {
        var receipt = await LoadReceiptAsync(id, cancellationToken);
        if (receipt is null || receipt.Status == "Annulée") return NotFound();
        Receipt = receipt;
        Input = new ReceiptInput
        {
            ReceiptNumber = receipt.ReceiptNumber,
            ReceivedAt = receipt.ReceivedAt,
            DeliveryNoteNumber = receipt.DeliveryNoteNumber ?? "",
            Notes = receipt.Notes ?? "",
            Lines = BuildLines(receipt, receipt.PurchaseOrder)
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id, CancellationToken cancellationToken)
    {
        Input.ReceiptNumber = (Input.ReceiptNumber ?? "").Trim();
        Input.DeliveryNoteNumber = Input.DeliveryNoteNumber?.Trim();
        Input.Notes = Input.Notes?.Trim();
        Input.Lines ??= [];
        var receipt = await LoadReceiptAsync(id, cancellationToken);
        if (receipt is null || receipt.Status == "Annulée") return NotFound();
        Receipt = receipt;

        if (await context.Receipts.AnyAsync(item => item.Id != id && item.ReceiptNumber == Input.ReceiptNumber, cancellationToken))
            ModelState.AddModelError("Input.ReceiptNumber", "Ce numéro de réception est déjà utilisé.");
        if (Input.ReceivedAt.Date > DateTime.Today)
            ModelState.AddModelError("Input.ReceivedAt", "La date de réception ne peut pas être dans le futur.");

        var orderLines = receipt.PurchaseOrder.Lines.OrderBy(line => line.Id).ToList();
        var postedIds = Input.Lines.Select(line => line.PurchaseOrderLineId).ToList();
        if (postedIds.Count != orderLines.Count || postedIds.Distinct().Count() != postedIds.Count ||
            orderLines.Any(line => !postedIds.Contains(line.Id)) || postedIds.Any(lineId => orderLines.All(line => line.Id != lineId)))
            ModelState.AddModelError("Input.Lines", "Les lignes ne correspondent plus au bon de commande.");

        var linesToSave = new List<ReceiptLine>();
        foreach (var inputLine in Input.Lines)
        {
            var orderLine = orderLines.SingleOrDefault(line => line.Id == inputLine.PurchaseOrderLineId);
            if (orderLine is null) continue;
            var alreadyReceivedElsewhere = receipt.PurchaseOrder.Receipts
                .Where(other => other.Id != receipt.Id && other.Status != "Annulée")
                .SelectMany(other => other.Lines)
                .Where(line => line.PurchaseOrderLineId == orderLine.Id)
                .Sum(line => line.QuantityReceived);
            var remaining = Math.Max(0m, orderLine.QuantityOrdered - alreadyReceivedElsewhere);
            if (inputLine.QuantityReceived < 0m || inputLine.QuantityReceived > remaining + 0.001m)
                ModelState.AddModelError($"Input.Lines[{Input.Lines.IndexOf(inputLine)}].QuantityReceived",
                    $"La quantité maximale pour « {orderLine.Description} » est {remaining:N3}.");
            if (inputLine.QuantityReceived > 0m)
                linesToSave.Add(new ReceiptLine { PurchaseOrderLineId = orderLine.Id, QuantityReceived = inputLine.QuantityReceived });
        }
        if (linesToSave.Count == 0)
            ModelState.AddModelError("Input.Lines", "Indique une quantité reçue sur au moins un article.");

        if (!ModelState.IsValid)
        {
            Input.Lines = BuildLines(receipt, receipt.PurchaseOrder, Input.Lines);
            return Page();
        }

        var oldNumber = receipt.ReceiptNumber;
        var hadOutstandingQuantities = PurchaseOrderStatusCalculator.HasOutstandingQuantities(receipt.PurchaseOrder);
        context.ReceiptLines.RemoveRange(receipt.Lines);
        receipt.ReceiptNumber = Input.ReceiptNumber;
        receipt.ReceivedAt = Input.ReceivedAt.Date;
        receipt.DeliveryNoteNumber = string.IsNullOrWhiteSpace(Input.DeliveryNoteNumber) ? null : Input.DeliveryNoteNumber;
        receipt.Notes = string.IsNullOrWhiteSpace(Input.Notes) ? null : Input.Notes;
        receipt.Lines = linesToSave;
        PurchaseOrderStatusCalculator.Recalculate(receipt.PurchaseOrder);
        if (hadOutstandingQuantities && !PurchaseOrderStatusCalculator.HasOutstandingQuantities(receipt.PurchaseOrder))
            audit.Add("Reliquat soldé", "Bon de commande", receipt.PurchaseOrder.OrderNumber,
                $"Le reliquat du bon {receipt.PurchaseOrder.OrderNumber} a été soldé après la modification de la réception {receipt.ReceiptNumber}.");
        else if (!hadOutstandingQuantities && PurchaseOrderStatusCalculator.HasOutstandingQuantities(receipt.PurchaseOrder))
            audit.Add("Reliquat rouvert", "Bon de commande", receipt.PurchaseOrder.OrderNumber,
                $"Un reliquat de livraison a été rouvert après la modification de la réception {receipt.ReceiptNumber}.");
        audit.Add("Modification", "Réception", receipt.ReceiptNumber, $"Réception {oldNumber} modifiée.");
        await context.SaveChangesAsync(cancellationToken);
        await matcher.ReevaluatePurchaseOrderAsync(receipt.PurchaseOrderId, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        TempData["ReceiptMessage"] = "La réception a été modifiée et les factures liées ont été réévaluées.";
        return RedirectToPage("./Details", new { id = receipt.Id });
    }

    private Task<Receipt?> LoadReceiptAsync(int id, CancellationToken cancellationToken) => context.Receipts
        .Include(item => item.Lines)
        .Include(item => item.PurchaseOrder).ThenInclude(order => order.Lines)
        .Include(item => item.PurchaseOrder).ThenInclude(order => order.Receipts).ThenInclude(other => other.Lines)
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    private List<ReceiptLineInput> BuildLines(Receipt receipt, PurchaseOrder order, List<ReceiptLineInput>? submitted = null)
    {
        var posted = submitted?.Where(line => line.PurchaseOrderLineId != 0)
            .GroupBy(line => line.PurchaseOrderLineId)
            .ToDictionary(group => group.Key, group => group.First().QuantityReceived) ?? new Dictionary<int, decimal>();

        return order.Lines.OrderBy(line => line.Id).Select(line =>
        {
            var receivedElsewhere = order.Receipts
                .Where(other => other.Id != receipt.Id && other.Status != "Annulée")
                .SelectMany(other => other.Lines)
                .Where(other => other.PurchaseOrderLineId == line.Id)
                .Sum(other => other.QuantityReceived);
            var currentQuantity = submitted is null
                ? receipt.Lines.Where(item => item.PurchaseOrderLineId == line.Id).Sum(item => item.QuantityReceived)
                : posted.GetValueOrDefault(line.Id);
            var index = order.Lines.OrderBy(item => item.Id).ToList().FindIndex(item => item.Id == line.Id);
            foreach (var field in new[] { "Description", "QuantityOrdered", "AlreadyReceived" })
                ModelState.Remove($"Input.Lines[{index}].{field}");
            return new ReceiptLineInput
            {
                PurchaseOrderLineId = line.Id,
                Description = line.Description,
                QuantityOrdered = line.QuantityOrdered,
                AlreadyReceived = receivedElsewhere,
                QuantityReceived = currentQuantity
            };
        }).ToList();
    }

    public sealed class ReceiptInput
    {
        [Required(ErrorMessage = "Le numéro de réception est obligatoire."), StringLength(60)]
        public string ReceiptNumber { get; set; } = "";
        [DataType(DataType.Date)] public DateTime ReceivedAt { get; set; } = DateTime.Today;
        [StringLength(100)] public string? DeliveryNoteNumber { get; set; }
        [StringLength(1000)] public string? Notes { get; set; }
        public List<ReceiptLineInput> Lines { get; set; } = [];
    }

    public sealed class ReceiptLineInput
    {
        public int PurchaseOrderLineId { get; set; }
        public string Description { get; set; } = "";
        public decimal QuantityOrdered { get; set; }
        public decimal AlreadyReceived { get; set; }
        [Range(typeof(decimal), "0", "1000000000", ErrorMessage = "La quantité ne peut pas être négative.")]
        public decimal QuantityReceived { get; set; }
    }
}
