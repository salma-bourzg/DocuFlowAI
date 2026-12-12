using System.ComponentModel.DataAnnotations;

namespace DocuFlowAI.Models;

public class AuditEvent
{
    public long Id { get; set; }

    [Required, StringLength(256)]
    public string ActorName { get; set; } = "";

    [StringLength(450)]
    public string? ActorUserId { get; set; }

    [Required, StringLength(40)]
    public string Action { get; set; } = "";

    [Required, StringLength(60)]
    public string EntityType { get; set; } = "";

    [StringLength(80)]
    public string EntityId { get; set; } = "";

    [Required, StringLength(1000)]
    public string Summary { get; set; } = "";

    [StringLength(1000)]
    public string? Reason { get; set; }

    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}
