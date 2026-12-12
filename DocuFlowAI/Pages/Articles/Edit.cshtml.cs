using System.ComponentModel.DataAnnotations;
using DocuFlowAI.Data;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Articles;

public class EditModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly AuditTrailWriter _audit;

    public EditModel(AppDbContext context, AuditTrailWriter audit)
    {
        _context = context;
        _audit = audit;
    }

    [BindProperty] public ArticleInput Input { get; set; } = new();
    [BindProperty] public int Id { get; set; }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
    {
        var article = await _context.Articles.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (article is null) return NotFound();
        Id = article.Id;
        Input = new ArticleInput { Reference = article.Reference, Description = article.Description, Unit = article.Unit, DefaultTaxRate = article.DefaultTaxRate, IsActive = article.IsActive };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        Input.Reference = (Input.Reference ?? "").Trim().ToUpperInvariant();
        Input.Description = (Input.Description ?? "").Trim();
        Input.Unit = string.IsNullOrWhiteSpace(Input.Unit) ? "unité" : Input.Unit.Trim();
        var article = await _context.Articles.SingleOrDefaultAsync(item => item.Id == Id, cancellationToken);
        if (article is null) return NotFound();

        if (ModelState.IsValid && await _context.Articles.AnyAsync(item => item.Id != Id && item.Reference == Input.Reference, cancellationToken))
            ModelState.AddModelError("Input.Reference", "Cette référence est déjà utilisée par un autre article.");
        if (!ModelState.IsValid) return Page();

        article.Reference = Input.Reference;
        article.Description = Input.Description;
        article.Unit = Input.Unit;
        article.DefaultTaxRate = Input.DefaultTaxRate;
        article.IsActive = Input.IsActive;
        _audit.Add("Modification", "Article", article.Reference, $"Article {article.Reference} modifié.");
        await _context.SaveChangesAsync(cancellationToken);
        TempData["ArticleMessage"] = "L’article a été modifié.";
        return RedirectToPage("./Index");
    }

    public sealed class ArticleInput
    {
        [Required(ErrorMessage = "La référence est obligatoire."), StringLength(80)] public string Reference { get; set; } = "";
        [Required(ErrorMessage = "La désignation est obligatoire."), StringLength(250)] public string Description { get; set; } = "";
        [StringLength(40)] public string Unit { get; set; } = "unité";
        [Range(typeof(decimal), "0", "100", ErrorMessage = "La TVA doit être comprise entre 0 et 100 %.")] public decimal DefaultTaxRate { get; set; }
        public bool IsActive { get; set; }
    }
}
