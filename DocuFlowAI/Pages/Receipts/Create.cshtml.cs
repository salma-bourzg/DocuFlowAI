using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Receipts;

public class CreateModel(AppDbContext context, AuditTrailWriter audit, ThreeWayMatchService matcher) : PageModel
{
    [BindProperty] public ReceiptInput Input { get; set; } = new();
    [BindProperty] public bool ReturnToExceptions { get; set; }
    public List<PurchaseOrder> AvailableOrders { get; private set; } = [];
    public PurchaseOrder? SelectedOrder { get; private set; }

    public async Task OnGetAsync(int? purchaseOrderId, bool returnToExceptions, CancellationToken cancellationToken)
    {
        Input.ReceivedAt = DateTime.Today;
        Input.PurchaseOrderId = purchaseOrderId;
        ReturnToExceptions = returnToExceptions;
        Input.ReceiptNumber = await SuggestReceiptNumberAsync(cancellationToken);
        await LoadFormAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        Input.ReceiptNumber = (Input.ReceiptNumber ?? "").Trim();
        Input.DeliveryNoteNumber = Input.DeliveryNoteNumber?.Trim();
        Input.Lines ??= [];
        await LoadFormAsync(cancellationToken);

        var order = Input.PurchaseOrderId.HasValue
            ? await context.PurchaseOrders.Include(item => item.Lines)
                .Include(item => item.Receipts).ThenInclude(item => item.Lines)
                .SingleOrDefaultAsync(item => item.Id == Input.PurchaseOrderId.Value, cancellationToken)
            : null;

        if (order is null)
            ModelState.AddModelError("Input.PurchaseOrderId", "Choisis un bon de commande valide.");
        else if (order.Status == "Annulé")
            ModelState.AddModelError("Input.PurchaseOrderId", "Un bon annulé ne peut pas recevoir de livraison.");

        if (order is not null)
        {
            if (order.Lines.Count == 0)
                ModelState.AddModelError("Input.PurchaseOrderId", "Ce bon ne contient aucune ligne à réceptionner.");
            else if (order.Lines.All(orderLine => order.Receipts.Where(receipt => receipt.Status != "Annulée")
                .SelectMany(receipt => receipt.Lines).Where(line => line.PurchaseOrderLineId == orderLine.Id)
                .Sum(line => line.QuantityReceived) >= orderLine.QuantityOrdered - 0.001m))
                ModelState.AddModelError("Input.PurchaseOrderId", "Toutes les quantités de ce bon ont déjà été réceptionnées.");

            var postedLineIds = Input.Lines.Select(line => line.PurchaseOrderLineId).ToHashSet();
            if (Input.Lines.Any(line => order.Lines.All(item => item.Id != line.PurchaseOrderLineId)) ||
                order.Lines.Any(line => !postedLineIds.Contains(line.Id)))
            {
                ModelState.AddModelError("Input.Lines", "Les lignes reçues ne correspondent pas aux articles du bon choisi.");
            }

            foreach (var inputLine in Input.Lines.Where(line => line.QuantityReceived > 0m))
            {
                var orderLine = order.Lines.SingleOrDefault(line => line.Id == inputLine.PurchaseOrderLineId);
                if (orderLine is null) continue;
                var alreadyReceived = order.Receipts.Where(receipt => receipt.Status != "Annulée")
                    .SelectMany(receipt => receipt.Lines)
                    .Where(line => line.PurchaseOrderLineId == orderLine.Id)
                    .Sum(line => line.QuantityReceived);
                if (alreadyReceived + inputLine.QuantityReceived > orderLine.QuantityOrdered + 0.001m)
                    ModelState.AddModelError($"Input.Lines[{Input.Lines.IndexOf(inputLine)}].QuantityReceived",
                        $"La quantité totale reçue pour « {orderLine.Description} » dépasserait la quantité commandée ({orderLine.QuantityOrdered:N3}).");
            }
        }

        var linesToReceive = Input.Lines.Where(line => line.QuantityReceived > 0m).ToList();
        if (linesToReceive.Count == 0)
            ModelState.AddModelError("Input.Lines", "Indique une quantité reçue sur au moins un article.");
        if (Input.ReceivedAt.Date > DateTime.Today)
            ModelState.AddModelError("Input.ReceivedAt", "La date de réception ne peut pas être dans le futur.");
        if (await context.Receipts.AnyAsync(item => item.ReceiptNumber == Input.ReceiptNumber, cancellationToken))
        {
            ModelState.AddModelError("Input.ReceiptNumber", "Ce numéro de réception existe déjà.");
            Input.ReceiptNumber = await SuggestReceiptNumberAsync(cancellationToken);
            ModelState.Remove("Input.ReceiptNumber");
            ModelState.AddModelError("Input.ReceiptNumber", "Ce numéro existait déjà; un nouveau numéro libre a été proposé. Vérifie-le avant de réessayer.");
        }

        if (!ModelState.IsValid || order is null) return Page();

        var hadOutstandingQuantities = PurchaseOrderStatusCalculator.HasOutstandingQuantities(order);
        var receivedBefore = order.Lines.ToDictionary(line => line.Id, line => order.Receipts
            .Where(existing => existing.Status != "Annulée")
            .SelectMany(existing => existing.Lines)
            .Where(existingLine => existingLine.PurchaseOrderLineId == line.Id)
            .Sum(existingLine => existingLine.QuantityReceived));

        var receipt = new Receipt
        {
            ReceiptNumber = Input.ReceiptNumber,
            PurchaseOrderId = order.Id,
            ReceivedAt = Input.ReceivedAt.Date,
            DeliveryNoteNumber = string.IsNullOrWhiteSpace(Input.DeliveryNoteNumber) ? null : Input.DeliveryNoteNumber,
            Notes = string.IsNullOrWhiteSpace(Input.Notes) ? null : Input.Notes.Trim(),
            ReceivedByUserId = User.FindFirstValue(ClaimTypes.NameIdentifier),
            Lines = linesToReceive.Select(line => new ReceiptLine
            {
                PurchaseOrderLineId = line.PurchaseOrderLineId,
                QuantityReceived = line.QuantityReceived
            }).ToList()
        };

        context.Receipts.Add(receipt);
        var receivedAfter = order.Lines.ToDictionary(line => line.Id, line =>
            receivedBefore[line.Id] + linesToReceive.Where(item => item.PurchaseOrderLineId == line.Id).Sum(item => item.QuantityReceived));
        order.Status = order.Lines.All(line => receivedAfter[line.Id] >= line.QuantityOrdered - 0.001m)
            ? "Réceptionné"
            : "Partiellement réceptionné";
        if (hadOutstandingQuantities && order.Lines.All(line => receivedAfter[line.Id] >= line.QuantityOrdered - 0.001m))
            audit.Add("Reliquat soldé", "Bon de commande", order.OrderNumber,
                $"Le reliquat du bon {order.OrderNumber} a été réceptionné au complet.");

        audit.Add("Création", "Réception", receipt.ReceiptNumber,
            $"Réception {receipt.ReceiptNumber} enregistrée pour le bon {order.OrderNumber}.");
        await context.SaveChangesAsync(cancellationToken);
        await matcher.ReevaluatePurchaseOrderAsync(order.Id, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);

        if (ReturnToExceptions)
        {
            TempData["ExceptionMessage"] = "L’arrivage est enregistré. Les quantités et les factures ont été réévaluées.";
            return RedirectToPage("/Admin/Exceptions");
        }
        TempData["ReceiptMessage"] = "La réception a été enregistrée. Les factures liées ont été réévaluées.";
        return RedirectToPage("./Details", new { id = receipt.Id });
    }

