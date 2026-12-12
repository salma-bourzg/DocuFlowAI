using System.ComponentModel.DataAnnotations;

namespace DocuFlowAI.Models;

public class Article
{
    public int Id { get; set; }

    [Required(ErrorMessage = "La référence est obligatoire.")]
    [StringLength(80)]
    public string Reference { get; set; } = "";

    [Required(ErrorMessage = "La désignation est obligatoire.")]
    [StringLength(250)]
    public string Description { get; set; } = "";

    [StringLength(40)]
    public string Unit { get; set; } = "unité";

    [Range(typeof(decimal), "0", "100")]
    public decimal DefaultTaxRate { get; set; }

    public bool IsActive { get; set; } = true;
}
