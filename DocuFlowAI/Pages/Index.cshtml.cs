using System.Globalization;
using DocuFlowAI.Data;
using DocuFlowAI.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages;

public class IndexModel : PageModel
{
    private readonly AppDbContext _context;

    public int TotalInvoices { get; private set; }
    public int UnpaidCount { get; private set; }
    public int OverdueCount { get; private set; }
    public decimal UnpaidAmount { get; private set; }
    public int PaidCount { get; private set; }
    public decimal PaidAmount { get; private set; }
    public int PaidPercentage { get; private set; }
    public int TotalReceipts { get; private set; }
    public int PartiallyReceivedOrders { get; private set; }
    public int NonConformingInvoices { get; private set; }
    public int IncompleteMatches { get; private set; }
    public int PendingAdminDecisions { get; private set; }
    public List<Invoice> LatestInvoices { get; private set; } = new();
    public List<MonthlyExpense> MonthlyExpenses { get; private set; } = new();
    public List<string> CurrencyCodes { get; private set; } = new();
    public string SelectedCurrencyCode { get; private set; } = "EUR";

    public IndexModel(AppDbContext context)
    {
        _context = context;
    }

    public async Task OnGetAsync(string? currency, CancellationToken cancellationToken)
    {
        CurrencyCodes = await _context.Invoices.AsNoTracking()
            .Select(invoice => invoice.CurrencyCode)
            .Distinct()
            .OrderBy(code => code)
            .ToListAsync(cancellationToken);
        SelectedCurrencyCode = CurrencyCodes.FirstOrDefault(code =>
            string.Equals(code, currency, StringComparison.OrdinalIgnoreCase))
            ?? CurrencyCodes.FirstOrDefault(code => code == "EUR")
            ?? CurrencyCodes.FirstOrDefault()
            ?? "EUR";

        TotalInvoices = await _context.Invoices.CountAsync(cancellationToken);
        TotalReceipts = await _context.Receipts.CountAsync(cancellationToken);
        NonConformingInvoices = await _context.Invoices.CountAsync(invoice => invoice.MatchStatus == "Non conforme", cancellationToken);
        IncompleteMatches = await _context.Invoices.CountAsync(invoice => invoice.MatchStatus == "Incomplet", cancellationToken);
        PendingAdminDecisions = await _context.Invoices.CountAsync(invoice =>
            invoice.MatchStatus == "Non conforme" && invoice.DiscrepancyDecisionStatus == "En attente", cancellationToken);

        var ordersForReceiptProgress = await _context.PurchaseOrders
            .AsNoTracking()
            .Include(order => order.Lines)
            .Include(order => order.Receipts)
                .ThenInclude(receipt => receipt.Lines)
            .ToListAsync(cancellationToken);
        PartiallyReceivedOrders = ordersForReceiptProgress.Count(order =>
        {
            if (order.Lines.Count == 0) return false;
            var receivedLines = order.Receipts.SelectMany(receipt => receipt.Lines).ToList();
            var hasAnyReceipt = receivedLines.Count > 0;
            var fullyReceived = order.Lines.All(line =>
                receivedLines.Where(received => received.PurchaseOrderLineId == line.Id)
                    .Sum(received => received.QuantityReceived) >= line.QuantityOrdered - 0.001m);
            return hasAnyReceipt && !fullyReceived;
        });

        UnpaidCount = await _context.Invoices.CountAsync(invoice => invoice.Status == "À payer", cancellationToken);
        OverdueCount = await _context.Invoices.CountAsync(invoice => invoice.Status == "À payer" &&
            invoice.DueDate.HasValue && invoice.DueDate.Value < DateTime.Today, cancellationToken);

        UnpaidAmount = await _context.Invoices
            .Where(invoice => invoice.Status == "À payer" && invoice.CurrencyCode == SelectedCurrencyCode)
            .SumAsync(invoice => (decimal?)invoice.Total, cancellationToken) ?? 0m;

        PaidCount = await _context.Invoices
            .CountAsync(invoice => invoice.Status == "Payée", cancellationToken);

        PaidAmount = await _context.Invoices
            .Where(invoice => invoice.Status == "Payée" && invoice.CurrencyCode == SelectedCurrencyCode)
            .SumAsync(invoice => (decimal?)invoice.Total, cancellationToken) ?? 0m;

        var totalTrackedAmount = PaidAmount + UnpaidAmount;
        PaidPercentage = totalTrackedAmount == 0m
            ? 0
            : (int)Math.Round(PaidAmount / totalTrackedAmount * 100m);

        var currentMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var firstMonth = currentMonth.AddMonths(-5);
        var monthlyTotals = await _context.Invoices
            .AsNoTracking()
            .Where(invoice => invoice.CurrencyCode == SelectedCurrencyCode && invoice.Date >= firstMonth && invoice.Date < currentMonth.AddMonths(1))
            .GroupBy(invoice => new { invoice.Date.Year, invoice.Date.Month })
            .Select(group => new
            {
                group.Key.Year,
                group.Key.Month,
                Total = group.Sum(invoice => invoice.Total)
            })
            .ToListAsync(cancellationToken);

        var totalsByMonth = monthlyTotals.ToDictionary(
            item => (item.Year, item.Month),
            item => item.Total);
        var maximumMonthlyTotal = monthlyTotals.Select(item => item.Total).DefaultIfEmpty(0m).Max();
        var frenchCulture = CultureInfo.GetCultureInfo("fr-FR");

        MonthlyExpenses = Enumerable.Range(0, 6)
            .Select(offset => firstMonth.AddMonths(offset))
            .Select(month =>
            {
                totalsByMonth.TryGetValue((month.Year, month.Month), out var total);
                var height = maximumMonthlyTotal == 0m
                    ? 0
                    : (int)Math.Max(6, Math.Round(total / maximumMonthlyTotal * 100m));

                return new MonthlyExpense(
                    frenchCulture.DateTimeFormat.GetAbbreviatedMonthName(month.Month),
                    month.ToString("MMMM yyyy", frenchCulture),
                    total,
                    height);
            })
            .ToList();

        LatestInvoices = await _context.Invoices
            .AsNoTracking()
            .OrderByDescending(invoice => invoice.Date)
            .Take(5)
            .ToListAsync(cancellationToken);
    }

    public sealed record MonthlyExpense(string Label, string AccessibleLabel, decimal Total, int Height);
}
