using Azure;
using Azure.AI.DocumentIntelligence;
using Microsoft.Extensions.Options;

namespace DocuFlowAI.Services;

public sealed class AzureDocumentIntelligenceOptions
{
    public const string SectionName = "AzureDocumentIntelligence";

    public string Endpoint { get; set; } = "";
    public string Key { get; set; } = "";
}

public sealed record InvoiceOcrResult(
    string? Number,
    string? Supplier,
    DateTime? Date,
    decimal? Total,
    float? NumberConfidence = null,
    float? SupplierConfidence = null,
    float? DateConfidence = null,
    float? TotalConfidence = null,
    string? CurrencyCode = null,
    DateTime? DueDate = null,
    float? DueDateConfidence = null,
    IReadOnlyList<InvoiceOcrLineDraft>? Lines = null)
{
    public bool HasExtractedFields =>
        !string.IsNullOrWhiteSpace(Number) ||
        !string.IsNullOrWhiteSpace(Supplier) ||
        Date.HasValue ||
        Total.HasValue;
}
public interface IInvoiceOcrService
{
    bool IsConfigured { get; }

    Task<InvoiceOcrResult> AnalyzeInvoiceAsync(
        Stream document,
        CancellationToken cancellationToken = default);
}

public sealed class AzureInvoiceOcrService : IInvoiceOcrService
{
    private readonly DocumentIntelligenceClient? _client;

    public bool IsConfigured => _client is not null;

    public AzureInvoiceOcrService(IOptions<AzureDocumentIntelligenceOptions> options)
    {
        var settings = options.Value;
        if (Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out var endpoint) &&
            endpoint.Scheme == Uri.UriSchemeHttps &&
            !string.IsNullOrWhiteSpace(settings.Key))
        {
            _client = new DocumentIntelligenceClient(endpoint, new AzureKeyCredential(settings.Key));
        }
    }

    public async Task<InvoiceOcrResult> AnalyzeInvoiceAsync(
        Stream document,
        CancellationToken cancellationToken = default)
    {
        if (_client is null)
        {
            throw new InvalidOperationException(
                "Azure Document Intelligence n'est pas configuré. Ajoutez l'endpoint et la clé dans les secrets utilisateur.");
        }

        using var memoryStream = new MemoryStream();
        await document.CopyToAsync(memoryStream, cancellationToken);
        var fileData = BinaryData.FromBytes(memoryStream.ToArray());

        var operation = await _client.AnalyzeDocumentAsync(
            WaitUntil.Completed,
            "prebuilt-invoice",
            fileData,
            cancellationToken);

        var analyzedDocument = operation.Value.Documents.FirstOrDefault();
        if (analyzedDocument is null)
        {
            return new InvoiceOcrResult(null, null, null, null);
        }

        var fields = analyzedDocument.Fields;
        return new InvoiceOcrResult(
            ReadString(fields, "InvoiceId"),
            ReadString(fields, "VendorName"),
            ReadDate(fields, "InvoiceDate"),
            ReadAmount(fields, "InvoiceTotal"),
            ReadConfidence(fields, "InvoiceId"),
            ReadConfidence(fields, "VendorName"),
            ReadConfidence(fields, "InvoiceDate"),
            ReadConfidence(fields, "InvoiceTotal"),
            ReadCurrencyCode(fields, "InvoiceTotal"),
            ReadDate(fields, "DueDate"),
            ReadConfidence(fields, "DueDate"),
            ReadInvoiceLines(fields));
    }

    private static IReadOnlyList<InvoiceOcrLineDraft> ReadInvoiceLines(IReadOnlyDictionary<string, DocumentField> fields)
    {
        if (!fields.TryGetValue("Items", out var items) || items.ValueList is null)
        {
            return [];
        }

        var result = new List<InvoiceOcrLineDraft>();
        foreach (var item in items.ValueList)
        {
            var values = item.ValueDictionary;
            if (values is null) continue;

            var description = ReadString(values, "Description");
            if (string.IsNullOrWhiteSpace(description)) continue;

            var quantity = ReadAmount(values, "Quantity");
            var unitPrice = ReadAmount(values, "UnitPrice");
            var netAmount = ReadAmount(values, "Amount");
            var taxAmount = ReadAmount(values, "Tax");
            result.Add(new InvoiceOcrLineDraft
            {
                ItemReference = ReadString(values, "ProductCode"),
                Description = description,
                Quantity = quantity,
                UnitPrice = unitPrice,
                NetAmount = netAmount,
                TaxAmount = taxAmount,
                TotalAmount = netAmount.HasValue ? netAmount.Value + (taxAmount ?? 0m) : null,
                Confidence = item.Confidence
            });
        }

        return result;
    }

    private static string? ReadCurrencyCode(
        IReadOnlyDictionary<string, DocumentField> fields,
        string fieldName)
    {
        if (!fields.TryGetValue(fieldName, out var field) || field.FieldType != DocumentFieldType.Currency)
        {
            return null;
        }

        var currencyCode = field.ValueCurrency.CurrencyCode;
        return string.IsNullOrWhiteSpace(currencyCode) ? null : currencyCode.Trim().ToUpperInvariant();
    }

    private static float? ReadConfidence(
        IReadOnlyDictionary<string, DocumentField> fields,
        string fieldName) => fields.TryGetValue(fieldName, out var field)
            ? field.Confidence
            : null;

    private static string? ReadString(
        IReadOnlyDictionary<string, DocumentField> fields,
        string fieldName)
    {
        if (!fields.TryGetValue(fieldName, out var field))
        {
            return null;
        }

        var value = field.FieldType == DocumentFieldType.String
            ? field.ValueString
            : field.Content;

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static DateTime? ReadDate(
        IReadOnlyDictionary<string, DocumentField> fields,
        string fieldName)
    {
        if (!fields.TryGetValue(fieldName, out var field))
        {
            return null;
        }

        if (field.FieldType == DocumentFieldType.Date && field.ValueDate.HasValue)
        {
            return field.ValueDate.Value.Date;
        }

        return DateTime.TryParse(field.Content, out var parsed) ? parsed.Date : null;
    }

    private static decimal? ReadAmount(
        IReadOnlyDictionary<string, DocumentField> fields,
        string fieldName)
    {
        if (!fields.TryGetValue(fieldName, out var field))
        {
            return null;
        }

        if (field.FieldType == DocumentFieldType.Currency)
        {
            return Convert.ToDecimal(field.ValueCurrency.Amount);
        }

        if (field.FieldType == DocumentFieldType.Double)
        {
            return Convert.ToDecimal(field.ValueDouble);
        }

        return decimal.TryParse(field.Content, out var parsed) ? parsed : null;
    }
}
