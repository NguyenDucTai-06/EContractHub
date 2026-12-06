using System.ComponentModel.DataAnnotations;

namespace EContractHub.Models.Entities;

public class ContractVersion
{
    public int VersionId { get; set; }

    [Required]
    [MaxLength(50)]
    public string ContractId { get; set; } = string.Empty;

    public int VersionNumber { get; set; }

    [Required]
    [MaxLength(500)]
    public string XmlFilePath { get; set; } = string.Empty;

    [MaxLength(128)]
    public string? FileHashSha256 { get; set; }

    [MaxLength(500)]
    public string? ChangeSummary { get; set; }

    public int CreatedByUserId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation properties
    public Contract Contract { get; set; } = null!;
    public User CreatedByUser { get; set; } = null!;
}
