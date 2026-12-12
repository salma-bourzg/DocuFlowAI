using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Invoices;

public class EditModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly AuditTrailWriter _audit;
    private readonly ThreeWayMatchService _matcher;

    [BindProperty]
    public Invoice Invoice { get; set; } = new();

    [BindProperty]
    public List<InvoiceLineInput> InvoiceLines { get; set; } = [];

    public List<PurchaseOrder> AvailablePurchaseOrders { get; private set; } = [];

    public EditModel(AppDbContext context, AuditTrailWriter audit, ThreeWayMatchService matcher)
    {
        _context = context;
        _audit = audit;
        _matcher = matcher;
    }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id == null)
            return NotFound();

        var invoice = await _context.Invoices
            .Include(item => item.Lines)
            .Include(item => item.PurchaseOrder)
                .ThenInclude(order => order!.Lines)
            .SingleOrDefaultAsync(item => item.Id == id.Value);

        if (invoice == null || invoice.Status == "Annulée")
            return NotFound();

        AvailablePurchaseOrders = await _context.PurchaseOrders
            .Include(order => order.Lines)
            .OrderByDescending(order => order.OrderDate)
            .ThenBy(order => order.OrderNumber)
            .ToListAsync();
        var suggestedOrder = invoice.PurchaseOrder ?? InvoicePurchaseOrderLinker.FindOrder(
            AvailablePurchaseOrders,
            invoice.Number,
            invoice.Supplier,
            null,
            invoice.Lines.Select(line => ((string?)line.ItemReference, (string?)line.Description)));
        Invoice = invoice;
        Invoice.PurchaseOrderId = suggestedOrder?.Id;
        InvoiceLines = invoice.Lines.OrderBy(line => line.Id).Select(line => new InvoiceLineInput
        {
            PurchaseOrderLineId = line.PurchaseOrderLineId ??
                (suggestedOrder is null
                    ? null
                    : InvoicePurchaseOrderLinker.FindLine(suggestedOrder.Lines, line.ItemReference, line.Description)?.Id),
            ItemReference = line.ItemReference ?? "",
            Description = line.Description,
            Quantity = line.Quantity,
            UnitPrice = line.UnitPrice,
            TaxRate = line.TaxRate
        }).ToList();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        InvoiceLines ??= [];

        var invoiceToUpdate = await _context.Invoices
            .Include(item => item.PurchaseOrder)
                .ThenInclude(order => order!.Invoices)
            .Include(item => item.PurchaseOrder)
                .ThenInclude(order => order!.Lines)
            .Include(item => item.Lines)
            .SingleOrDefaultAsync(item => item.Id == Invoice.Id, cancellationToken);

        if (invoiceToUpdate == null || invoiceToUpdate.Status == "Annulée")
            return NotFound();
        AvailablePurchaseOrders = await _context.PurchaseOrders
            .Include(order => order.Invoices)
            .Include(order => order.Lines)
            .OrderByDescending(order => order.OrderDate)
            .ThenBy(order => order.OrderNumber)
            .ToListAsync(cancellationToken);
        var selectedOrder = Invoice.PurchaseOrderId.HasValue
            ? AvailablePurchaseOrders.SingleOrDefault(order => order.Id == Invoice.PurchaseOrderId.Value)
            : null;
        if (Invoice.PurchaseOrderId.HasValue && selectedOrder is null)
            ModelState.AddModelError("Invoice.PurchaseOrderId", "Le bon sélectionné n’existe plus. Choisis un autre bon.");

        var submittedLines = new List<InvoiceLineInput>();
        for (var index = 0; index < InvoiceLines.Count; index++)
        {
            var line = InvoiceLines[index];
            var blank = string.IsNullOrWhiteSpace(line.Description) &&
                string.IsNullOrWhiteSpace(line.ItemReference) &&
                !line.Quantity.HasValue &&
                !line.UnitPrice.HasValue &&
                !line.TaxRate.HasValue &&
                !line.PurchaseOrderLineId.HasValue;
            if (blank) continue;

            if (string.IsNullOrWhiteSpace(line.Description))
                ModelState.AddModelError($"InvoiceLines[{index}].Description", "La désignation de l’article est obligatoire.");
            if (!line.Quantity.HasValue || line.Quantity.Value <= 0m)
                ModelState.AddModelError($"InvoiceLines[{index}].Quantity", "La quantité doit être supérieure à zéro.");
            if (!line.UnitPrice.HasValue || line.UnitPrice.Value < 0m)
                ModelState.AddModelError($"InvoiceLines[{index}].UnitPrice", "Le prix unitaire doit être positif ou nul.");
            if (line.TaxRate.HasValue && (line.TaxRate.Value < 0m || line.TaxRate.Value > 100m))
                ModelState.AddModelError($"InvoiceLines[{index}].TaxRate", "La TVA doit être comprise entre 0 et 100 %.");
            if (line.PurchaseOrderLineId.HasValue &&
                (selectedOrder is null || !selectedOrder.Lines.Any(item => item.Id == line.PurchaseOrderLineId.Value)))
                ModelState.AddModelError($"InvoiceLines[{index}].PurchaseOrderLineId", "Choisis une ligne du bon associé à cette facture.");
            submittedLines.Add(line);
        }

        if (!ModelState.IsValid)
        {
            Invoice.Lines = invoiceToUpdate.Lines;
            return Page();
        }

        if (Invoice.Status is not ("À payer" or "Payée"))
            ModelState.AddModelError("Invoice.Status", "Choisis un statut de paiement valide.");
        if (Invoice.Status != invoiceToUpdate.Status && !User.IsInRole("Admin"))
            ModelState.AddModelError("Invoice.Status", "Seul un compte Admin peut modifier le statut de paiement.");
        if (!ModelState.IsValid) return Page();

        var normalizedNumber = Invoice.Number.Trim();
        var normalizedSupplier = Invoice.Supplier.Trim();
        var duplicate = await _context.Invoices.AnyAsync(item => item.Id != Invoice.Id &&
            item.Number.Trim().ToUpper() == normalizedNumber.ToUpper() &&
            item.Supplier.Trim().ToUpper() == normalizedSupplier.ToUpper());
        if (duplicate)
        {
            ModelState.AddModelError("Invoice.Number", "Une facture avec ce numéro existe déjà pour ce fournisseur.");
            return Page();
        }

        var normalizedCurrency = (Invoice.CurrencyCode ?? "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(normalizedCurrency, "^[A-Z]{3}$"))
        {
            ModelState.AddModelError("Invoice.CurrencyCode", "Utilise un code devise à 3 lettres, par exemple EUR ou MAD.");
            return Page();
        }
        if (Invoice.DueDate.HasValue && Invoice.DueDate.Value.Date < Invoice.Date.Date)
        {
            ModelState.AddModelError("Invoice.DueDate", "L’échéance ne peut pas précéder la date de facture.");
            return Page();
        }

        var oldNumber = invoiceToUpdate.Number;
        var oldStatus = invoiceToUpdate.Status;
        var previousOrderId = invoiceToUpdate.PurchaseOrderId;
        invoiceToUpdate.Number = normalizedNumber;
        invoiceToUpdate.Supplier = normalizedSupplier;
        invoiceToUpdate.Total = Invoice.Total;
        invoiceToUpdate.Date = Invoice.Date.Date;
        invoiceToUpdate.DueDate = Invoice.DueDate?.Date;
        invoiceToUpdate.CurrencyCode = normalizedCurrency;
        invoiceToUpdate.Status = Invoice.Status;
        invoiceToUpdate.PurchaseOrder = selectedOrder;
        invoiceToUpdate.PurchaseOrderId = selectedOrder?.Id;

        var updatedLines = submittedLines.Select(line =>
        {
            var quantity = line.Quantity!.Value;
            var unitPrice = line.UnitPrice!.Value;
            var taxRate = line.TaxRate.GetValueOrDefault();
            var netAmount = Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);
            var taxAmount = Math.Round(netAmount * taxRate / 100m, 2, MidpointRounding.AwayFromZero);
            return new InvoiceLine
            {
                ItemReference = string.IsNullOrWhiteSpace(line.ItemReference) ? null : line.ItemReference.Trim(),
                Description = line.Description.Trim(),
                Quantity = quantity,
                UnitPrice = unitPrice,
                TaxRate = taxRate,
                NetAmount = netAmount,
                TaxAmount = taxAmount,
                TotalAmount = netAmount + taxAmount,
                PurchaseOrderLineId = line.PurchaseOrderLineId ??
                    (selectedOrder is null
                        ? null
                        : InvoicePurchaseOrderLinker.FindLine(selectedOrder.Lines, line.ItemReference, line.Description)?.Id)
            };
        }).ToList();
        _context.InvoiceLines.RemoveRange(invoiceToUpdate.Lines);
        invoiceToUpdate.Lines = updatedLines;

        var match = await _matcher.EvaluateAsync(invoiceToUpdate, cancellationToken);
        invoiceToUpdate.MatchStatus = match.Status;
        invoiceToUpdate.MatchFindingsJson = match.FindingsJson;
        invoiceToUpdate.MatchEvaluatedAtUtc = DateTime.UtcNow;
        if (match.Status == "Non conforme")
        {
            invoiceToUpdate.DiscrepancyDecisionStatus = "En attente";
            invoiceToUpdate.DiscrepancyDecisionBy = null;
            invoiceToUpdate.DiscrepancyDecisionReason = null;
            invoiceToUpdate.DiscrepancyDecisionAtUtc = null;
            invoiceToUpdate.DiscrepancyApprovedBy = null;
            invoiceToUpdate.DiscrepancyApprovedAtUtc = null;
            invoiceToUpdate.DiscrepancyReason = null;
        }
        else
        {
            invoiceToUpdate.DiscrepancyDecisionStatus = "Sans objet";
            invoiceToUpdate.DiscrepancyDecisionBy = null;
            invoiceToUpdate.DiscrepancyDecisionReason = null;
            invoiceToUpdate.DiscrepancyDecisionAtUtc = null;
        }

        var affectedOrderIds = new[] { previousOrderId, selectedOrder?.Id }
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        foreach (var affectedOrderId in affectedOrderIds)
        {
            var order = AvailablePurchaseOrders.Single(item => item.Id == affectedOrderId);
            var otherInvoices = await _context.Invoices.AsNoTracking()
                .Where(item => item.PurchaseOrderId == order.Id && item.Id != invoiceToUpdate.Id)
                .ToListAsync(cancellationToken);
            var relatedInvoices = otherInvoices.ToList();
            if (selectedOrder?.Id == order.Id)
                relatedInvoices.Add(invoiceToUpdate);
            var supplierMatches = relatedInvoices.All(item =>
                string.Equals(order.Supplier.Trim(), item.Supplier.Trim(), StringComparison.OrdinalIgnoreCase));
            var currencyMatches = relatedInvoices.All(item =>
                string.Equals(order.CurrencyCode, item.CurrencyCode, StringComparison.OrdinalIgnoreCase));
            var billed = relatedInvoices
                .Where(item => string.Equals(item.CurrencyCode, order.CurrencyCode, StringComparison.OrdinalIgnoreCase))
                .Sum(item => item.Total);
            order.Status = !supplierMatches || !currencyMatches || billed > order.ExpectedTotal
                ? "Écart à vérifier"
                : billed >= order.ExpectedTotal
                    ? "Facturé"
                    : billed > 0m ? "Partiellement facturé" : "Ouvert";
        }

        _audit.Add("Modification", "Facture", invoiceToUpdate.Id, $"Facture {oldNumber} modifiée.");
        if (oldStatus != invoiceToUpdate.Status)
            _audit.Add(invoiceToUpdate.Status == "Payée" ? "Marquage payée" : "Changement de statut", "Facture", invoiceToUpdate.Id,
                $"Statut de la facture {invoiceToUpdate.Number} changé de {oldStatus} à {invoiceToUpdate.Status}.");
        if (match.Status == "Non conforme")
            _audit.Add("Rapprochement", "Facture", invoiceToUpdate.Id, "La modification a généré un écart à valider par un Admin.");
        await _context.SaveChangesAsync(cancellationToken);

        return RedirectToPage("./Details", new { id = Invoice.Id });
    }

    public sealed class InvoiceLineInput
    {
        public int? PurchaseOrderLineId { get; set; }
        public string ItemReference { get; set; } = "";
        public string Description { get; set; } = "";
        public decimal? Quantity { get; set; }
        public decimal? UnitPrice { get; set; }
        public decimal? TaxRate { get; set; }
    }
}
