using Azure;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Text.Json;

namespace DocuFlowAI.Pages.Invoices;

public class CreateModel : PageModel
{
    private const long MaximumFileSize = 10 * 1024 * 1024;
    private static readonly string[] AllowedExtensions = [".pdf", ".jpg", ".jpeg", ".png"];

    private readonly IInvoiceOcrService _ocrService;
    private readonly ILogger<CreateModel> _logger;

    public CreateModel(IInvoiceOcrService ocrService, ILogger<CreateModel> logger)
    {
        _ocrService = ocrService;
        _logger = logger;
    }

    [BindProperty]
    public IFormFile? UploadedFile { get; set; }

    [BindProperty]
    public string? PendingStoredFileName { get; set; }

    [BindProperty]
    public string? PendingFileDisplayName { get; set; }

    public string? OcrMessage { get; private set; }
    public bool OcrSucceeded { get; private set; }

    public void OnGet()
    {
        if (TempData["OcrReviewMessage"] is string message)
        {
            OcrMessage = message;
        }
    }

    public async Task<IActionResult> OnPostAnalyzeAsync(CancellationToken cancellationToken)
    {
        ModelState.Clear();

        if (!ValidateUploadedFile(UploadedFile))
        {
            return Page();
        }

        if (UploadedFile!.Length > 4 * 1024 * 1024)
        {
            ModelState.AddModelError(string.Empty, "Le quota Azure gratuit F0 accepte des fichiers jusqu'à 4 Mo pour l'analyse. Tu peux réduire le fichier ou saisir les champs manuellement.");
            return Page();
        }

        DeletePendingFile(PendingStoredFileName);

        var extension = Path.GetExtension(UploadedFile!.FileName).ToLowerInvariant();
        PendingStoredFileName = $"{Guid.NewGuid():N}{extension}";
        PendingFileDisplayName = Path.GetFileName(UploadedFile.FileName);

        try
        {
            var pendingPath = Path.Combine(GetPendingDirectory(), PendingStoredFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(pendingPath)!);
            await using (var fileStream = System.IO.File.Create(pendingPath))
            {
                await UploadedFile.CopyToAsync(fileStream, cancellationToken);
            }
        }
        catch (IOException)
        {
            ModelState.AddModelError(string.Empty, "Impossible de conserver le fichier. Réessaie avec un autre fichier.");
            return Page();
        }

        if (!_ocrService.IsConfigured)
        {
            OcrMessage = "Le fichier est conservé. Azure OCR n’est pas encore configuré : ajoute l’endpoint et la clé Azure dans les secrets utilisateur, puis sélectionne à nouveau le fichier.";
            return Page();
        }

        try
        {
            await using var stream = System.IO.File.OpenRead(
                Path.Combine(GetPendingDirectory(), PendingStoredFileName));
            var extracted = await _ocrService.AnalyzeInvoiceAsync(stream, cancellationToken);

            if (!extracted.HasExtractedFields)
            {
                OcrMessage = "Azure n’a reconnu aucun champ exploitable. Le fichier est conservé ; vérifie sa lisibilité et sélectionne-le à nouveau pour relancer l’analyse.";
                return Page();
            }

            var draft = new InvoiceOcrReviewDraft
            {
                StoredFileName = PendingStoredFileName,
                DisplayFileName = PendingFileDisplayName,
                Number = extracted.Number,
                Supplier = extracted.Supplier,
                Date = extracted.Date,
                DueDate = extracted.DueDate,
                Total = extracted.Total,
                CurrencyCode = extracted.CurrencyCode,
                NumberConfidence = extracted.NumberConfidence,
                SupplierConfidence = extracted.SupplierConfidence,
                DateConfidence = extracted.DateConfidence,
                TotalConfidence = extracted.TotalConfidence,
                DueDateConfidence = extracted.DueDateConfidence
                ,Lines = extracted.Lines?.ToList() ?? []
            };

            HttpContext.Session.SetString(InvoiceOcrReviewDraft.SessionKey, JsonSerializer.Serialize(draft));
            return RedirectToPage("./Review");
        }
        catch (RequestFailedException exception)
        {
            _logger.LogWarning(exception, "Azure invoice OCR failed with status {Status}.", exception.Status);
            OcrMessage = exception.Status switch
            {
                401 or 403 => "Azure a refusé l'accès. Vérifie la clé et l'endpoint du service Document Intelligence.",
                429 => "Le quota OCR est atteint ou Azure limite temporairement les requêtes. Le fichier est conservé ; réessaie plus tard.",
                _ => $"Azure OCR n’a pas pu analyser le document (code {exception.Status}). Le fichier est conservé ; vérifie la configuration et réessaie."
            };
        }
        catch (OperationCanceledException exception)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation(exception, "Invoice OCR request was cancelled by the client.");
                return Page();
            }

            _logger.LogWarning(exception, "Azure invoice OCR timed out or was cancelled by the SDK.");
            OcrMessage = "Azure OCR a dépassé le délai d’attente ou a interrompu l’analyse. Le fichier est conservé. Vérifie ta connexion Internet et réessaie dans quelques instants.";
        }
        catch (HttpRequestException)
        {
            OcrMessage = "Azure OCR est momentanément inaccessible. Le fichier est conservé ; réessaie plus tard.";
        }

        return Page();
    }

    private bool ValidateUploadedFile(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            ModelState.AddModelError(string.Empty, "Choisis un fichier de facture.");
            return false;
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension))
        {
            ModelState.AddModelError(string.Empty, "Choisis un PDF ou une image JPG/PNG.");
            return false;
        }

        if (file.Length > MaximumFileSize)
        {
            ModelState.AddModelError(string.Empty, "Le fichier ne doit pas dépasser 10 Mo.");
            return false;
        }

        return true;
    }

    private static bool IsSafeStoredFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || Path.GetFileName(fileName) != fileName)
        {
            return false;
        }

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var identifier = Path.GetFileNameWithoutExtension(fileName);
        return AllowedExtensions.Contains(extension) && Guid.TryParseExact(identifier, "N", out _);
    }

    private void DeletePendingFile(string? fileName)
    {
        if (!IsSafeStoredFileName(fileName))
        {
            return;
        }

        var pendingPath = Path.Combine(GetPendingDirectory(), fileName!);
        if (System.IO.File.Exists(pendingPath))
        {
            System.IO.File.Delete(pendingPath);
        }
    }

    private static string GetPendingDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DocuFlowAI",
        "PendingInvoiceFiles");
}
