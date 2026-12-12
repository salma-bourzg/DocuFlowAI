using DocuFlowAI.Data;
using DocuFlowAI.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Invoices;

public class IndexModel : PageModel
{
    private readonly AppDbContext _context;

    public List<Invoice> Invoices { get; private set; } = new();

    public IndexModel(AppDbContext context)
    {
        _context = context;
    }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Invoices = await _context.Invoices.AsNoTracking()
            .OrderByDescending(invoice => invoice.Date)
            .ThenByDescending(invoice => invoice.Id)
            .ToListAsync(cancellationToken);
    }
}
