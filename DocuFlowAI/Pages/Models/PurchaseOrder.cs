using System.ComponentModel.DataAnnotations;

namespace DocuFlowAI.Models;

public class PurchaseOrder
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Le numéro du bon est obligatoire.")]
    [StringLength(50)]
    public string OrderNumber { get; set; } = "";

    [Required(ErrorMessage = "Le fournisseur est obligatoire.")]
    [StringLength(200)]
    public string Supplier { get; set; } = "";

    [Required(ErrorMessage = "La date est obligatoire.")]
    [DataType(DataType.Date)]
    public DateTime OrderDate { get; set; } = DateTime.Today;

    [Range(0.01, 100000000, ErrorMessage = "Le montant prévu doit être supérieur à zéro.")]
    public decimal ExpectedTotal { get; set; }

    [Required]
    [StringLength(3)]
    [RegularExpression("(?i)^[A-Z]{3}$")]
    public string CurrencyCode { get; set; } = "EUR";

    [Required]
    [StringLength(40)]
    public string Status { get; set; } = "Ouvert";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Invoice> Invoices { get; set; } = new List<Invoice>();

    public ICollection<PurchaseOrderLine> Lines { get; set; } = new List<PurchaseOrderLine>();
    public ICollection<Receipt> Receipts { get; set; } = new List<Receipt>();
}
