using System.ComponentModel.DataAnnotations;

namespace EContractHub.Models.Entities;

public class AuditLog
{
    public long AuditLogId { get; set; }

    [MaxLength(50)]
    public string? ContractId { get; set; }

    public int? UserId { get; set; }

    [Required]
    [MaxLength(100)]
    public string Action { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string? Details { get; set; }

    [MaxLength(50)]
    public string? IpAddress { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    // Navigation properties
    public Contract? Contract { get; set; }
    public User? User { get; set; }
}