    private async Task LoadFormAsync(CancellationToken cancellationToken)
    {
        var candidateOrders = await context.PurchaseOrders.AsNoTracking()
            .Where(item => item.Status != "Annulé")
            .Include(item => item.Lines)
            .Include(item => item.Receipts).ThenInclude(receipt => receipt.Lines)
            .OrderByDescending(item => item.OrderDate).ThenBy(item => item.OrderNumber)
            .ToListAsync(cancellationToken);
        AvailableOrders = candidateOrders.Where(order => order.Lines.Any(orderLine =>
        {
            var received = order.Receipts.Where(receipt => receipt.Status != "Annulée")
                .SelectMany(receipt => receipt.Lines)
                .Where(receiptLine => receiptLine.PurchaseOrderLineId == orderLine.Id)
                .Sum(receiptLine => receiptLine.QuantityReceived);
            return received < orderLine.QuantityOrdered - 0.001m;
        })).ToList();

        SelectedOrder = Input.PurchaseOrderId.HasValue
            ? await context.PurchaseOrders.AsNoTracking().Include(item => item.Lines)
                .Include(item => item.Receipts).ThenInclude(item => item.Lines)
                .SingleOrDefaultAsync(item => item.Id == Input.PurchaseOrderId.Value, cancellationToken)
            : null;

        if (SelectedOrder is not null)
        {
            var postedQuantities = Input.Lines
                .Where(line => line.PurchaseOrderLineId != 0)
                .GroupBy(line => line.PurchaseOrderLineId)
                .ToDictionary(group => group.Key, group => group.First().QuantityReceived);
            Input.Lines = SelectedOrder.Lines.OrderBy(line => line.Id).Select(line =>
            {
                var alreadyReceived = SelectedOrder.Receipts
                    .Where(receipt => receipt.Status != "Annulée")
                    .SelectMany(receipt => receipt.Lines)
                    .Where(item => item.PurchaseOrderLineId == line.Id)
                    .Sum(item => item.QuantityReceived);
                var lineIndex = SelectedOrder.Lines.OrderBy(item => item.Id).ToList().FindIndex(item => item.Id == line.Id);
                foreach (var field in new[] { "Description", "QuantityOrdered", "AlreadyReceived" })
                    ModelState.Remove($"Input.Lines[{lineIndex}].{field}");

                return new ReceiptLineInput
                {
                    PurchaseOrderLineId = line.Id,
                    Description = line.Description,
                    QuantityOrdered = line.QuantityOrdered,
                    AlreadyReceived = alreadyReceived,
                    QuantityReceived = postedQuantities.GetValueOrDefault(line.Id)
                };
            }).ToList();
        }
    }

    private async Task<string> SuggestReceiptNumberAsync(CancellationToken cancellationToken)
    {
        var prefix = $"REC-{DateTime.Today.Year}-";
        var existing = await context.Receipts.AsNoTracking()
            .Where(item => item.ReceiptNumber.StartsWith(prefix))
            .Select(item => item.ReceiptNumber)
            .ToListAsync(cancellationToken);
        var used = existing.Select(number =>
        {
            var suffix = number[prefix.Length..];
            return int.TryParse(suffix, out var sequence) ? sequence : 0;
        }).ToHashSet();

        var next = 1;
        while (used.Contains(next)) next++;
        return $"{prefix}{next:000}";
    }

    public sealed class ReceiptInput
    {
        [Required(ErrorMessage = "Le numéro de réception est obligatoire."), StringLength(60)]
        public string ReceiptNumber { get; set; } = "";
        [Required(ErrorMessage = "Sélectionne un bon de commande.")]
        public int? PurchaseOrderId { get; set; }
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
        [Range(typeof(decimal), "0", "1000000000", ErrorMessage = "La quantité reçue ne peut pas être négative.")]
        public decimal QuantityReceived { get; set; }
    }
}
