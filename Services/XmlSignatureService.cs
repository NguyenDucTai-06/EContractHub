using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using EContractHub.Data;
using EContractHub.Models.Entities;
using EContractHub.Models.ViewModels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EContractHub.Services;

/// <summary>
/// Service ký số và xác thực chữ ký điện tử chuẩn W3C XMLDSig (RSA-SHA256, PreserveWhitespace = true).
/// Hỗ trợ ký nối tiếp Bên A -&gt; Bên B mà không làm hỏng chữ ký trước đó, và tự động phát hiện chỉnh sửa trái phép (Tampered).
/// </summary>
public class XmlSignatureService
{
    private readonly AppDbContext _dbContext;
    private readonly XmlValidationService _validationService;
    private readonly KeyProtectionService _keyProtectionService;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<XmlSignatureService> _logger;

    public XmlSignatureService(
        AppDbContext dbContext,
        XmlValidationService validationService,
        KeyProtectionService keyProtectionService,
        IWebHostEnvironment env,
        ILogger<XmlSignatureService> logger)
    {
        _dbContext = dbContext;
        _validationService = validationService;
        _keyProtectionService = keyProtectionService;
        _env = env;
        _logger = logger;
    }

    /// <summary>
    /// Thực hiện ký số hợp đồng cho User đang đăng nhập (Bên A hoặc Bên B), lưu chữ ký vào thẻ &lt;Signatures&gt;,
    /// đồng bộ trạng thái vào SQL Server và ghi AuditLog.
    /// </summary>
    public async Task<ContractOperationResult<SignatureVerificationResult>> SignContractAsync(
        string contractId,
        int userId,
        string? ipAddress = null)
    {
        var contract = await _dbContext.Contracts
            .FirstOrDefaultAsync(c => c.ContractId == contractId);

        if (contract == null)
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail($"Không tìm thấy hợp đồng '{contractId}'.");
        }

