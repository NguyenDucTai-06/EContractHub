using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using EContractHub.Models.ViewModels;
using Microsoft.AspNetCore.Hosting;

namespace EContractHub.Services;

/// <summary>
/// Service kiểm tra tính hợp lệ của tài liệu XML hợp đồng theo lược đồ Storage/Schemas/Contract.xsd.
/// </summary>
public class XmlValidationService
{
    public const string TargetNamespace = "http://econtracthub.vn/schema/v1";

    private readonly XmlSchemaSet _schemaSet;
    private readonly string _schemaFilePath;

    public XmlValidationService(IWebHostEnvironment env)
    {
        _schemaFilePath = Path.Combine(env.ContentRootPath, "Storage", "Schemas", "Contract.xsd");
        if (!File.Exists(_schemaFilePath))
        {
            throw new FileNotFoundException(
                $"Không tìm thấy tệp lược đồ XSD tại đường dẫn: {_schemaFilePath}",
                _schemaFilePath);
        }

        _schemaSet = new XmlSchemaSet();
        _schemaSet.Add(TargetNamespace, _schemaFilePath);
        _schemaSet.Compile();
    }

    /// <summary>
    /// Kiểm tra hợp lệ từ chuỗi XML.
    /// </summary>
    public XmlValidationResult ValidateXmlString(string xmlContent)
    {
        var result = new XmlValidationResult();

        if (string.IsNullOrWhiteSpace(xmlContent))
        {
            result.Errors.Add(new XmlValidationError
            {
                LineNumber = 0,
                LinePosition = 0,
                Severity = "Error",
                Message = "Nội dung XML đang trống.",
                RawMessage = "XML content is empty."
            });
            return result;
        }

        using var stringReader = new StringReader(xmlContent);
        result = ValidateWithTextReader(stringReader);
        if (result.IsValid)
        {
            ValidateLogicalDateRules(xmlContent, result);
            ValidateLogicalPartyRules(xmlContent, result);
        }
        return result;
    }

    /// <summary>
    /// Kiểm tra hợp lệ từ đường dẫn file XML trên đĩa.
    /// </summary>
    public XmlValidationResult ValidateXmlFile(string filePath)
    {
        var result = new XmlValidationResult();

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            result.Errors.Add(new XmlValidationError
            {
                LineNumber = 0,
                LinePosition = 0,
                Severity = "Error",
                Message = $"Không tìm thấy tệp XML tại đường dẫn: {filePath}",
                RawMessage = "XML file not found."
            });
            return result;
        }

