namespace EContractHub.Models.ViewModels;

public class ContractDashboardViewModel
{
    public int TotalCount { get; set; }
    public int DraftCount { get; set; }
    public int PendingCount { get; set; }
    public int SignedCount { get; set; }
    public int TamperedCount { get; set; }

    public ContractSearchFilter Filter { get; set; } = new();
    public bool IsFiltered { get; set; }
    public List<ContractViewModel> Contracts { get; set; } = new();
}

public class ContractVersionItem
{
    public int VersionNumber { get; set; }
    public string XmlFilePath { get; set; } = string.Empty;
    public string? FileHashSha256 { get; set; }
    public string? ChangeSummary { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class AuditLogItem
{
    public string Action { get; set; } = string.Empty;
    public string? Details { get; set; }
    public string? UserEmail { get; set; }
    public string? IpAddress { get; set; }
    public DateTime Timestamp { get; set; }
}

public class ContractDetailsViewModel
{
    public ContractViewModel Contract { get; set; } = new();
    public SignatureVerificationResult Verification { get; set; } = new();
    public List<ContractVersionItem> Versions { get; set; } = new();
    public List<AuditLogItem> AuditLogs { get; set; } = new();

    public string CurrentUserRole { get; set; } = string.Empty;
    public string CurrentUserEmail { get; set; } = string.Empty;
    public bool CanCurrentUserSign { get; set; }
    public bool CanEdit { get; set; }
    public bool CanCancel { get; set; }
}

public class XmlSyncViewModel
{
    public int TotalContractsInDb { get; set; }
    public int TotalVersionsInDb { get; set; }
    public DateTime? LastSyncTime { get; set; }

    public bool HasImportResult { get; set; }
    public bool ImportSuccess { get; set; }
    public string? ImportMessage { get; set; }
    public string? ImportedContractId { get; set; }
    public List<XmlValidationError> ValidationErrors { get; set; } = new();
}
