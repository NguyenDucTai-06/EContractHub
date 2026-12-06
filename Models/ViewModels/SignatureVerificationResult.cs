namespace EContractHub.Models.ViewModels;

public class SignerSignatureDetail
{
    public string SignatureId { get; set; } = string.Empty;
    public string SignerRole { get; set; } = string.Empty;
    public string SignerEmail { get; set; } = string.Empty;
    public string SignerName { get; set; } = string.Empty;
    public string OrganizationName { get; set; } = string.Empty;
    public DateTime? SignedAt { get; set; }
    public bool IsValid { get; set; }
    public string ValidationMessage { get; set; } = string.Empty;
}

public class SignatureVerificationResult
{
    public bool HasSignatures => Signatures.Count > 0;
    public bool IsSideASigned { get; set; }
    public bool IsSideBSigned { get; set; }
    public bool IsFullySigned => IsSideASigned && IsSideBSigned && !IsTampered;
    public bool IsTampered { get; set; }
    public string SummaryMessage { get; set; } = string.Empty;
    public List<SignerSignatureDetail> Signatures { get; set; } = new();
}