        var xmlContent = File.ReadAllText(filePath);
        return ValidateXmlString(xmlContent);
    }

    /// <summary>
    /// Kiểm tra hợp lệ từ Stream (không đóng stream gốc nếu có thể tua lại, hỗ trợ upload từ ngoài).
    /// </summary>
    public XmlValidationResult ValidateXmlStream(Stream xmlStream)
    {
        var result = new XmlValidationResult();

        if (xmlStream == null || !xmlStream.CanRead)
        {
            result.Errors.Add(new XmlValidationError
            {
                LineNumber = 0,
                LinePosition = 0,
                Severity = "Error",
                Message = "Luồng dữ liệu XML không hợp lệ hoặc không thể đọc.",
                RawMessage = "XML stream is null or unreadable."
            });
            return result;
        }

        if (xmlStream.CanSeek)
        {
            xmlStream.Position = 0;
        }

        using var streamReader = new StreamReader(xmlStream, leaveOpen: true);
        var xmlContent = streamReader.ReadToEnd();
        var validationResult = ValidateXmlString(xmlContent);

        if (xmlStream.CanSeek)
        {
            xmlStream.Position = 0;
        }

        return validationResult;
    }

    /// <summary>
    /// Kiểm tra hợp lệ từ đối tượng XDocument.
    /// </summary>
    public XmlValidationResult ValidateXDocument(XDocument document)
    {
        if (document == null)
        {
            var result = new XmlValidationResult();
            result.Errors.Add(new XmlValidationError
            {
                LineNumber = 0,
                LinePosition = 0,
                Severity = "Error",
                Message = "Tài liệu XDocument không được phép null.",
                RawMessage = "XDocument is null."
            });
            return result;
        }

        return ValidateXmlString(document.ToString(SaveOptions.None));
    }

    private XmlValidationResult ValidateWithTextReader(TextReader textReader)
    {
        var result = new XmlValidationResult();

        var settings = new XmlReaderSettings
        {
            Schemas = _schemaSet,
            ValidationType = ValidationType.Schema,
            ValidationFlags = XmlSchemaValidationFlags.ProcessIdentityConstraints
                            | XmlSchemaValidationFlags.ReportValidationWarnings,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        };

        settings.ValidationEventHandler += (_, args) =>
        {
            var rawMsg = args.Message ?? "Lỗi xác thực XSD không xác định.";

            // Bỏ qua cảnh báo "Could not find schema information" cho các thẻ thuộc W3C XMLDSig vì Contract.xsd dùng processContents="lax"
            if (args.Severity == XmlSeverityType.Warning
                && rawMsg.Contains("http://www.w3.org/2000/09/xmldsig#", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            result.Errors.Add(new XmlValidationError
            {
                LineNumber = args.Exception?.LineNumber ?? 0,
                LinePosition = args.Exception?.LinePosition ?? 0,
                Severity = args.Severity.ToString(),
                RawMessage = rawMsg,
                Message = TranslateErrorToVietnamese(rawMsg)
            });
        };

        try
        {
            bool rootChecked = false;
            using var reader = XmlReader.Create(textReader, settings);
            while (reader.Read())
            {
                if (!rootChecked && reader.NodeType == XmlNodeType.Element)
                {
                    rootChecked = true;
                    if (!string.Equals(reader.LocalName, "Contract", StringComparison.Ordinal)
                        || !string.Equals(reader.NamespaceURI, TargetNamespace, StringComparison.Ordinal))
                    {
                        var lineInfo = reader as IXmlLineInfo;
                        result.Errors.Add(new XmlValidationError
                        {
                            LineNumber = lineInfo?.LineNumber ?? 1,
                            LinePosition = lineInfo?.LinePosition ?? 1,
                            Severity = "Error",
                            RawMessage = $"Invalid root element '{reader.LocalName}' with namespace '{reader.NamespaceURI}'.",
                            Message = $"Thẻ gốc không hợp lệ ('{reader.LocalName}', namespace '{reader.NamespaceURI}'). Yêu cầu thẻ gốc <Contract xmlns=\"{TargetNamespace}\">."
                        });
                    }
                }
            }

            if (!rootChecked && result.Errors.Count == 0)
            {
                result.Errors.Add(new XmlValidationError
                {
                    LineNumber = 1,
                    LinePosition = 1,
                    Severity = "Error",
                    RawMessage = "Root element is missing.",
                    Message = "Tài liệu XML không có thẻ gốc <Contract>."
                });
            }
        }
        catch (XmlException ex)
        {
            result.Errors.Add(new XmlValidationError
            {
                LineNumber = ex.LineNumber,
                LinePosition = ex.LinePosition,
                Severity = "Error",
                RawMessage = ex.Message,
                Message = $"Lỗi cú pháp XML không hợp lệ: {ex.Message}"
            });
        }
        catch (XmlSchemaException ex)
        {
            result.Errors.Add(new XmlValidationError
            {
                LineNumber = ex.LineNumber,
                LinePosition = ex.LinePosition,
                Severity = "Error",
                RawMessage = ex.Message,
                Message = $"Lỗi lược đồ XSD: {ex.Message}"
            });
        }

        return result;
    }

    private static string TranslateErrorToVietnamese(string rawMessage)
    {
        if (rawMessage.Contains("TaxCodeType", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains(":TaxCode'", StringComparison.OrdinalIgnoreCase))
        {
            return $"Mã số thuế / Số CCCD không hợp lệ (bắt buộc gồm 9, 10, 12 hoặc 13 chữ số). Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("EmailType", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains(":Email'", StringComparison.OrdinalIgnoreCase))
        {
            return $"Địa chỉ Email không đúng định dạng hợp lệ. Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("PositiveAmountType", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains(":TotalValue'", StringComparison.OrdinalIgnoreCase))
        {
            return $"Giá trị hợp đồng (TotalValue) không hợp lệ — bắt buộc phải lớn hơn 0 và tối đa 2 chữ số thập phân. Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("PhoneType", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains(":Phone'", StringComparison.OrdinalIgnoreCase))
        {
            return $"Số điện thoại không đúng định dạng hợp lệ (8-20 ký tự số/ký hiệu điện thoại). Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("CurrencyType", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains(":Currency'", StringComparison.OrdinalIgnoreCase))
        {
            return $"Đơn vị tiền tệ không hợp lệ (chỉ chấp nhận VND, USD hoặc EUR). Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("ContractStatusType", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains(":Status'", StringComparison.OrdinalIgnoreCase))
        {
            return $"Trạng thái hợp đồng không hợp lệ (chỉ chấp nhận Draft, Pending, PendingSign, PartiallySigned, Signed, Rejected hoặc Cancelled). Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("Parties", StringComparison.OrdinalIgnoreCase)
            && (rawMessage.Contains("SideA", StringComparison.OrdinalIgnoreCase)
                || rawMessage.Contains("SideB", StringComparison.OrdinalIgnoreCase)
                || rawMessage.Contains("incomplete content", StringComparison.OrdinalIgnoreCase)))
        {
            return $"Thiếu hoặc sai thứ tự thông tin các bên tham gia (bắt buộc đầy đủ cả SideA và SideB). Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("Clauses", StringComparison.OrdinalIgnoreCase)
            && (rawMessage.Contains("Clause", StringComparison.OrdinalIgnoreCase)
                || rawMessage.Contains("incomplete content", StringComparison.OrdinalIgnoreCase)))
        {
            return $"Danh sách điều khoản không hợp lệ (bắt buộc có ít nhất 1 thẻ <Clause> với thuộc tính order và đầy đủ Title, Content). Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("attribute 'order' is not declared", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains("required attribute 'order'", StringComparison.OrdinalIgnoreCase))
        {
            return $"Thẻ <Clause> bị thiếu thuộc tính bắt buộc 'order' (số thứ tự nguyên dương). Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("NonEmptySingleLineType", StringComparison.OrdinalIgnoreCase)
            || rawMessage.Contains("NonEmptyTextType", StringComparison.OrdinalIgnoreCase))
        {
            return $"Trường dữ liệu bắt buộc không được để trống hoặc chỉ chứa khoảng trắng. Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("Could not find schema information", StringComparison.OrdinalIgnoreCase))
        {
            return $"Không tìm thấy định nghĩa lược đồ cho thẻ này (kiểm tra lại namespace '{TargetNamespace}'). Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("has incomplete content", StringComparison.OrdinalIgnoreCase))
        {
            return $"Thiếu thẻ con bắt buộc theo cấu trúc Contract.xsd. Chi tiết: {rawMessage}";
        }

        if (rawMessage.Contains("has invalid child element", StringComparison.OrdinalIgnoreCase))
        {
            return $"Chứa thẻ con không hợp lệ hoặc sai thứ tự theo Contract.xsd. Chi tiết: {rawMessage}";
        }

        return $"Vi phạm ràng buộc Contract.xsd: {rawMessage}";
    }

    /// <summary>
    /// Kiểm tra ràng buộc logic ngày tháng bổ sung sau khi đạt chuẩn XSD:
    /// 1. EffectiveDate &gt;= CreatedDate (tính theo ngày tạo hợp đồng).
    /// 2. ExpirationDate &gt;= EffectiveDate (nếu có khai báo ngày hết hạn).
    /// </summary>
    private static void ValidateLogicalDateRules(string xmlContent, XmlValidationResult result)
    {
        try
        {
            var doc = XDocument.Parse(xmlContent, LoadOptions.SetLineInfo);
            XNamespace ns = TargetNamespace;
            var meta = doc.Root?.Element(ns + "Metadata");
            if (meta == null) return;

            var createdEl = meta.Element(ns + "CreatedAt");
            var effectiveEl = meta.Element(ns + "EffectiveDate");
            var expirationEl = meta.Element(ns + "ExpirationDate");

            if (createdEl != null && effectiveEl != null
                && DateTime.TryParse(createdEl.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var createdAt)
                && DateTime.TryParseExact(effectiveEl.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var effectiveDate))
            {
                // So sánh an toàn múi giờ: lấy ngày sớm hơn giữa UTC và Local để không lỗi lệch ngày lúc nửa đêm
                var createdMinDate = createdAt.ToUniversalTime().Date < createdAt.ToLocalTime().Date
                    ? createdAt.ToUniversalTime().Date
                    : createdAt.ToLocalTime().Date;

                if (effectiveDate.Date < createdMinDate)
                {
                    var lineInfo = (IXmlLineInfo)effectiveEl;
                    result.Errors.Add(new XmlValidationError
                    {
                        LineNumber = lineInfo.HasLineInfo() ? lineInfo.LineNumber : 0,
                        LinePosition = lineInfo.HasLineInfo() ? lineInfo.LinePosition : 0,
                        Severity = "Error",
                        RawMessage = $"EffectiveDate ({effectiveDate:yyyy-MM-dd}) must be >= CreatedAt ({createdMinDate:yyyy-MM-dd}).",
                        Message = $"Ngày hiệu lực ({effectiveDate:dd/MM/yyyy}) không được nhỏ hơn ngày tạo hợp đồng ({createdMinDate:dd/MM/yyyy})."
                    });
                }

                if (expirationEl != null
                    && !string.IsNullOrWhiteSpace(expirationEl.Value)
                    && DateTime.TryParseExact(expirationEl.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expirationDate)
                    && expirationDate.Date < effectiveDate.Date)
                {
                    var expLine = (IXmlLineInfo)expirationEl;
                    result.Errors.Add(new XmlValidationError
                    {
                        LineNumber = expLine.HasLineInfo() ? expLine.LineNumber : 0,
                        LinePosition = expLine.HasLineInfo() ? expLine.LinePosition : 0,
                        Severity = "Error",
                        RawMessage = $"ExpirationDate ({expirationDate:yyyy-MM-dd}) must be >= EffectiveDate ({effectiveDate:yyyy-MM-dd}).",
                        Message = $"Ngày hết hạn ({expirationDate:dd/MM/yyyy}) phải lớn hơn hoặc bằng ngày hiệu lực ({effectiveDate:dd/MM/yyyy})."
                    });
                }
            }
        }
        catch
        {
            // Bỏ qua nếu không phân tích được ngày (đã được XSD bắt trước đó)
        }
    }

    /// <summary>
    /// Kiểm tra ràng buộc logic chủ thể tham gia (Tổ chức vs Cá nhân):
    /// - Nếu partyType là "Organization" (hoặc bỏ trống theo định dạng cũ) thì bắt buộc có &lt;OrganizationName&gt;.
    /// - Nếu partyType là "Individual" (Cá nhân) thì không bắt buộc &lt;OrganizationName&gt; và &lt;Position&gt;.
    /// </summary>
    private static void ValidateLogicalPartyRules(string xmlContent, XmlValidationResult result)
    {
        try
        {
            var doc = XDocument.Parse(xmlContent, LoadOptions.SetLineInfo);
            XNamespace ns = TargetNamespace;
            var parties = doc.Root?.Element(ns + "Parties");
            if (parties == null) return;

            CheckParty(parties.Element(ns + "SideA"), "Bên A", ns, result);
            CheckParty(parties.Element(ns + "SideB"), "Bên B", ns, result);
        }
        catch
        {
            // Bỏ qua nếu XML lỗi cú pháp (đã được XSD bắt trước đó)
        }
    }

    private static void CheckParty(XElement? partyEl, string sideDisplay, XNamespace ns, XmlValidationResult result)
    {
        if (partyEl == null) return;

        var partyType = partyEl.Attribute("partyType")?.Value?.Trim();
        var isIndividual = string.Equals(partyType, "Individual", StringComparison.OrdinalIgnoreCase);

        if (!isIndividual)
        {
            var orgName = partyEl.Element(ns + "OrganizationName")?.Value;
            if (string.IsNullOrWhiteSpace(orgName))
            {
                var lineInfo = (IXmlLineInfo)partyEl;
                result.Errors.Add(new XmlValidationError
                {
                    LineNumber = lineInfo.HasLineInfo() ? lineInfo.LineNumber : 0,
                    LinePosition = lineInfo.HasLineInfo() ? lineInfo.LinePosition : 0,
                    Severity = "Error",
                    RawMessage = $"{partyEl.Name.LocalName} with partyType='Organization' requires non-empty <OrganizationName>.",
                    Message = $"{sideDisplay} (Tổ chức / Doanh nghiệp) bắt buộc phải nhập Tên tổ chức / doanh nghiệp (hoặc chuyển loại chủ thể sang Cá nhân)."
                });
            }
        }
    }
}