        if (contract.Status is "Cancelled" or "Rejected")
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail(
                $"Không thể ký hợp đồng đang ở trạng thái '{contract.Status}'.");
        }

        var user = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.UserId == userId);

        if (user == null)
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail("Không tìm thấy tài khoản người ký.");
        }

        if (string.Equals(user.Role, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail(
                "Tài khoản Quản trị viên (Admin) không ký thay doanh nghiệp. Vui lòng đăng nhập bằng tài khoản của Bên A hoặc Bên B.");
        }

        if (string.IsNullOrWhiteSpace(user.PrivateKeyXml))
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail(
                "Tài khoản người ký chưa có khóa bí mật RSA (PrivateKeyXml).");
        }

        var fullPath = ResolveFullPath(contract.XmlFilePath);
        if (!File.Exists(fullPath))
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail(
                $"Không tìm thấy tệp XML hợp đồng tại đường dẫn: {contract.XmlFilePath}");
        }

        // Xác định động vai trò ký (Bên A hay Bên B) dựa trên Email khai báo trong tệp XML (Single Source of Truth)
        var (xmlSideAEmail, xmlSideBEmail) = ReadPartyEmailsFromXml(fullPath);
        bool isSideA = !string.IsNullOrWhiteSpace(xmlSideAEmail)
                       && string.Equals(xmlSideAEmail, user.Email, StringComparison.OrdinalIgnoreCase);
        bool isSideB = !string.IsNullOrWhiteSpace(xmlSideBEmail)
                       && string.Equals(xmlSideBEmail, user.Email, StringComparison.OrdinalIgnoreCase);

        if (isSideA && isSideB)
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail(
                "Email của bạn đang xuất hiện ở cả Bên A và Bên B trong cùng một hợp đồng — không được phép tự ký cho cả hai bên.");
        }

        if (!isSideA && !isSideB)
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail(
                $"Tài khoản của bạn ({user.Email}) không khớp với Email Bên A ({xmlSideAEmail ?? "-"}) hay Bên B ({xmlSideBEmail ?? "-"}) của hợp đồng này nên không có quyền ký số.");
        }

        var signingSide = isSideA ? "SideA" : "SideB";
        var signingSideVi = isSideA ? "Bên A" : "Bên B";

        // Kiểm tra hiện trạng chữ ký trước khi ký tiếp
        var preCheck = VerifyContractSignatures(fullPath);
        if (preCheck.IsTampered)
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail(
                "CẢNH BÁO: Hợp đồng đã bị chỉnh sửa trái phép (Tampered). Không thể tiếp tục ký số!");
        }

        if (signingSide == "SideA" && preCheck.IsSideASigned)
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail("Bên A đã ký số hợp đồng này trước đó.");
        }

        if (signingSide == "SideB" && preCheck.IsSideBSigned)
        {
            return ContractOperationResult<SignatureVerificationResult>.Fail("Bên B đã ký số hợp đồng này trước đó.");
        }

        var backupXml = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);

        try
        {
            // Giải mã PrivateKeyXml trong bộ nhớ bằng IDataProtector (không làm thay đổi dữ liệu mã hóa trong DB)
            var decryptedPrivateKeyXml = _keyProtectionService.Unprotect(user.PrivateKeyXml);
            var signingUserSnapshot = new User
            {
                UserId = user.UserId,
                Email = user.Email,
                FullName = user.FullName,
                OrganizationName = user.OrganizationName,
                Role = user.Role,
                PublicKeyXml = user.PublicKeyXml,
                PrivateKeyXml = decryptedPrivateKeyXml
            };

            // 1. Ký số nối tiếp bằng SignedXml (RSA-SHA256) và gắn vào <Signatures>
            SignXmlFileInternal(fullPath, signingUserSnapshot, signingSide);

            // 2. Xác nhận tệp sau khi ký vẫn tuân thủ lược đồ Contract.xsd
            var xsdCheck = _validationService.ValidateXmlFile(fullPath);
            if (!xsdCheck.IsValid)
            {
                await File.WriteAllTextAsync(fullPath, backupXml, new UTF8Encoding(false));
                return ContractOperationResult<SignatureVerificationResult>.Fail(
                    "Tệp XML sau khi gắn chữ ký số không hợp lệ theo Contract.xsd.",
                    xsdCheck.Errors);
            }

            // 3. Tự động Verify lại toàn bộ chữ ký (bao gồm cả chữ ký bên trước đó nếu có)
            var postVerify = VerifyContractSignatures(fullPath);
            if (postVerify.IsTampered)
            {
                await File.WriteAllTextAsync(fullPath, backupXml, new UTF8Encoding(false));
                return ContractOperationResult<SignatureVerificationResult>.Fail(
                    "Lỗi xác thực toàn vẹn sau khi ký số. Đã hoàn tác tệp XML.");
            }

            // 4. Đồng bộ trạng thái sang SQL Server (Contracts, ContractVersions, AuditLogs)
            var now = DateTime.UtcNow;
            var signedContent = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);
            var fileHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signedContent))).ToLowerInvariant();

            if (signingSide == "SideA")
            {
                contract.SideAUserId = user.UserId;
            }
            else if (signingSide == "SideB")
            {
                contract.SideBUserId = user.UserId;
            }

            contract.Status = postVerify.IsFullySigned ? "Signed" : "PartiallySigned";
            contract.UpdatedAt = now;
            if (postVerify.IsFullySigned)
            {
                contract.SignedAt = now;
            }

            var currentVersionEntity = await _dbContext.ContractVersions
                .FirstOrDefaultAsync(v => v.ContractId == contractId && v.VersionNumber == contract.CurrentVersion);
            if (currentVersionEntity != null)
            {
                currentVersionEntity.FileHashSha256 = fileHash;
            }

            _dbContext.AuditLogs.Add(new AuditLog
            {
                ContractId = contractId,
                UserId = user.UserId,
                Action = "Sign",
                Details = $"{signingSideVi} ({user.Email}) đã ký số hợp đồng {contractId} v{contract.CurrentVersion} bằng RSA-SHA256. Trạng thái hiện tại: {contract.Status}.",
                IpAddress = ipAddress,
                Timestamp = now
            });

            await _dbContext.SaveChangesAsync();

            _logger.LogInformation("Người dùng {Email} ({SigningSide}) đã ký số thành công hợp đồng {ContractId}.", user.Email, signingSide, contractId);
            return ContractOperationResult<SignatureVerificationResult>.Ok(
                postVerify,
                postVerify.IsFullySigned
                    ? $"Ký số thành công với tư cách {signingSideVi}. Hợp đồng đã hoàn tất đầy đủ chữ ký hợp lệ của cả 2 bên!"
                    : $"Ký số thành công với tư cách {signingSideVi}. Đang chờ bên còn lại ký xác nhận.");
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(fullPath, backupXml, new UTF8Encoding(false));
            _logger.LogError(ex, "Lỗi trong quá trình ký số hợp đồng {ContractId} bởi {Email}.", contractId, user.Email);
            return ContractOperationResult<SignatureVerificationResult>.Fail($"Lỗi khi ký số hợp đồng: {ex.Message}");
        }
    }

    /// <summary>
    /// Thực thi ký số trực tiếp lên một file XML bằng RSA-SHA256 (PreserveWhitespace = true).
    /// Tách thành phương thức tĩnh/nội bộ giúp tái sử dụng và kiểm thử độc lập dễ dàng.
    /// </summary>
    public static void SignXmlFileInternal(string fullXmlPath, User signer, string role)
    {
        var xmlDoc = new XmlDocument
        {
            PreserveWhitespace = true
        };
        xmlDoc.Load(fullXmlPath);

        var nsmgr = new XmlNamespaceManager(xmlDoc.NameTable);
        nsmgr.AddNamespace("c", XmlValidationService.TargetNamespace);

        var root = xmlDoc.DocumentElement
            ?? throw new InvalidOperationException("Tài liệu XML không có thẻ gốc <Contract>.");

        var signaturesNode = root.SelectSingleNode("c:Signatures", nsmgr) as XmlElement;
        if (signaturesNode == null)
        {
            signaturesNode = xmlDoc.CreateElement("Signatures", XmlValidationService.TargetNamespace);
            root.AppendChild(signaturesNode);
        }

        using var rsa = RSA.Create();
        rsa.FromXmlString(signer.PrivateKeyXml);

        var signatureId = $"Signature-{role}";
        var signerInfoObjectId = $"SignerInfo-{role}";
        var signedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        var signedXml = new SignedXml(xmlDoc)
        {
            SigningKey = rsa
        };

        // Thuật toán ký số RSA-SHA256 chuẩn W3C XMLDSig (dùng Exclusive C14N để không lệch namespace kế thừa khi nhúng vào <Contract>)
        if (signedXml.SignedInfo != null)
        {
            signedXml.SignedInfo.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
            signedXml.SignedInfo.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        }

        if (signedXml.Signature != null)
        {
            signedXml.Signature.Id = signatureId;
        }

        // Reference 1: Toàn bộ nội dung hợp đồng (Metadata, Parties, Clauses)
        // Dùng XmlDsigEnvelopedSignatureTransform + XmlDsigXPathTransform loại trừ <c:Signatures>
        // để việc Bên B thêm chữ ký sau KHÔNG làm thay đổi digest của chữ ký Bên A.
        var contractReference = new Reference
        {
            Uri = string.Empty,
            DigestMethod = SignedXml.XmlDsigSHA256Url
        };
        contractReference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        contractReference.AddTransform(CreateExcludeSignaturesXPathTransform());
        contractReference.AddTransform(new XmlDsigExcC14NTransform());
        signedXml.AddReference(contractReference);

        // Đính kèm thông tin người ký trong <ds:Object Id="SignerInfo-{role}"> và ký bảo vệ cả thông tin này
        var metaDoc = new XmlDocument();
        var signerInfoEl = metaDoc.CreateElement("SignerInfo", XmlValidationService.TargetNamespace);
        signerInfoEl.SetAttribute("Role", role);
        signerInfoEl.SetAttribute("Email", signer.Email);
        signerInfoEl.SetAttribute("FullName", signer.FullName);
        signerInfoEl.SetAttribute("OrganizationName", signer.OrganizationName ?? string.Empty);
        signerInfoEl.SetAttribute("SignedAt", signedAtUtc);
        metaDoc.AppendChild(signerInfoEl);

        var dataObject = new DataObject
        {
            Id = signerInfoObjectId,
            Data = metaDoc.ChildNodes
        };
        signedXml.AddObject(dataObject);

        // Reference 2: Bảo vệ chống sửa đổi thông tin người ký & thời điểm ký
        var signerInfoRef = new Reference
        {
            Uri = $"#{signerInfoObjectId}",
            DigestMethod = SignedXml.XmlDsigSHA256Url
        };
        signerInfoRef.AddTransform(new XmlDsigExcC14NTransform());
        signedXml.AddReference(signerInfoRef);

        // Đính kèm KeyInfo (KeyName + RSAKeyValue)
        var keyInfo = new KeyInfo();
        keyInfo.AddClause(new KeyInfoName($"{role}|{signer.Email}"));
        keyInfo.AddClause(new RSAKeyValue(rsa));
        signedXml.KeyInfo = keyInfo;

        // Tính toán chữ ký số XMLDSig
        signedXml.ComputeSignature();

        var xmlDigitalSignature = signedXml.GetXml();
        signaturesNode.AppendChild(xmlDoc.ImportNode(xmlDigitalSignature, deep: true));

        // Lưu lại tệp XML giữ nguyên khoảng trắng (không re-format để không phá vỡ chữ ký)
        using var writer = new XmlTextWriter(fullXmlPath, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        xmlDoc.Save(writer);
    }

    /// <summary>
    /// Tự động xác thực toàn bộ chữ ký số W3C XMLDSig bên trong tệp XML hợp đồng.
    /// Trả về danh sách các bên đã ký, trạng thái từng chữ ký và cờ IsTampered = true nếu nội dung bị sửa dù chỉ 1 ký tự.
    /// </summary>
    public SignatureVerificationResult VerifyContractSignatures(string xmlFilePath)
    {
        var fullPath = ResolveFullPath(xmlFilePath);
        var result = new SignatureVerificationResult();

        if (!File.Exists(fullPath))
        {
            result.SummaryMessage = $"Không tìm thấy tệp XML tại đường dẫn: {xmlFilePath}";
            return result;
        }

        XmlDocument xmlDoc;
        try
        {
            xmlDoc = new XmlDocument
            {
                PreserveWhitespace = true
            };
            xmlDoc.Load(fullPath);
        }
        catch (XmlException ex)
        {
            result.IsTampered = true;
            result.SummaryMessage = $"Tệp XML bị hỏng cấu trúc cú pháp: {ex.Message}";
            return result;
        }

        var signatureNodes = xmlDoc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
        if (signatureNodes.Count == 0)
        {
            result.SummaryMessage = "Hợp đồng chưa có chữ ký số nào.";
            return result;
        }

        var nsmgr = new XmlNamespaceManager(xmlDoc.NameTable);
        nsmgr.AddNamespace("c", XmlValidationService.TargetNamespace);
        nsmgr.AddNamespace("ds", SignedXml.XmlDsigNamespaceUrl);

        // Nạp bản đồ Email -> PublicKeyXml từ SQL Server (nếu có) để đối chiếu khóa công khai tin cậy
        Dictionary<string, string> trustedPublicKeys = LoadTrustedPublicKeys();

        foreach (XmlNode node in signatureNodes)
        {
            if (node is not XmlElement signatureElement)
            {
                continue;
            }

            var detail = ExtractSignerDetail(signatureElement, nsmgr);

            try
            {
                var signedXml = new SignedXml(xmlDoc);
                // Cho phép XmlDsigXPathTransform (dùng để loại trừ <Signatures> khi ký nối tiếp Bên A -> Bên B)
                signedXml.SafeCanonicalizationMethods.Add("http://www.w3.org/TR/1999/REC-xpath-19991116");
                signedXml.LoadXml(signatureElement);

                bool isSignatureValid;
                if (!string.IsNullOrWhiteSpace(detail.SignerEmail)
                    && trustedPublicKeys.TryGetValue(detail.SignerEmail.ToLowerInvariant(), out var dbPublicKeyXml)
                    && !string.IsNullOrWhiteSpace(dbPublicKeyXml))
                {
                    using var trustedRsa = RSA.Create();
                    trustedRsa.FromXmlString(dbPublicKeyXml);
                    isSignatureValid = signedXml.CheckSignature(trustedRsa);
                }
                else
                {
                    // Trường hợp file XML import từ đối tác ngoài chưa có tài khoản trong DB -> kiểm tra bằng RSAKeyValue nhúng trong KeyInfo
                    isSignatureValid = signedXml.CheckSignature();
                }

                detail.IsValid = isSignatureValid;
                detail.ValidationMessage = isSignatureValid
                    ? "Chữ ký số RSA-SHA256 hợp lệ, dữ liệu nguyên vẹn."
                    : "Chữ ký số KHÔNG HỢP LỆ — nội dung hợp đồng hoặc chữ ký đã bị chỉnh sửa trái phép!";

                if (!isSignatureValid)
                {
                    result.IsTampered = true;
                }
                else
                {
                    if (string.Equals(detail.SignerRole, "SideA", StringComparison.OrdinalIgnoreCase))
                    {
                        result.IsSideASigned = true;
                    }
                    else if (string.Equals(detail.SignerRole, "SideB", StringComparison.OrdinalIgnoreCase))
                    {
                        result.IsSideBSigned = true;
                    }
                }
            }
            catch (Exception ex)
            {
                detail.IsValid = false;
                detail.ValidationMessage = $"Lỗi xác thực chữ ký số: {ex.Message}";
                result.IsTampered = true;
            }

            result.Signatures.Add(detail);
        }

        if (result.IsTampered)
        {
            result.SummaryMessage = "CẢNH BÁO: Phát hiện hợp đồng đã bị sửa đổi trái phép sau khi ký (Tampered)!";
        }
        else if (result.IsFullySigned)
        {
            result.SummaryMessage = "Hợp đồng đã được cả Bên A và Bên B ký số hợp lệ chuẩn W3C XMLDSig.";
        }
        else
        {
            var signedParties = result.Signatures
                .Where(s => s.IsValid)
                .Select(s => s.SignerRole == "SideA" ? "Bên A" : (s.SignerRole == "SideB" ? "Bên B" : s.SignerRole))
                .Distinct();
            result.SummaryMessage = $"Chữ ký hiện có hợp lệ ({string.Join(", ", signedParties)}). Đang chờ bên còn lại ký xác nhận.";
        }

        return result;
    }

    /// <summary>
    /// Kiểm tra chữ ký khi mở hợp đồng; nếu phát hiện bị sửa trái phép (Tampered) thì tự động cập nhật
    /// Contracts.Status = "Tampered" và ghi AuditLog cảnh báo.
    /// </summary>
    public async Task<SignatureVerificationResult> VerifyAndSyncTamperStatusAsync(
        string contractId,
        int? viewerUserId = null,
        string? ipAddress = null)
    {
        var contract = await _dbContext.Contracts.FirstOrDefaultAsync(c => c.ContractId == contractId);
        if (contract == null)
        {
            return new SignatureVerificationResult
            {
                SummaryMessage = $"Không tìm thấy hợp đồng '{contractId}'."
            };
        }

        var result = VerifyContractSignatures(contract.XmlFilePath);

        if (result.IsTampered && contract.Status != "Tampered")
        {
            contract.Status = "Tampered";
            contract.UpdatedAt = DateTime.UtcNow;

            _dbContext.AuditLogs.Add(new AuditLog
            {
                ContractId = contractId,
                UserId = viewerUserId,
                Action = "VerifyFailed",
                Details = $"Phát hiện tệp XML {contract.XmlFilePath} bị chỉnh sửa trái phép (Tampered)! Chữ ký số W3C XMLDSig không còn hợp lệ.",
                IpAddress = ipAddress,
                Timestamp = DateTime.UtcNow
            });

            await _dbContext.SaveChangesAsync();
            _logger.LogWarning("CẢNH BÁO TAMPERED: Hợp đồng {ContractId} ({XmlFilePath}) đã bị sửa trái phép!", contractId, contract.XmlFilePath);
        }

        return result;
    }

    private static XmlDsigXPathTransform CreateExcludeSignaturesXPathTransform()
    {
        var xpathDoc = new XmlDocument();
        var wrapper = xpathDoc.CreateElement("Transform", SignedXml.XmlDsigNamespaceUrl);
        var xpathEl = xpathDoc.CreateElement("XPath", SignedXml.XmlDsigNamespaceUrl);
        xpathEl.SetAttribute("xmlns:c", XmlValidationService.TargetNamespace);
        xpathEl.InnerText = "not(ancestor-or-self::c:Signatures)";
        wrapper.AppendChild(xpathEl);
        xpathDoc.AppendChild(wrapper);

        var transform = new XmlDsigXPathTransform();
        transform.LoadInnerXml(wrapper.ChildNodes);
        return transform;
    }

    private static SignerSignatureDetail ExtractSignerDetail(XmlElement signatureElement, XmlNamespaceManager nsmgr)
    {
        var detail = new SignerSignatureDetail
        {
            SignatureId = signatureElement.GetAttribute("Id")
        };

        var signerInfoEl = signatureElement.SelectSingleNode("ds:Object/c:SignerInfo", nsmgr) as XmlElement;
        if (signerInfoEl != null)
        {
            detail.SignerRole = signerInfoEl.GetAttribute("Role");
            detail.SignerEmail = signerInfoEl.GetAttribute("Email");
            detail.SignerName = signerInfoEl.GetAttribute("FullName");
            detail.OrganizationName = signerInfoEl.GetAttribute("OrganizationName");
            if (DateTime.TryParse(
                signerInfoEl.GetAttribute("SignedAt"),
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var signedAt))
            {
                detail.SignedAt = signedAt;
            }
        }
        else
        {
            // Fallback đọc từ KeyName hoặc Signature/@Id nếu chữ ký đến từ nguồn ngoài
            var keyName = signatureElement.SelectSingleNode("ds:KeyInfo/ds:KeyName", nsmgr)?.InnerText;
            if (!string.IsNullOrWhiteSpace(keyName) && keyName.Contains('|'))
            {
                var parts = keyName.Split('|', 2);
                detail.SignerRole = parts[0];
                detail.SignerEmail = parts[1];
            }
            else if (detail.SignatureId.Contains("SideA", StringComparison.OrdinalIgnoreCase))
            {
                detail.SignerRole = "SideA";
            }
            else if (detail.SignatureId.Contains("SideB", StringComparison.OrdinalIgnoreCase))
            {
                detail.SignerRole = "SideB";
            }
        }

        return detail;
    }

    private Dictionary<string, string> LoadTrustedPublicKeys()
    {
        try
        {
            return _dbContext.Users
                .AsNoTracking()
                .Where(u => !string.IsNullOrEmpty(u.PublicKeyXml))
                .ToDictionary(
                    u => u.Email.ToLowerInvariant(),
                    u => u.PublicKeyXml,
                    StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể tải danh sách PublicKeyXml từ SQL Server; chuyển sang xác thực bằng KeyInfo nhúng.");
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static (string? SideAEmail, string? SideBEmail) ReadPartyEmailsFromXml(string fullXmlPath)
    {
        try
        {
            var doc = new XmlDocument();
            doc.Load(fullXmlPath);
            var nsmgr = new XmlNamespaceManager(doc.NameTable);
            nsmgr.AddNamespace("c", XmlValidationService.TargetNamespace);

            var sideA = doc.SelectSingleNode("/c:Contract/c:Parties/c:SideA/c:Email", nsmgr)?.InnerText?.Trim();
            var sideB = doc.SelectSingleNode("/c:Contract/c:Parties/c:SideB/c:Email", nsmgr)?.InnerText?.Trim();
            return (sideA, sideB);
        }
        catch
        {
            return (null, null);
        }
    }

    private string ResolveFullPath(string relativeOrFullPath)
    {
        if (Path.IsPathRooted(relativeOrFullPath))
        {
            return relativeOrFullPath;
        }

        var normalized = relativeOrFullPath.Replace('/', Path.DirectorySeparatorChar);
        return Path.Combine(_env.ContentRootPath, normalized);
    }
}
