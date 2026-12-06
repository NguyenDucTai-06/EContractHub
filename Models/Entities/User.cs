using System.ComponentModel.DataAnnotations;

namespace EContractHub.Models.Entities;

public class User
{
    public int UserId { get; set; }

    [Required]
    [MaxLength(255)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(500)]
    public string PasswordHash { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(255)]
    public string? OrganizationName { get; set; }

    [MaxLength(20)]
    public string? TaxCode { get; set; }

    /// <summary>
    /// Chỉ nhận một trong 3 giá trị: Admin, SideA, SideB
    /// </summary>
    [Required]
    [MaxLength(20)]
    public string Role { get; set; } = "SideA";

    /// <summary>
    /// Khóa công khai RSA định dạng XML (dùng để Verify chữ ký W3C XMLDSig)
    /// </summary>
    [Required]
    public string PublicKeyXml { get; set; } = string.Empty;

    /// <summary>
    /// Khóa bí mật RSA định dạng XML (dùng để ký số W3C XMLDSig)
    /// </summary>
    [Required]
    public string PrivateKeyXml { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation properties
    public ICollection<Contract> CreatedContracts { get; set; } = new List<Contract>();
    public ICollection<Contract> SideAContracts { get; set; } = new List<Contract>();
    public ICollection<Contract> SideBContracts { get; set; } = new List<Contract>();
    public ICollection<ContractVersion> CreatedVersions { get; set; } = new List<ContractVersion>();
    public ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();
}
