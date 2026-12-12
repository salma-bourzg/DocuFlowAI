using System.Security.Claims;
using DocuFlowAI.Data;
using DocuFlowAI.Models;

namespace DocuFlowAI.Services;

public sealed class AuditTrailWriter(AppDbContext context, IHttpContextAccessor httpContextAccessor)
{
    public void Add(string action, string entityType, object? entityId, string summary, string? reason = null)
    {
        var principal = httpContextAccessor.HttpContext?.User;
        context.AuditEvents.Add(new AuditEvent
        {
            ActorName = principal?.Identity?.Name ?? "Système",
            ActorUserId = principal?.FindFirstValue(ClaimTypes.NameIdentifier),
            Action = action,
            EntityType = entityType,
            EntityId = entityId?.ToString() ?? "",
            Summary = summary,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            OccurredAtUtc = DateTime.UtcNow
        });
    }
}
