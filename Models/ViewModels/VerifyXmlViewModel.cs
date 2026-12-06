namespace EContractHub.Models.ViewModels;

public class VerifyXmlViewModel
{
    public bool HasResult { get; set; }
    public string? FileName { get; set; }
    public string? ErrorMessage { get; set; }

    public XmlValidationResult? XsdResult { get; set; }
    public SignatureVerificationResult? SignatureResult { get; set; }
    public ContractViewModel? ContractSummary { get; set; }
}
