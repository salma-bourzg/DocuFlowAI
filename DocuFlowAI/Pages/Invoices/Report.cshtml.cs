using DocuFlowAI.Data;
using DocuFlowAI.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace DocuFlowAI.Pages.Invoices;

public class ReportModel : PageModel
{
    private static readonly string[] AllowedExtensions = [".pdf", ".jpg", ".jpeg", ".png"];
    private readonly AppDbContext _context;

    public Invoice Invoice { get; private set; } = null!;
    public string SourceFileName { get; private set; } = "";
    public bool HasSourceFile { get; private set; }
    public bool IsImage { get; private set; }

    public ReportModel(AppDbContext context)
    {
        _context = context;
    }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null)
        {
            return NotFound();
        }

        var invoice = await _context.Invoices.FindAsync(id.Value);
        if (invoice is null)
        {
            return NotFound();
        }

        Invoice = invoice;
        ViewData["PrintReport"] = true;
        SourceFileName = string.IsNullOrWhiteSpace(invoice.StoredFileName)
            ? "Aucun fichier associé"
            : Path.GetFileName(invoice.StoredFileName);

        if (IsSafeStoredFileName(invoice.StoredFileName))
        {
            var sourcePath = Path.Combine(GetInvoiceDirectory(), invoice.StoredFileName!);
            HasSourceFile = System.IO.File.Exists(sourcePath);
            IsImage = HasSourceFile && (Path.GetExtension(sourcePath).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png");
        }

        return Page();
    }

    public async Task<IActionResult> OnGetDocumentAsync(int? id)
    {
        if (id is null)
        {
            return NotFound();
        }

        var invoice = await _context.Invoices.FindAsync(id.Value);
        if (invoice is null || !IsSafeStoredFileName(invoice.StoredFileName))
        {
            return NotFound();
        }

        var path = Path.Combine(GetInvoiceDirectory(), invoice.StoredFileName!);
        if (!System.IO.File.Exists(path))
        {
            return NotFound();
        }

        return new PhysicalFileResult(path, GetContentType(invoice.StoredFileName!))
        {
            EnableRangeProcessing = true
        };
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

    private static string GetContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        _ => "application/octet-stream"
    };

    private static string GetInvoiceDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DocuFlowAI", "InvoiceFiles");
}
