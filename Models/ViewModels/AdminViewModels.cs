namespace EContractHub.Models.ViewModels;

public class AdminUserItemViewModel
{
    public int UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? OrganizationName { get; set; }
    public string? TaxCode { get; set; }
    public string Role { get; set; } = string.Empty;
    public string PublicKeyXml { get; set; } = string.Empty;
    public bool HasRsaKeyPair { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedContractCount { get; set; }
}

public class AdminAuditLogItemViewModel
{
    public long AuditLogId { get; set; }
    public string? ContractId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? Details { get; set; }
    public string UserEmail { get; set; } = "Hệ thống";
    public string? UserRole { get; set; }
    public string? IpAddress { get; set; }
    public DateTime Timestamp { get; set; }
}

public class AdminAuditLogPageViewModel
{
    public string? ActionFilter { get; set; }
    public string? Keyword { get; set; }
    public int TotalCount { get; set; }
    public List<string> AvailableActions { get; set; } = new();
    public List<AdminAuditLogItemViewModel> Logs { get; set; } = new();
}
