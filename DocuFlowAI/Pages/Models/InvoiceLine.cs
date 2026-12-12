using System.ComponentModel.DataAnnotations;

namespace DocuFlowAI.Models;

public class InvoiceLine
{
    public int Id { get; set; }

    public int InvoiceId { get; set; }
    public Invoice Invoice { get; set; } = null!;

    public int? PurchaseOrderLineId { get; set; }
    public PurchaseOrderLine? PurchaseOrderLine { get; set; }

    [StringLength(80)]
    public string? ItemReference { get; set; }

    [Required]
    [StringLength(250)]
    public string Description { get; set; } = "";

    [Range(typeof(decimal), "0.001", "1000000000")]
    public decimal Quantity { get; set; }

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
}