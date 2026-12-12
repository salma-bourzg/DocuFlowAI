using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Invoices;

public class ReviewModel : PageModel
{
    private static readonly string[] AllowedExtensions = [".pdf", ".jpg", ".jpeg", ".png"];
    private readonly AppDbContext _context;
    private readonly ThreeWayMatchService _matcher;
    private readonly AuditTrailWriter _audit;

    [BindProperty]
    public ReviewInput Input { get; set; } = new();

    [BindProperty]
    public int? PurchaseOrderId { get; set; }

    [BindProperty]
    public bool ConfirmAccuracy { get; set; }

    [BindProperty]
    public bool ConfirmPossibleDuplicate { get; set; }

    public string DisplayFileName { get; private set; } = "";
    public bool IsPdf { get; private set; }
    public float? NumberConfidence { get; private set; }
    public float? SupplierConfidence { get; private set; }
    public float? DateConfidence { get; private set; }
    public float? TotalConfidence { get; private set; }
    public float? DueDateConfidence { get; private set; }
    public List<PurchaseOrder> AvailablePurchaseOrders { get; private set; } = [];
    public string PurchaseOrderFeedback { get; private set; } = "Vous pouvez associer un bon pour comparer la commande à la facture.";
    public string PurchaseOrderComparisonKind { get; private set; } = "info";
    public bool NeedsDiscrepancyConfirmation { get; private set; }
    public Invoice? PossibleDuplicateInvoice { get; private set; }
    public string? DuplicateFeedback { get; private set; }
    public bool UserIsAdmin => User.IsInRole("Admin");
    public string MatchStatus { get; private set; } = "Incomplet";
    public List<MatchFinding> MatchFindings { get; private set; } = [];

    public ReviewModel(AppDbContext context, ThreeWayMatchService matcher, AuditTrailWriter audit)
    {
        _context = context;
        _matcher = matcher;
        _audit = audit;
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        var draft = ReadDraft();
        if (draft is null || !PendingFileExists(draft))
        {
            TempData["OcrReviewMessage"] = "La session de vérification a expiré. Analyse à nouveau la facture pour continuer.";
            return RedirectToPage("./Create");
        }

        await LoadPurchaseOrdersAsync(cancellationToken);
        Input = new ReviewInput
        {
            Number = draft.Number ?? "",
            Supplier = draft.Supplier ?? "",
            Date = draft.Date,
            DueDate = draft.DueDate,
            Total = draft.Total,
            CurrencyCode = draft.CurrencyCode?.Trim().ToUpperInvariant() ?? "",
            Status = "À payer",
            Lines = draft.Lines.Select(line =>
            {
                var quantity = line.Quantity.GetValueOrDefault(1m);
                var unitPrice = line.UnitPrice ?? (quantity > 0m && line.NetAmount.HasValue ? line.NetAmount.Value / quantity : 0m);
                var netAmount = line.NetAmount.GetValueOrDefault();
                var taxRate = line.TaxAmount.HasValue && netAmount > 0m
                    ? Math.Round(line.TaxAmount.Value / netAmount * 100m, 3)
                    : 0m;
                return new InvoiceLineInput
                {
                    ItemReference = line.ItemReference ?? "",
                    Description = line.Description,
                    Quantity = quantity,
                    UnitPrice = unitPrice,
                    TaxRate = taxRate
                };
            }).ToList()
        };
        LoadDocumentInfo(draft);
        await UpdateDuplicateDetectionAsync(cancellationToken);
        return Page();
    }

    public IActionResult OnGetPreview()
    {
        var draft = ReadDraft();
        if (draft is null || !PendingFileExists(draft)) return NotFound();

        var path = Path.Combine(GetPendingDirectory(), draft.StoredFileName);
        return new PhysicalFileResult(path, GetContentType(draft.StoredFileName)) { EnableRangeProcessing = true };
    }

