using System.ComponentModel.DataAnnotations;

namespace EContractHub.Models.Entities;

/// <summary>
/// Chỉ lưu metadata hợp đồng để lọc nhanh, phân quyền và đồng bộ 2 chiều DB &lt;-&gt; XML.
/// Toàn bộ nội dung điều khoản, các bên và chữ ký số nằm trong file XML (Single Source of Truth).
/// </summary>
public class Contract
{
    [Key]
    [MaxLength(50)]
    public string ContractId { get; set; } = string.Empty;

    [Required]
    [MaxLength(300)]
    public string Title { get; set; } = string.Empty;

    public decimal TotalValue { get; set; }

    [Required]
    [MaxLength(10)]
    public string Currency { get; set; } = "VND";

    /// <summary>
    /// Draft | Pending | PartiallySigned | Signed | Cancelled | Tampered
    /// </summary>
    [Required]
    [MaxLength(30)]
    public string Status { get; set; } = "Draft";

    public int CurrentVersion { get; set; } = 1;

    /// <summary>
    /// Đường dẫn tương đối tới file XML phiên bản hiện tại (ví dụ: Storage/Contracts/{ContractId}-v{Version}.xml)
    /// </summary>
    [Required]
    [MaxLength(500)]
    public string XmlFilePath { get; set; } = string.Empty;

    public int CreatedByUserId { get; set; }
    public int? SideAUserId { get; set; }
    public int? SideBUserId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SignedAt { get; set; }

    // Navigation properties
    public User CreatedByUser { get; set; } = null!;
    public User? SideAUser { get; set; }
    public User? SideBUser { get; set; }
    public ICollection<ContractVersion> Versions { get; set; } = new List<ContractVersion>();
    public ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();
}
