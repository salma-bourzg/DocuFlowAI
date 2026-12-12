using System.ComponentModel.DataAnnotations;
using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Articles;

public class IndexModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly AuditTrailWriter _audit;

    public IndexModel(AppDbContext context, AuditTrailWriter audit)
    {
        _context = context;
        _audit = audit;
    }

    [BindProperty]
    public ArticleInput Input { get; set; } = new();

    public List<Article> Articles { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken) => await LoadArticlesAsync(cancellationToken);

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        NormalizeInput();
        if (ModelState.IsValid && await _context.Articles.AnyAsync(article => article.Reference == Input.Reference, cancellationToken))
            ModelState.AddModelError("Input.Reference", "Cette référence existe déjà.");

        if (!ModelState.IsValid)
        {
            await LoadArticlesAsync(cancellationToken);
            return Page();
        }

        var article = new Article
        {
            Reference = Input.Reference,
            Description = Input.Description,
            Unit = Input.Unit,
            DefaultTaxRate = Input.DefaultTaxRate,
            IsActive = true
        };
        _context.Articles.Add(article);
        _audit.Add("Création", "Article", article.Reference, $"Article {article.Reference} ajouté au catalogue.");
        await _context.SaveChangesAsync(cancellationToken);
        TempData["ArticleMessage"] = "L’article a été ajouté au catalogue.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostArchiveAsync(int id, CancellationToken cancellationToken)
    {
        var article = await _context.Articles.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (article is null) return NotFound();

        article.IsActive = !article.IsActive;
        _audit.Add(article.IsActive ? "Réactivation" : "Archivage", "Article", article.Reference,
            article.IsActive ? "Article réactivé." : "Article archivé; son historique de commande est conservé.");
        await _context.SaveChangesAsync(cancellationToken);
        TempData["ArticleMessage"] = article.IsActive ? "L’article a été réactivé." : "L’article a été archivé.";
        return RedirectToPage();
    }

    private void NormalizeInput()
    {
        Input.Reference = (Input.Reference ?? "").Trim().ToUpperInvariant();
        Input.Description = (Input.Description ?? "").Trim();
        Input.Unit = string.IsNullOrWhiteSpace(Input.Unit) ? "unité" : Input.Unit.Trim();
    }

    private async Task LoadArticlesAsync(CancellationToken cancellationToken)
    {
        Articles = await _context.Articles.AsNoTracking()
            .OrderByDescending(article => article.IsActive)
            .ThenBy(article => article.Reference)
            .ToListAsync(cancellationToken);
    }

    public sealed class ArticleInput
    {
        [Required(ErrorMessage = "La référence est obligatoire."), StringLength(80)]
        public string Reference { get; set; } = "";

        [Required(ErrorMessage = "La désignation est obligatoire."), StringLength(250)]
        public string Description { get; set; } = "";

        [StringLength(40)]
        public string Unit { get; set; } = "unité";

        [Range(typeof(decimal), "0", "100", ErrorMessage = "La TVA doit être comprise entre 0 et 100 %.")]
        public decimal DefaultTaxRate { get; set; } = 20m;
    }
}
