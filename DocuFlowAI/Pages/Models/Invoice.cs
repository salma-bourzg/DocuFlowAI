using System.ComponentModel.DataAnnotations;

namespace DocuFlowAI.Models;

public class Invoice
{
    public int Id { get; set; }

    [Required]
    public string Number { get; set; } = "";

    [Required]
    public string Supplier { get; set; } = "";

    public DateTime Date { get; set; }

    [DataType(DataType.Date)]
    public DateTime? DueDate { get; set; }

    [Range(0.01, 100000000, ErrorMessage = "Le montant doit être supérieur à zéro.")]
    public decimal Total { get; set; }

    [Required]
    [StringLength(3)]
    [RegularExpression("(?i)^[A-Z]{3}$")]
    public string CurrencyCode { get; set; } = "EUR";

    public string Status { get; set; } = "À payer";
    public string? StoredFileName { get; set; }

    public bool DuplicateReviewConfirmed { get; set; }
    public int? PossibleDuplicateInvoiceId { get; set; }
    public DateTime? DuplicateReviewedAtUtc { get; set; }

    [StringLength(200)]
    public string? DiscrepancyApprovedBy { get; set; }

    [StringLength(1000)]
    public string? DiscrepancyReason { get; set; }

    public DateTime? DiscrepancyApprovedAtUtc { get; set; }

    [StringLength(30)]
    public string MatchStatus { get; set; } = "Incomplet";

    public string? MatchFindingsJson { get; set; }

    public DateTime? MatchEvaluatedAtUtc { get; set; }

    [StringLength(30)]
    public string DiscrepancyDecisionStatus { get; set; } = "Sans objet";

    [StringLength(256)]
    public string? DiscrepancyDecisionBy { get; set; }

    [StringLength(1000)]
    public string? DiscrepancyDecisionReason { get; set; }

    public DateTime? DiscrepancyDecisionAtUtc { get; set; }

    public int? PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }

    public bool IsOverdue => Status == "À payer" && DueDate.HasValue && DueDate.Value.Date < DateTime.Today;

    public ICollection<InvoiceLine> Lines { get; set; } = new List<InvoiceLine>();
}
