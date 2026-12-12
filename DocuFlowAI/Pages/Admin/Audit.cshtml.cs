using DocuFlowAI.Data;
using DocuFlowAI.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Pages.Admin;

public class AuditModel(AppDbContext context) : PageModel
{
    public List<AuditEvent> Events { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Events = await context.AuditEvents.AsNoTracking()
            .OrderByDescending(item => item.OccurredAtUtc)
            .Take(250)
            .ToListAsync(cancellationToken);
    }
}
