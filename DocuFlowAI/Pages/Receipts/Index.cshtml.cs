using DocuFlowAI.Data;
using DocuFlowAI.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Receipts;

public class IndexModel(AppDbContext context) : PageModel
{
    public List<Receipt> Receipts { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Receipts = await context.Receipts.AsNoTracking()
            .Include(receipt => receipt.PurchaseOrder)
            .Include(receipt => receipt.Lines).ThenInclude(line => line.PurchaseOrderLine)
            .OrderByDescending(receipt => receipt.ReceivedAt)
            .ThenByDescending(receipt => receipt.Id)
            .ToListAsync(cancellationToken);
    }
}
