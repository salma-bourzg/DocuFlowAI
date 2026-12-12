using System.ComponentModel.DataAnnotations;
using DocuFlowAI.Data;
using DocuFlowAI.Models;
using DocuFlowAI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.PurchaseOrders;

public class CreateModel : PageModel
{
    private readonly AppDbContext _context;
    private readonly AuditTrailWriter _audit;

    public CreateModel(AppDbContext context, AuditTrailWriter audit)
    {
        _context = context;
        _audit = audit;
    }

    [BindProperty]
    public PurchaseOrderInput Input { get; set; } = new();

    public List<Article> AvailableArticles { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Input.OrderDate = DateTime.Today;
        Input.Lines = [new() { QuantityOrdered = 1m }];
        await LoadArticlesAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        Input.CurrencyCode = (Input.CurrencyCode ?? "").Trim().ToUpperInvariant();
        Input.Lines ??= [];
        await LoadArticlesAsync(cancellationToken);
        var lines = new List<PurchaseOrderLineInput>();
        for (var index = 0; index < Input.Lines.Count; index++)
        {
            var line = Input.Lines[index];
            var isBlank = line.ArticleId is null && string.IsNullOrWhiteSpace(line.Description) && string.IsNullOrWhiteSpace(line.ItemReference) && line.UnitPrice == 0m && line.TaxRate == 0m;
            if (isBlank)
            {
                foreach (var field in new[] { "ArticleId", "Description", "QuantityOrdered", "UnitPrice", "TaxRate", "ItemReference" })
                    ModelState.Remove($"Input.Lines[{index}].{field}");
            }
            else lines.Add(line);
        }
        if (lines.Count == 0)
            ModelState.AddModelError("Input.Lines", "Ajoute au moins un article au bon de commande.");
        foreach (var (line, index) in lines.Select((line, index) => (line, index)))
        {
            if (line.ArticleId.HasValue && !AvailableArticles.Any(article => article.Id == line.ArticleId.Value))
                ModelState.AddModelError($"Input.Lines[{index}].ArticleId", "Choisis un article actif du catalogue.");
        }
        if (!ModelState.IsValid) return Page();

        var number = Input.OrderNumber.Trim();
        var alreadyExists = await _context.PurchaseOrders
            .AnyAsync(order => order.OrderNumber == number, cancellationToken);
        if (alreadyExists)
        {
            ModelState.AddModelError("Input.OrderNumber", "Ce numéro de bon existe déjà.");
            return Page();
        }

        var orderLines = lines.Select(line => CreateLine(line)).ToList();
        var lineTotal = orderLines.Sum(line => line.TotalAmount);
        if (lineTotal > Input.ExpectedTotal + 0.01m)
        {
            ModelState.AddModelError("Input.ExpectedTotal", $"Le total des articles ({lineTotal:N2} {Input.CurrencyCode}) dépasse le montant autorisé.");
            return Page();
        }

        var order = new PurchaseOrder
        {
            OrderNumber = number,
            Supplier = Input.Supplier.Trim(),
            OrderDate = Input.OrderDate.Date,
            ExpectedTotal = Input.ExpectedTotal,
            CurrencyCode = Input.CurrencyCode.Trim().ToUpperInvariant(),
            Status = "Ouvert",
            CreatedAt = DateTime.UtcNow,
            Lines = orderLines
        };

        _context.PurchaseOrders.Add(order);
        _audit.Add("Création", "Bon de commande", order.OrderNumber, $"Bon {order.OrderNumber} créé pour {order.Supplier}.");
        await _context.SaveChangesAsync(cancellationToken);
        TempData["PurchaseOrderMessage"] = "Le bon de commande a été enregistré.";
        return RedirectToPage("./Index");
    }

    private static PurchaseOrderLine CreateLine(PurchaseOrderLineInput input)
    {
        var net = Math.Round(input.QuantityOrdered * input.UnitPrice, 2, MidpointRounding.AwayFromZero);
        var tax = Math.Round(net * input.TaxRate / 100m, 2, MidpointRounding.AwayFromZero);
        return new PurchaseOrderLine
        {
            ArticleId = input.ArticleId,
            ItemReference = string.IsNullOrWhiteSpace(input.ItemReference) ? null : input.ItemReference.Trim(),
            Description = input.Description.Trim(),
            QuantityOrdered = input.QuantityOrdered,
            UnitPrice = input.UnitPrice,
            TaxRate = input.TaxRate,
            NetAmount = net,
            TaxAmount = tax,
            TotalAmount = net + tax
        };
    }

    private async Task LoadArticlesAsync(CancellationToken cancellationToken)
    {
        AvailableArticles = await _context.Articles.AsNoTracking()
            .Where(article => article.IsActive)
            .OrderBy(article => article.Reference)
            .ToListAsync(cancellationToken);
    }

    public sealed class PurchaseOrderInput
    {
        [Required(ErrorMessage = "Le numéro du bon est obligatoire.")]
        [StringLength(50)]
        public string OrderNumber { get; set; } = "";

        [Required(ErrorMessage = "Le fournisseur est obligatoire.")]
        [StringLength(200)]
        public string Supplier { get; set; } = "";

        [Required(ErrorMessage = "La date est obligatoire.")]
        [DataType(DataType.Date)]
        public DateTime OrderDate { get; set; } = DateTime.Today;

        [Required(ErrorMessage = "Le montant est obligatoire.")]
        [Range(0.01, 100000000, ErrorMessage = "Le montant prévu doit être supérieur à zéro.")]
        public decimal ExpectedTotal { get; set; }

        [Required(ErrorMessage = "La devise est obligatoire.")]
        [StringLength(3, MinimumLength = 3)]
        [RegularExpression("^[A-Za-z]{3}$", ErrorMessage = "Utilise un code devise à 3 lettres, par exemple EUR ou MAD.")]
        public string CurrencyCode { get; set; } = "EUR";

        public List<PurchaseOrderLineInput> Lines { get; set; } = [new()];
    }

    public sealed class PurchaseOrderLineInput
    {
        public int? ArticleId { get; set; }

        [StringLength(80)]
        public string? ItemReference { get; set; }

        [Required(ErrorMessage = "La désignation est obligatoire.")]
        [StringLength(250)]
        public string Description { get; set; } = "";

        [Range(typeof(decimal), "0.001", "1000000000", ErrorMessage = "La quantité doit être supérieure à zéro.")]
        public decimal QuantityOrdered { get; set; }

        [Range(typeof(decimal), "0", "1000000000")]
        public decimal UnitPrice { get; set; }

        [Range(typeof(decimal), "0", "100")]
        public decimal TaxRate { get; set; }
    }
}
