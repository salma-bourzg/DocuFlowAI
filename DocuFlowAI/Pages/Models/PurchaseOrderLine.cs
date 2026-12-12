using System.ComponentModel.DataAnnotations;

namespace DocuFlowAI.Models;

public class PurchaseOrderLine
{
    public int Id { get; set; }

    public int PurchaseOrderId { get; set; }
    public PurchaseOrder PurchaseOrder { get; set; } = null!;

    public int? ArticleId { get; set; }
    public Article? Article { get; set; }

    [StringLength(80)]
    public string? ItemReference { get; set; }

    [Required(ErrorMessage = "La désignation est obligatoire.")]
    [StringLength(250)]
    public string Description { get; set; } = "";

    [Range(typeof(decimal), "0.001", "1000000000")]
    public decimal QuantityOrdered { get; set; }

    [Range(typeof(decimal), "0", "1000000000")]
    public decimal UnitPrice { get; set; }

    [Range(typeof(decimal), "0", "100")]
    public decimal? TaxRate { get; set; }

    [Range(typeof(decimal), "0", "1000000000")]
    public decimal NetAmount { get; set; }

    [Range(typeof(decimal), "0", "1000000000")]
    public decimal? TaxAmount { get; set; }

    [Range(typeof(decimal), "0", "1000000000")]
    public decimal TotalAmount { get; set; }

    public ICollection<ReceiptLine> ReceiptLines { get; set; } = new List<ReceiptLine>();
    public ICollection<InvoiceLine> InvoiceLines { get; set; } = new List<InvoiceLine>();
}
