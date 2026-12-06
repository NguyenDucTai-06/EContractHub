namespace EContractHub.Models.ViewModels;

public class XmlValidationError
{
    public int LineNumber { get; set; }
    public int LinePosition { get; set; }
    public string Severity { get; set; } = "Error";
    public string Message { get; set; } = string.Empty;
    public string RawMessage { get; set; } = string.Empty;

    public override string ToString()
    {
        return LineNumber > 0
            ? $"Dòng {LineNumber}, vị trí {LinePosition}: {Message}"
            : Message;
    }
}

public class XmlValidationResult
{
    public bool IsValid => Errors.Count == 0;
    public List<XmlValidationError> Errors { get; set; } = new();
}
