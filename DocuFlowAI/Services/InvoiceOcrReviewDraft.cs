namespace DocuFlowAI.Services;

public sealed class InvoiceOcrReviewDraft
{
    public const string SessionKey = "DocuFlowAI.InvoiceOcrReview";

    public string StoredFileName { get; set; } = "";
    public string DisplayFileName { get; set; } = "";
    public string? Number { get; set; }
    public string? Supplier { get; set; }
    public DateTime? Date { get; set; }
    public DateTime? DueDate { get; set; }
    public decimal? Total { get; set; }
    public string? CurrencyCode { get; set; }
    public float? NumberConfidence { get; set; }
    public float? SupplierConfidence { get; set; }
    public float? DateConfidence { get; set; }
    public float? TotalConfidence { get; set; }
    public float? DueDateConfidence { get; set; }
    public List<InvoiceOcrLineDraft> Lines { get; set; } = [];
}

public sealed class InvoiceOcrLineDraft
{
    public string? ItemReference { get; set; }
    public string Description { get; set; } = "";
    public decimal? Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal? TaxAmount { get; set; }
    public decimal? NetAmount { get; set; }
    public decimal? TotalAmount { get; set; }
    public float? Confidence { get; set; }
}
