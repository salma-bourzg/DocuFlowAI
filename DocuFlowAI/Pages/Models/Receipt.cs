using System.ComponentModel.DataAnnotations;

namespace DocuFlowAI.Models;

public class Receipt
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Le numéro du bon de réception est obligatoire.")]
    [StringLength(60)]
    public string ReceiptNumber { get; set; } = "";

    public int PurchaseOrderId { get; set; }
    public PurchaseOrder PurchaseOrder { get; set; } = null!;

    [DataType(DataType.Date)]
    public DateTime ReceivedAt { get; set; } = DateTime.Today;

    [StringLength(100)]
    public string? DeliveryNoteNumber { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }

    [Required]
    [StringLength(30)]
    public string Status { get; set; } = "Enregistré";

    public string? ReceivedByUserId { get; set; }
    public ApplicationUser? ReceivedByUser { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<ReceiptLine> Lines { get; set; } = new List<ReceiptLine>();
}