    public async Task<IActionResult> OnPostConfirmAsync(CancellationToken cancellationToken)
    {
        var draft = ReadDraft();
        if (draft is null || !PendingFileExists(draft))
        {
            TempData["OcrReviewMessage"] = "Le fichier à vérifier n’est plus disponible. Choisis à nouveau la facture pour relancer l’analyse.";
            return RedirectToPage("./Create");
        }

        LoadDocumentInfo(draft);
        await LoadPurchaseOrdersAsync(cancellationToken);

        if (!ConfirmAccuracy)
            ModelState.AddModelError(nameof(ConfirmAccuracy), "Confirme que les données ont été vérifiées avant l’enregistrement.");
        if (!Input.Date.HasValue)
            ModelState.AddModelError("Input.Date", "La date de la facture est obligatoire.");
        if (!Input.Total.HasValue)
            ModelState.AddModelError("Input.Total", "Le montant de la facture est obligatoire.");
        Input.CurrencyCode = (Input.CurrencyCode ?? "").Trim().ToUpperInvariant();
        Input.Lines ??= [];
        if (!System.Text.RegularExpressions.Regex.IsMatch(Input.CurrencyCode, "^[A-Z]{3}$"))
            ModelState.AddModelError("Input.CurrencyCode", "Saisis un code devise ISO à 3 lettres, par exemple EUR ou MAD.");
        if (Input.DueDate.HasValue && Input.Date.HasValue && Input.DueDate.Value.Date < Input.Date.Value.Date)
            ModelState.AddModelError("Input.DueDate", "L’échéance ne peut pas précéder la date de facture.");
        if (Input.Status is not ("À payer" or "Payée"))
            ModelState.AddModelError("Input.Status", "Choisis un statut valide pour la facture.");
        if (Input.Status == "Payée" && !UserIsAdmin)
            ModelState.AddModelError("Input.Status", "Seul un compte Admin peut marquer une facture comme payée.");

        await UpdateDuplicateDetectionAsync(cancellationToken);
        if (PossibleDuplicateInvoice is not null && !ConfirmPossibleDuplicate)
            ModelState.AddModelError(nameof(ConfirmPossibleDuplicate), "Vérifie la facture ressemblante et confirme qu’il ne s’agit pas d’un doublon.");

        PurchaseOrder? selectedOrder = null;
        if (PurchaseOrderId.HasValue)
        {
            selectedOrder = AvailablePurchaseOrders.SingleOrDefault(order => order.Id == PurchaseOrderId.Value);
            if (selectedOrder is null)
            {
                ModelState.AddModelError(nameof(PurchaseOrderId), "Le bon sélectionné n’est plus disponible. Choisis-en un autre.");
            }
            else if (Input.Total.HasValue && !string.IsNullOrWhiteSpace(Input.Supplier))
            {
                UpdatePurchaseOrderComparison(selectedOrder);
            }
        }
        else
        {
            PurchaseOrderFeedback = "Aucun bon associé : la facture sera enregistrée sans rapprochement.";
            PurchaseOrderComparisonKind = "info";
        }

        if (!ModelState.IsValid) return Page();

        var invoiceDirectory = GetInvoiceDirectory();
        Directory.CreateDirectory(invoiceDirectory);
        var finalPath = Path.Combine(invoiceDirectory, draft.StoredFileName);
        var pendingPath = Path.Combine(GetPendingDirectory(), draft.StoredFileName);

        if (System.IO.File.Exists(finalPath))
        {
            ModelState.AddModelError(string.Empty, "Un fichier portant ce nom existe déjà. Relance l’analyse de la facture.");
            return Page();
        }

        var invoice = new Invoice
        {
            Number = Input.Number.Trim(),
            Supplier = Input.Supplier.Trim(),
            Date = Input.Date!.Value.Date,
            DueDate = Input.DueDate?.Date,
            Total = Input.Total!.Value,
            CurrencyCode = Input.CurrencyCode,
            Status = Input.Status,
            StoredFileName = draft.StoredFileName,
            PurchaseOrderId = selectedOrder?.Id,
            Lines = CreateInvoiceLines(Input.Lines, selectedOrder),
            DuplicateReviewConfirmed = PossibleDuplicateInvoice is not null && ConfirmPossibleDuplicate,
            PossibleDuplicateInvoiceId = PossibleDuplicateInvoice?.Id,
            DuplicateReviewedAtUtc = PossibleDuplicateInvoice is not null && ConfirmPossibleDuplicate ? DateTime.UtcNow : null
        };

        var matchResult = await _matcher.EvaluateAsync(invoice, cancellationToken);
        MatchStatus = matchResult.Status;
        MatchFindings = matchResult.Findings.ToList();
        invoice.MatchStatus = matchResult.Status;
        invoice.MatchFindingsJson = matchResult.FindingsJson;
        invoice.MatchEvaluatedAtUtc = DateTime.UtcNow;

        if (matchResult.Status == "Non conforme")
        {
            NeedsDiscrepancyConfirmation = true;
            PurchaseOrderComparisonKind = "warning";
            var details = string.Join(" ", matchResult.Findings.Where(item => item.Category == "Non conforme").Select(item => item.Message));
            PurchaseOrderFeedback = "Rapprochement non conforme : " + details;
        }
        else if (matchResult.Status == "Incomplet" && selectedOrder is not null)
        {
            PurchaseOrderComparisonKind = "info";
            PurchaseOrderFeedback = "Rapprochement incomplet : " + string.Join(" ", matchResult.Findings.Select(item => item.Message));
        }

        if (NeedsDiscrepancyConfirmation)
        {
            invoice.DiscrepancyDecisionStatus = "En attente";
            _audit.Add("Rapprochement", "Facture", invoice.Number,
                "La facture a été enregistrée avec un écart en attente de décision Admin.");
        }

        if (selectedOrder is not null)
        {
            var supplierMatches = string.Equals(selectedOrder.Supplier.Trim(), invoice.Supplier.Trim(), StringComparison.OrdinalIgnoreCase);
            var currencyMatches = string.Equals(selectedOrder.CurrencyCode, invoice.CurrencyCode, StringComparison.OrdinalIgnoreCase);
            var billedTotal = currencyMatches
                ? selectedOrder.Invoices
                    .Where(existing => existing.Status != "Annulée")
                    .Where(existing => string.Equals(existing.CurrencyCode, invoice.CurrencyCode, StringComparison.OrdinalIgnoreCase))
                    .Sum(existing => existing.Total)
                : 0m;
            var projectedTotal = billedTotal + invoice.Total;
            selectedOrder.Status = !supplierMatches || !currencyMatches || projectedTotal > selectedOrder.ExpectedTotal
                ? "Écart à vérifier"
                : projectedTotal >= selectedOrder.ExpectedTotal
                    ? "Facturé"
                    : "Partiellement facturé";
        }

        System.IO.File.Move(pendingPath, finalPath);
        try
        {
            _context.Invoices.Add(invoice);
            _audit.Add("Création", "Facture", invoice.Number, $"Facture {invoice.Number} importée pour {invoice.Supplier}.");
            if (invoice.DiscrepancyApprovedAtUtc.HasValue)
                _audit.Add("Validation d’écart", "Facture", invoice.Number, "Anomalie de rapprochement acceptée par un administrateur.", invoice.DiscrepancyReason);
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            if (System.IO.File.Exists(finalPath) && !System.IO.File.Exists(pendingPath))
                System.IO.File.Move(finalPath, pendingPath);
            throw;
        }

        if (invoice.PurchaseOrderId.HasValue)
        {
            await _matcher.ReevaluatePurchaseOrderAsync(invoice.PurchaseOrderId.Value, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        HttpContext.Session.Remove(InvoiceOcrReviewDraft.SessionKey);
        TempData["InvoiceMessage"] = $"La facture {invoice.Number} a été enregistrée et apparaît dans la liste ci-dessous.";
        return RedirectToPage("./Index");
    }

    public IActionResult OnPostCancel()
    {
        var draft = ReadDraft();
        if (draft is not null && IsSafeStoredFileName(draft.StoredFileName))
        {
            var path = Path.Combine(GetPendingDirectory(), draft.StoredFileName);
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }

        HttpContext.Session.Remove(InvoiceOcrReviewDraft.SessionKey);
        return RedirectToPage("./Create");
    }

    private async Task LoadPurchaseOrdersAsync(CancellationToken cancellationToken)
    {
        AvailablePurchaseOrders = await _context.PurchaseOrders
            .Where(order => order.Status != "Annulé")
            .Include(order => order.Invoices)
            .Include(order => order.Lines)
            .Include(order => order.Receipts).ThenInclude(receipt => receipt.Lines)
            .OrderByDescending(order => order.OrderDate)
            .ThenBy(order => order.OrderNumber)
            .ToListAsync(cancellationToken);
    }

    private static List<InvoiceLine> CreateInvoiceLines(IEnumerable<InvoiceLineInput>? inputs, PurchaseOrder? selectedOrder)
    {
        var validOrderLineIds = selectedOrder?.Lines.Select(line => line.Id).ToHashSet() ?? [];
        return (inputs ?? []).Where(line => !string.IsNullOrWhiteSpace(line.Description))
            .Select(line =>
            {
                var net = Math.Round(line.Quantity * line.UnitPrice, 2, MidpointRounding.AwayFromZero);
                var tax = Math.Round(net * line.TaxRate.GetValueOrDefault() / 100m, 2, MidpointRounding.AwayFromZero);
                return new InvoiceLine
                {
                    ItemReference = string.IsNullOrWhiteSpace(line.ItemReference) ? null : line.ItemReference.Trim(),
                    Description = line.Description.Trim(),
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    TaxRate = line.TaxRate,
                    NetAmount = net,
                    TaxAmount = tax,
                    TotalAmount = net + tax,
                    PurchaseOrderLineId = line.PurchaseOrderLineId.HasValue && validOrderLineIds.Contains(line.PurchaseOrderLineId.Value)
                        ? line.PurchaseOrderLineId
                        : null
                };
            }).ToList();
    }

    private void UpdatePurchaseOrderComparison(PurchaseOrder order)
    {
        var supplierMatches = string.Equals(order.Supplier.Trim(), Input.Supplier.Trim(), StringComparison.OrdinalIgnoreCase);
        var currencyMatches = string.Equals(order.CurrencyCode, Input.CurrencyCode, StringComparison.OrdinalIgnoreCase);
        var issues = new List<string>();

        if (!supplierMatches) issues.Add("le fournisseur de la facture diffère de celui du bon");
        if (!currencyMatches)
        {
            issues.Add($"la devise de la facture ({Input.CurrencyCode}) diffère de celle du bon ({order.CurrencyCode}); les montants ne sont pas comparés");
        }
        else
        {
            var alreadyBilled = order.Invoices
                .Where(invoice => invoice.Status != "Annulée")
                .Where(invoice => string.Equals(invoice.CurrencyCode, order.CurrencyCode, StringComparison.OrdinalIgnoreCase))
                .Sum(invoice => invoice.Total);
            var projectedTotal = alreadyBilled + Input.Total!.Value;
            var remaining = order.ExpectedTotal - projectedTotal;
            if (projectedTotal > order.ExpectedTotal)
            {
                var overage = projectedTotal - order.ExpectedTotal;
                issues.Add($"le dépassement cumulé est de {overage.ToString("N2", CultureInfo.GetCultureInfo("fr-FR"))} {order.CurrencyCode}");
            }
            else
            {
                PurchaseOrderFeedback = $"Rapprochement conforme. Reste prévu après cette facture : {Math.Max(0, remaining).ToString("N2", CultureInfo.GetCultureInfo("fr-FR"))} {order.CurrencyCode}.";
            }
        }

        NeedsDiscrepancyConfirmation = issues.Count > 0;
        PurchaseOrderComparisonKind = NeedsDiscrepancyConfirmation ? "warning" : "success";
        if (NeedsDiscrepancyConfirmation)
            PurchaseOrderFeedback = "Écart à vérifier : " + string.Join("; ", issues) + ". La facture sera enregistrée et l’écart apparaîtra dans « Écarts à valider ».";
    }

    private async Task UpdateDuplicateDetectionAsync(CancellationToken cancellationToken)
    {
        PossibleDuplicateInvoice = null;
        DuplicateFeedback = null;

        if (string.IsNullOrWhiteSpace(Input.Supplier) || !Input.Date.HasValue || !Input.Total.HasValue)
            return;

        var supplier = Input.Supplier.Trim().ToUpper();
        var number = Input.Number?.Trim().ToUpper();
        if (!string.IsNullOrWhiteSpace(number))
        {
            var exactMatch = await _context.Invoices
                .AsNoTracking()
                .FirstOrDefaultAsync(invoice =>
                    invoice.Supplier.Trim().ToUpper() == supplier &&
                    invoice.Number.Trim().ToUpper() == number,
                    cancellationToken);
            if (exactMatch is not null)
            {
                ModelState.AddModelError("Input.Number", $"Cette facture semble déjà enregistrée (facture {exactMatch.Number}, #{exactMatch.Id}). Elle ne peut pas être enregistrée une seconde fois.");
                DuplicateFeedback = $"Doublon certain : la facture {exactMatch.Number} du même fournisseur existe déjà.";
                return;
            }
        }

        PossibleDuplicateInvoice = await _context.Invoices
            .AsNoTracking()
            .Where(invoice =>
                invoice.Supplier.Trim().ToUpper() == supplier &&
                invoice.Date == Input.Date.Value.Date &&
                invoice.Total == Input.Total.Value &&
                invoice.CurrencyCode == Input.CurrencyCode)
            .OrderByDescending(invoice => invoice.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (PossibleDuplicateInvoice is not null)
        {
            DuplicateFeedback = $"Facture ressemblante : {PossibleDuplicateInvoice.Number}, datée du {PossibleDuplicateInvoice.Date:dd/MM/yyyy}, avec le même montant et la même devise. Compare les deux documents avant de continuer.";
        }
    }

    private InvoiceOcrReviewDraft? ReadDraft()
    {
        var json = HttpContext.Session.GetString(InvoiceOcrReviewDraft.SessionKey);
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<InvoiceOcrReviewDraft>(json); }
        catch (JsonException)
        {
            HttpContext.Session.Remove(InvoiceOcrReviewDraft.SessionKey);
            return null;
        }
    }

    private bool PendingFileExists(InvoiceOcrReviewDraft draft) =>
        IsSafeStoredFileName(draft.StoredFileName) &&
        System.IO.File.Exists(Path.Combine(GetPendingDirectory(), draft.StoredFileName));

    private void LoadDocumentInfo(InvoiceOcrReviewDraft draft)
    {
        DisplayFileName = Path.GetFileName(draft.DisplayFileName);
        IsPdf = Path.GetExtension(draft.StoredFileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
        NumberConfidence = draft.NumberConfidence;
        SupplierConfidence = draft.SupplierConfidence;
        DateConfidence = draft.DateConfidence;
        TotalConfidence = draft.TotalConfidence;
        DueDateConfidence = draft.DueDateConfidence;
    }

    private static bool IsSafeStoredFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || Path.GetFileName(fileName) != fileName) return false;
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var identifier = Path.GetFileNameWithoutExtension(fileName);
        return AllowedExtensions.Contains(extension) && Guid.TryParseExact(identifier, "N", out _);
    }

    private static string GetContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        _ => "application/octet-stream"
    };

