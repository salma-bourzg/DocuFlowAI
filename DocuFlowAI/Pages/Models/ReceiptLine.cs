using System.ComponentModel.DataAnnotations;

namespace DocuFlowAI.Models;

public class ReceiptLine
{
    public int Id { get; set; }

    public int ReceiptId { get; set; }
    public Receipt Receipt { get; set; } = null!;

    public int PurchaseOrderLineId { get; set; }
    public PurchaseOrderLine PurchaseOrderLine { get; set; } = null!;

    [Range(typeof(decimal), "0.001", "1000000000")]
    public decimal QuantityReceived { get; set; }
}