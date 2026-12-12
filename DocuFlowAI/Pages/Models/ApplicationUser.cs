using Microsoft.AspNetCore.Identity;
using System.ComponentModel.DataAnnotations;

namespace DocuFlowAI.Models;

public class ApplicationUser : IdentityUser
{
    [StringLength(120)]
    public string? DisplayName { get; set; }

    public ICollection<Receipt> ReceiptsReceived { get; set; } = new List<Receipt>();
}