    private static string GetInvoiceDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DocuFlowAI", "InvoiceFiles");

    private static string GetPendingDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DocuFlowAI", "PendingInvoiceFiles");

    public sealed class ReviewInput
    {
        [Required(ErrorMessage = "Le numéro est obligatoire.")]
        [StringLength(100)]
        public string Number { get; set; } = "";

        [Required(ErrorMessage = "Le fournisseur est obligatoire.")]
        [StringLength(200)]
        public string Supplier { get; set; } = "";

        [Required(ErrorMessage = "La date est obligatoire.")]
        [DataType(DataType.Date)]
        public DateTime? Date { get; set; }

        [DataType(DataType.Date)]
        public DateTime? DueDate { get; set; }

        [Required(ErrorMessage = "Le montant de la facture est obligatoire.")]
        [Range(0.01, 100000000, ErrorMessage = "Le montant doit être supérieur à zéro.")]
        public decimal? Total { get; set; }

        [Required(ErrorMessage = "La devise est obligatoire.")]
        [StringLength(3, MinimumLength = 3)]
        [System.ComponentModel.DataAnnotations.RegularExpression("^[A-Za-z]{3}$", ErrorMessage = "Utilise un code devise à 3 lettres, par exemple EUR ou MAD.")]
        public string CurrencyCode { get; set; } = "";

        [StringLength(1000, ErrorMessage = "Le motif ne peut pas dépasser 1000 caractères.")]
        [Required]
        public string Status { get; set; } = "À payer";

        public List<InvoiceLineInput> Lines { get; set; } = [];
    }

    public sealed class InvoiceLineInput
    {
        [StringLength(80)] public string ItemReference { get; set; } = "";
        [Required(ErrorMessage = "La désignation de l’article est obligatoire."), StringLength(250)] public string Description { get; set; } = "";
        [Range(typeof(decimal), "0.001", "1000000000", ErrorMessage = "La quantité doit être supérieure à zéro.")] public decimal Quantity { get; set; } = 1m;
        [Range(typeof(decimal), "0", "1000000000")] public decimal UnitPrice { get; set; }
        [Range(typeof(decimal), "0", "100")] public decimal? TaxRate { get; set; }
        public int? PurchaseOrderLineId { get; set; }
    }
}
