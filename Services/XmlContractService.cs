using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Xsl;
using EContractHub.Data;
using EContractHub.Models.Entities;
using EContractHub.Models.ViewModels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EContractHub.Services;

/// <summary>
/// Service quản lý toàn bộ vòng đời Hợp đồng Điện tử theo kiến trúc XML-First:
/// Tạo mới, đọc từ XML, quản lý phiên bản (v1, v2, ...), tìm kiếm XPath (XmlNamespaceManager)
/// và đồng bộ 2 chiều DB &lt;-&gt; XML.
/// </summary>
public class XmlContractService
{
    public static readonly XNamespace ContractNs = XmlValidationService.TargetNamespace;
    public static readonly XNamespace XmlDsigNs = "http://www.w3.org/2000/09/xmldsig#";

    private const string UpperVietnamese =
        "ABCDEFGHIJKLMNOPQRSTUVWXYZÀÁÂÃÈÉÊÌÍÒÓÔÕÙÚĂĐĨŨƠƯẠẢẤẦẨẪẬẮẰẲẴẶẸẺẼẾỀỂỄỆỈỊỌỎỐỒỔỖỘỚỜỞỠỢỤỦỨỪỬỮỰỲỴÝỶỸ";
    private const string LowerVietnamese =
        "abcdefghijklmnopqrstuvwxyzàáâãèéêìíòóôõùúăđĩũơưạảấầẩẫậắằẳẵặẹẻẽếềểễệỉịọỏốồổỗộớờởỡợụủứừửữựỳỵýỷỹ";

    private static readonly Regex SafeContractIdRegex = new(@"^[A-Za-z0-9\-_]{3,50}$", RegexOptions.Compiled);

    private readonly AppDbContext _dbContext;
    private readonly XmlValidationService _validationService;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<XmlContractService> _logger;
    private readonly string _contractsFolderPath;
    private readonly string _xsltFilePath;

    public XmlContractService(
        AppDbContext dbContext,
        XmlValidationService validationService,
        IWebHostEnvironment env,
        ILogger<XmlContractService> logger)
    {
        _dbContext = dbContext;
        _validationService = validationService;
        _env = env;
        _logger = logger;
        _contractsFolderPath = Path.Combine(_env.ContentRootPath, "Storage", "Contracts");
        _xsltFilePath = Path.Combine(_env.ContentRootPath, "Storage", "Transforms", "Contract.xslt");
        Directory.CreateDirectory(_contractsFolderPath);
    }

    /// <summary>
    /// Tạo mới hợp đồng điện tử: dựng XDocument chuẩn namespace -&gt; Validate XSD -&gt; Lưu file {ContractId}-v1.xml
    /// -&gt; Ghi metadata vào SQL Server (Contracts, ContractVersions, AuditLogs).
    /// </summary>
    public async Task<ContractOperationResult<ContractViewModel>> CreateContractAsync(
        ContractViewModel model,
        int createdByUserId,
        string? ipAddress = null)
    {
        if (model == null)
        {
            return ContractOperationResult<ContractViewModel>.Fail("Dữ liệu hợp đồng không được để trống.");
        }

        // Chuẩn hóa hoặc tự sinh ContractId an toàn cho tên file
        var contractId = string.IsNullOrWhiteSpace(model.ContractId)
            ? GenerateContractId()
            : model.ContractId.Trim();

        if (!SafeContractIdRegex.IsMatch(contractId))
        {
            return ContractOperationResult<ContractViewModel>.Fail(
                "Mã hợp đồng chỉ được chứa chữ cái, chữ số, dấu gạch ngang (-) hoặc gạch dưới (_) với độ dài 3-50 ký tự.");
        }

        if (await _dbContext.Contracts.AnyAsync(c => c.ContractId == contractId))
        {
            return ContractOperationResult<ContractViewModel>.Fail($"Mã hợp đồng '{contractId}' đã tồn tại trong hệ thống.");
        }

        var now = DateTime.UtcNow;
        model.ContractId = contractId;
        model.CurrentVersion = 1;
        model.CreatedAt = now;
        model.Status = string.IsNullOrWhiteSpace(model.Status) ? "Draft" : model.Status.Trim();
        model.Currency = string.IsNullOrWhiteSpace(model.Currency) ? "VND" : model.Currency.Trim().ToUpperInvariant();
        NormalizeClauses(model.Clauses);

        // 1. Dựng XDocument chuẩn namespace http://econtracthub.vn/schema/v1
        var xDoc = BuildContractXDocument(model);
        var xmlString = SerializeXDocument(xDoc);

        // 2. BẮT BUỘC kiểm tra hợp lệ theo Storage/Schemas/Contract.xsd
        var validation = _validationService.ValidateXmlString(xmlString);
        if (!validation.IsValid)
        {
            return ContractOperationResult<ContractViewModel>.Fail(
                "Tài liệu XML hợp đồng không hợp lệ theo lược đồ Contract.xsd.",
                validation.Errors);
        }

        // 3. Lưu file {ContractId}-v1.xml vào Storage/Contracts/
        var (relativePath, fullPath) = GetVersionFilePath(contractId, 1);
        await File.WriteAllTextAsync(fullPath, xmlString, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var fileHash = ComputeSha256(xmlString);

        // Tự động liên kết tài khoản SideA/SideB theo Email nếu chưa truyền UserId
        var sideAUserId = model.SideAUserId ?? await FindUserIdByEmailAsync(model.SideA.Email);
        var sideBUserId = model.SideBUserId ?? await FindUserIdByEmailAsync(model.SideB.Email);

        // 4. Lưu metadata vào SQL Server (Contracts, ContractVersions, AuditLogs) trong transaction
        await using var transaction = await _dbContext.Database.BeginTransactionAsync();
        try
        {
            var contractEntity = new Contract
            {
                ContractId = contractId,
                Title = model.Title.Trim(),
                TotalValue = Math.Round(model.TotalValue, 2),
                Currency = model.Currency,
                Status = model.Status,
                CurrentVersion = 1,
                XmlFilePath = relativePath,
                CreatedByUserId = createdByUserId,
                SideAUserId = sideAUserId,
                SideBUserId = sideBUserId,
                CreatedAt = now,
                UpdatedAt = now,
                SignedAt = model.Status == "Signed" ? now : null
            };

            var versionEntity = new ContractVersion
            {
                ContractId = contractId,
                VersionNumber = 1,
                XmlFilePath = relativePath,
                FileHashSha256 = fileHash,
                ChangeSummary = string.IsNullOrWhiteSpace(model.ChangeSummary)
                    ? "Khởi tạo hợp đồng phiên bản đầu tiên (v1)."
                    : model.ChangeSummary.Trim(),
                CreatedByUserId = createdByUserId,
                CreatedAt = now
            };

            var auditLog = new AuditLog
            {
                ContractId = contractId,
                UserId = createdByUserId,
                Action = "Create",
                Details = $"Tạo mới hợp đồng '{contractEntity.Title}' ({contractId}), lưu tệp {relativePath}.",
                IpAddress = ipAddress,
                Timestamp = now
            };

            _dbContext.Contracts.Add(contractEntity);
            _dbContext.ContractVersions.Add(versionEntity);
            _dbContext.AuditLogs.Add(auditLog);

            await _dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            model.XmlFilePath = relativePath;
            model.SideAUserId = sideAUserId;
            model.SideBUserId = sideBUserId;
            model.RawXml = xmlString;

            _logger.LogInformation("Đã tạo hợp đồng {ContractId} v1 và lưu tại {XmlFilePath}.", contractId, relativePath);
            return ContractOperationResult<ContractViewModel>.Ok(model, $"Tạo hợp đồng {contractId} (v1) thành công.");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            TryDeleteFile(fullPath);
            _logger.LogError(ex, "Lỗi khi lưu metadata hợp đồng {ContractId} vào SQL Server.", contractId);
            return ContractOperationResult<ContractViewModel>.Fail($"Không thể lưu hợp đồng vào cơ sở dữ liệu: {ex.Message}");
        }
    }

    /// <summary>
    /// Đọc chi tiết hợp đồng trực tiếp từ file XML (Single Source of Truth) lên ContractViewModel.
    /// Hỗ trợ đọc phiên bản hiện tại hoặc một phiên bản lịch sử cụ thể.
    /// </summary>
    public async Task<ContractViewModel?> GetContractDetailAsync(string contractId, int? version = null)
    {
        if (string.IsNullOrWhiteSpace(contractId))
        {
            return null;
        }

        var contract = await _dbContext.Contracts
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.ContractId == contractId);

        if (contract == null)
        {
            return null;
        }

        string relativePath;
        if (version.HasValue)
        {
            var ver = await _dbContext.ContractVersions
                .AsNoTracking()
                .FirstOrDefaultAsync(v => v.ContractId == contractId && v.VersionNumber == version.Value);

            if (ver == null)
            {
                return null;
            }
            relativePath = ver.XmlFilePath;
        }
        else
        {
            relativePath = contract.XmlFilePath;
        }

        var fullPath = ResolveFullPath(relativePath);
        if (!File.Exists(fullPath))
        {
            _logger.LogWarning("Không tìm thấy tệp XML tại {FullPath} cho hợp đồng {ContractId}.", fullPath, contractId);
            return null;
        }

        var rawXml = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);
        var xDoc = XDocument.Parse(rawXml, LoadOptions.PreserveWhitespace);

        var vm = MapXDocumentToViewModel(xDoc, relativePath, rawXml);
        vm.SideAUserId = contract.SideAUserId;
        vm.SideBUserId = contract.SideBUserId;
        return vm;
    }

    /// <summary>
    /// Chỉnh sửa hợp đồng / điều khoản và tạo thành phiên bản mới (v2, v3...).
    /// File phiên bản cũ được giữ nguyên để phục vụ so sánh (Diff) và kiểm toán.
    /// </summary>
    public async Task<ContractOperationResult<ContractViewModel>> UpdateContractAsync(
        string contractId,
        ContractViewModel model,
        int updatedByUserId,
        string? changeSummary = null,
        string? ipAddress = null)
    {
        var contract = await _dbContext.Contracts.FirstOrDefaultAsync(c => c.ContractId == contractId);
        if (contract == null)
        {
            return ContractOperationResult<ContractViewModel>.Fail($"Không tìm thấy hợp đồng '{contractId}'.");
        }

        if (contract.Status is "PendingSign" or "PartiallySigned" or "Signed" or "Cancelled" or "Rejected" or "Tampered")
        {
            return ContractOperationResult<ContractViewModel>.Fail(
                $"Hợp đồng đang ở trạng thái '{contract.Status}' (đã gửi ký hoặc đã khóa), không thể chỉnh sửa trực tiếp. Chỉ có thể sửa khi hợp đồng ở trạng thái Nháp (Draft).");
        }

        var newVersion = contract.CurrentVersion + 1;
        var now = DateTime.UtcNow;

        model.ContractId = contract.ContractId;
        model.CreatedAt = contract.CreatedAt;
        model.CurrentVersion = newVersion;
        model.Currency = string.IsNullOrWhiteSpace(model.Currency) ? contract.Currency : model.Currency.Trim().ToUpperInvariant();
        // Khi nội dung hợp đồng thay đổi tạo phiên bản mới, chữ ký cũ không còn hiệu lực nên chuyển trạng thái về Draft nếu đang PartiallySigned
        model.Status = string.IsNullOrWhiteSpace(model.Status) || model.Status == "PartiallySigned"
            ? "Draft"
            : model.Status.Trim();
        NormalizeClauses(model.Clauses);

        // 1. Dựng XDocument phiên bản mới
        var xDoc = BuildContractXDocument(model);
        var xmlString = SerializeXDocument(xDoc);

        // 2. BẮT BUỘC kiểm tra hợp lệ theo Contract.xsd
        var validation = _validationService.ValidateXmlString(xmlString);
        if (!validation.IsValid)
        {
            return ContractOperationResult<ContractViewModel>.Fail(
                $"Phiên bản v{newVersion} không hợp lệ theo lược đồ Contract.xsd.",
                validation.Errors);
        }

        // 3. Lưu file mới {ContractId}-v{newVersion}.xml
        var (relativePath, fullPath) = GetVersionFilePath(contractId, newVersion);
        await File.WriteAllTextAsync(fullPath, xmlString, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var fileHash = ComputeSha256(xmlString);

        var sideAUserId = model.SideAUserId ?? await FindUserIdByEmailAsync(model.SideA.Email) ?? contract.SideAUserId;
        var sideBUserId = model.SideBUserId ?? await FindUserIdByEmailAsync(model.SideB.Email) ?? contract.SideBUserId;
        var summary = !string.IsNullOrWhiteSpace(changeSummary)
            ? changeSummary.Trim()
            : (!string.IsNullOrWhiteSpace(model.ChangeSummary)
                ? model.ChangeSummary.Trim()
                : $"Cập nhật nội dung hợp đồng lên phiên bản v{newVersion}.");

        // 4. Cập nhật SQL Server trong transaction
        await using var transaction = await _dbContext.Database.BeginTransactionAsync();
        try
        {
            contract.Title = model.Title.Trim();
            contract.TotalValue = Math.Round(model.TotalValue, 2);
            contract.Currency = model.Currency;
            contract.Status = model.Status;
            contract.CurrentVersion = newVersion;
            contract.XmlFilePath = relativePath;
            contract.SideAUserId = sideAUserId;
            contract.SideBUserId = sideBUserId;
            contract.UpdatedAt = now;

            var versionEntity = new ContractVersion
            {
                ContractId = contractId,
                VersionNumber = newVersion,
                XmlFilePath = relativePath,
                FileHashSha256 = fileHash,
                ChangeSummary = summary,
                CreatedByUserId = updatedByUserId,
                CreatedAt = now
            };

            var auditLog = new AuditLog
            {
                ContractId = contractId,
                UserId = updatedByUserId,
                Action = "UpdateVersion",
                Details = $"Cập nhật hợp đồng {contractId} lên phiên bản v{newVersion}: {summary}",
                IpAddress = ipAddress,
                Timestamp = now
            };

            _dbContext.ContractVersions.Add(versionEntity);
            _dbContext.AuditLogs.Add(auditLog);

            await _dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            model.XmlFilePath = relativePath;
            model.SideAUserId = sideAUserId;
            model.SideBUserId = sideBUserId;
            model.RawXml = xmlString;

            _logger.LogInformation("Đã cập nhật hợp đồng {ContractId} lên phiên bản v{Version}.", contractId, newVersion);
            return ContractOperationResult<ContractViewModel>.Ok(model, $"Đã lưu phiên bản v{newVersion} thành công.");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            TryDeleteFile(fullPath);
            _logger.LogError(ex, "Lỗi khi cập nhật phiên bản v{Version} cho hợp đồng {ContractId}.", newVersion, contractId);
            return ContractOperationResult<ContractViewModel>.Fail($"Không thể cập nhật cơ sở dữ liệu: {ex.Message}");
        }
    }

    /// <summary>
    /// Thêm mới một điều khoản &lt;Clause&gt; vào hợp đồng và phát hành phiên bản mới (v2, v3...).
    /// </summary>
    public async Task<ContractOperationResult<ContractViewModel>> AddClauseAsync(
        string contractId,
        ClauseViewModel newClause,
        int userId,
        string? ipAddress = null)
    {
        var current = await GetContractDetailAsync(contractId);
        if (current == null)
        {
            return ContractOperationResult<ContractViewModel>.Fail($"Không tìm thấy hợp đồng '{contractId}'.");
        }

        current.Clauses.Add(newClause);
        return await UpdateContractAsync(
            contractId,
            current,
            userId,
            $"Thêm điều khoản mới: {newClause.Title}",
            ipAddress);
    }

    /// <summary>
    /// Chỉnh sửa một điều khoản &lt;Clause&gt; theo thứ tự (order) hoặc id và phát hành phiên bản mới.
    /// </summary>
    public async Task<ContractOperationResult<ContractViewModel>> UpdateClauseAsync(
        string contractId,
        int clauseOrder,
        ClauseViewModel updatedClause,
        int userId,
        string? ipAddress = null)
    {
        var current = await GetContractDetailAsync(contractId);
        if (current == null)
        {
            return ContractOperationResult<ContractViewModel>.Fail($"Không tìm thấy hợp đồng '{contractId}'.");
        }

        var target = current.Clauses.FirstOrDefault(c => c.Order == clauseOrder);
        if (target == null)
        {
            return ContractOperationResult<ContractViewModel>.Fail($"Không tìm thấy điều khoản thứ {clauseOrder}.");
        }

        target.Title = updatedClause.Title;
        target.Content = updatedClause.Content;
        if (!string.IsNullOrWhiteSpace(updatedClause.Id))
        {
            target.Id = updatedClause.Id;
        }

        return await UpdateContractAsync(
            contractId,
            current,
            userId,
            $"Chỉnh sửa điều khoản số {clauseOrder}: {target.Title}",
            ipAddress);
    }

    /// <summary>
    /// Xóa một điều khoản &lt;Clause&gt; khỏi hợp đồng và phát hành phiên bản mới (bắt buộc còn ít nhất 1 điều khoản theo XSD).
    /// </summary>
    public async Task<ContractOperationResult<ContractViewModel>> RemoveClauseAsync(
        string contractId,
        int clauseOrder,
        int userId,
        string? ipAddress = null)
    {
        var current = await GetContractDetailAsync(contractId);
        if (current == null)
        {
            return ContractOperationResult<ContractViewModel>.Fail($"Không tìm thấy hợp đồng '{contractId}'.");
        }

        var target = current.Clauses.FirstOrDefault(c => c.Order == clauseOrder);
        if (target == null)
        {
            return ContractOperationResult<ContractViewModel>.Fail($"Không tìm thấy điều khoản thứ {clauseOrder}.");
        }

        var removedTitle = target.Title;
        current.Clauses.Remove(target);

        return await UpdateContractAsync(
            contractId,
            current,
            userId,
            $"Xóa điều khoản số {clauseOrder}: {removedTitle}",
            ipAddress);
    }

    /// <summary>
    /// Tìm kiếm nâng cao bằng XPath (bắt buộc dùng XmlNamespaceManager) trực tiếp trên các tệp XML hợp đồng.
    /// Hỗ trợ lọc theo Mã số thuế (SideA/SideB), giá trị hợp đồng &gt;= X, trạng thái và từ khóa trong thẻ &lt;Clause&gt;.
    /// </summary>
    public async Task<List<ContractViewModel>> SearchContractsByXPathAsync(ContractSearchFilter filter)
    {
        filter ??= new ContractSearchFilter();

        var contracts = await _dbContext.Contracts
            .AsNoTracking()
            .OrderByDescending(c => c.UpdatedAt)
            .ToListAsync();

        var xpath = BuildSearchXPath(filter);
        var results = new List<ContractViewModel>();

        foreach (var contract in contracts)
        {
            var fullPath = ResolveFullPath(contract.XmlFilePath);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            try
            {
                var xmlDoc = new XmlDocument { PreserveWhitespace = true };
                xmlDoc.Load(fullPath);

                // Bắt buộc dùng XmlNamespaceManager gắn prefix "c" cho http://econtracthub.vn/schema/v1
                var nsmgr = new XmlNamespaceManager(xmlDoc.NameTable);
                nsmgr.AddNamespace("c", XmlValidationService.TargetNamespace);
                nsmgr.AddNamespace("ds", XmlDsigNs.NamespaceName);

                var matchedNode = xmlDoc.SelectSingleNode(xpath, nsmgr);
                if (matchedNode != null)
                {
                    var rawXml = xmlDoc.OuterXml;
                    var xDoc = XDocument.Parse(rawXml, LoadOptions.PreserveWhitespace);
                    var vm = MapXDocumentToViewModel(xDoc, contract.XmlFilePath, rawXml);
                    vm.SideAUserId = contract.SideAUserId;
                    vm.SideBUserId = contract.SideBUserId;
                    // Đồng bộ trạng thái Tampered từ DB nếu có
                    if (contract.Status == "Tampered")
                    {
                        vm.Status = "Tampered";
                    }
                    results.Add(vm);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Bỏ qua tệp XML lỗi khi tìm kiếm XPath: {XmlFilePath}", contract.XmlFilePath);
            }
        }

        return results;
    }

    /// <summary>
    /// Đồng bộ chiều 1 (DB -&gt; XML): Xuất toàn bộ danh sách metadata hợp đồng từ SQL Server ra 1 file XML tổng hợp để tải về.
    /// </summary>
    public async Task<XmlExportResult> ExportDbToXmlAsync(int? requestedByUserId = null, string? ipAddress = null)
    {
        var contracts = await _dbContext.Contracts
            .AsNoTracking()
            .Include(c => c.CreatedByUser)
            .Include(c => c.SideAUser)
            .Include(c => c.SideBUser)
            .Include(c => c.Versions)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();

        var exportedAt = DateTime.UtcNow;

        var exportDoc = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement(ContractNs + "EContractHubExport",
                new XAttribute("exportedAt", exportedAt.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
                new XAttribute("totalContracts", contracts.Count),
                new XElement(ContractNs + "Contracts",
                    contracts.Select(c =>
                        new XElement(ContractNs + "ContractMetadata",
                            new XElement(ContractNs + "ContractId", c.ContractId),
                            new XElement(ContractNs + "Title", c.Title),
                            new XElement(ContractNs + "TotalValue", c.TotalValue.ToString("0.00", CultureInfo.InvariantCulture)),
                            new XElement(ContractNs + "Currency", c.Currency),
                            new XElement(ContractNs + "Status", c.Status),
                            new XElement(ContractNs + "CurrentVersion", c.CurrentVersion),
                            new XElement(ContractNs + "XmlFilePath", c.XmlFilePath),
                            new XElement(ContractNs + "CreatedByEmail", c.CreatedByUser?.Email ?? string.Empty),
                            new XElement(ContractNs + "SideAEmail", c.SideAUser?.Email ?? string.Empty),
                            new XElement(ContractNs + "SideBEmail", c.SideBUser?.Email ?? string.Empty),
                            new XElement(ContractNs + "CreatedAt", c.CreatedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
                            new XElement(ContractNs + "UpdatedAt", c.UpdatedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
                            c.SignedAt.HasValue
                                ? new XElement(ContractNs + "SignedAt", c.SignedAt.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
                                : null,
                            new XElement(ContractNs + "Versions",
                                c.Versions
                                    .OrderBy(v => v.VersionNumber)
                                    .Select(v => new XElement(ContractNs + "Version",
                                        new XAttribute("number", v.VersionNumber),
                                        new XElement(ContractNs + "XmlFilePath", v.XmlFilePath),
                                        !string.IsNullOrWhiteSpace(v.FileHashSha256)
                                            ? new XElement(ContractNs + "FileHashSha256", v.FileHashSha256)
                                            : null,
                                        !string.IsNullOrWhiteSpace(v.ChangeSummary)
                                            ? new XElement(ContractNs + "ChangeSummary", v.ChangeSummary)
                                            : null,
                                        new XElement(ContractNs + "CreatedAt", v.CreatedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
                                    ))
                            )
                        )
                    )
                )
            )
        );

        var xmlString = SerializeXDocument(exportDoc);
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(xmlString);
        var fileName = $"EContractHub-DB-Export-{exportedAt:yyyyMMdd-HHmmss}.xml";

        _dbContext.AuditLogs.Add(new AuditLog
        {
            ContractId = null,
            UserId = requestedByUserId,
            Action = "ExportDbToXml",
            Details = $"Xuất metadata {contracts.Count} hợp đồng từ SQL Server ra tệp {fileName}.",
            IpAddress = ipAddress,
            Timestamp = exportedAt
        });
        await _dbContext.SaveChangesAsync();

        return new XmlExportResult
        {
            FileBytes = bytes,
            FileName = fileName,
            ContentType = "application/xml",
            TotalContracts = contracts.Count
        };
    }

    /// <summary>
    /// Đồng bộ chiều 2 (XML -&gt; DB): Nhận file XML hợp đồng upload từ ngoài -&gt; Validate bắt buộc theo Contract.xsd
    /// -&gt; Nếu hợp lệ thì lưu nguyên vẹn vào Storage/Contracts/ và cập nhật hoặc thêm mới vào SQL Server.
    /// </summary>
    public async Task<ContractOperationResult<ContractViewModel>> ImportXmlToDbAsync(
        Stream xmlStream,
        int userId,
        string? ipAddress = null)
    {
        if (xmlStream == null || !xmlStream.CanRead)
        {
            return ContractOperationResult<ContractViewModel>.Fail("Tệp XML tải lên không hợp lệ hoặc không thể đọc.");
        }

        if (xmlStream.CanSeek)
        {
            xmlStream.Position = 0;
        }

        string xmlContent;
        using (var reader = new StreamReader(xmlStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true))
        {
            xmlContent = await reader.ReadToEndAsync();
        }

        // 1. BẮT BUỘC kiểm tra hợp lệ theo Storage/Schemas/Contract.xsd
        var validation = _validationService.ValidateXmlString(xmlContent);
        if (!validation.IsValid)
        {
            return ContractOperationResult<ContractViewModel>.Fail(
                "Tệp XML tải lên không hợp lệ theo lược đồ Contract.xsd. Từ chối đồng bộ vào hệ thống.",
                validation.Errors);
        }

        // 2. Phân tích nội dung XML (giữ nguyên PreserveWhitespace để không làm hỏng chữ ký XMLDSig nếu có)
        var xDoc = XDocument.Parse(xmlContent, LoadOptions.PreserveWhitespace);
        var parsedVm = MapXDocumentToViewModel(xDoc, string.Empty, xmlContent);

        var contractId = parsedVm.ContractId.Trim();
        if (!SafeContractIdRegex.IsMatch(contractId))
        {
            return ContractOperationResult<ContractViewModel>.Fail(
                $"Mã hợp đồng '{contractId}' trong tệp XML chứa ký tự không an toàn (chỉ cho phép chữ, số, '-', '_', độ dài 3-50).");
        }

        var versionNumber = parsedVm.CurrentVersion >= 1 ? parsedVm.CurrentVersion : 1;
        var (relativePath, fullPath) = GetVersionFilePath(contractId, versionNumber);

        // Lưu nguyên vẹn nội dung XML vào Storage/Contracts/
        var existedOnDisk = File.Exists(fullPath);
        string? previousDiskContent = existedOnDisk ? await File.ReadAllTextAsync(fullPath, Encoding.UTF8) : null;

        await File.WriteAllTextAsync(fullPath, xmlContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var fileHash = ComputeSha256(xmlContent);

        var sideAUserId = await FindUserIdByEmailAsync(parsedVm.SideA.Email);
        var sideBUserId = await FindUserIdByEmailAsync(parsedVm.SideB.Email);
        var now = DateTime.UtcNow;

        // 3. Cập nhật hoặc thêm mới vào SQL Server trong transaction
        await using var transaction = await _dbContext.Database.BeginTransactionAsync();
        try
        {
            var existingContract = await _dbContext.Contracts
                .Include(c => c.Versions)
                .FirstOrDefaultAsync(c => c.ContractId == contractId);

            bool isUpdate = existingContract != null;

            if (existingContract == null)
            {
                existingContract = new Contract
                {
                    ContractId = contractId,
                    Title = parsedVm.Title.Trim(),
                    TotalValue = Math.Round(parsedVm.TotalValue, 2),
                    Currency = parsedVm.Currency,
                    Status = parsedVm.Status,
                    CurrentVersion = versionNumber,
                    XmlFilePath = relativePath,
                    CreatedByUserId = userId,
                    SideAUserId = sideAUserId,
                    SideBUserId = sideBUserId,
                    CreatedAt = parsedVm.CreatedAt == default ? now : parsedVm.CreatedAt.ToUniversalTime(),
                    UpdatedAt = now,
                    SignedAt = parsedVm.Status == "Signed" ? now : null
                };

                _dbContext.Contracts.Add(existingContract);
            }
            else
            {
                existingContract.Title = parsedVm.Title.Trim();
                existingContract.TotalValue = Math.Round(parsedVm.TotalValue, 2);
                existingContract.Currency = parsedVm.Currency;
                existingContract.Status = parsedVm.Status;
                if (versionNumber >= existingContract.CurrentVersion)
                {
                    existingContract.CurrentVersion = versionNumber;
                    existingContract.XmlFilePath = relativePath;
                }
                existingContract.SideAUserId = sideAUserId ?? existingContract.SideAUserId;
                existingContract.SideBUserId = sideBUserId ?? existingContract.SideBUserId;
                existingContract.UpdatedAt = now;
                if (parsedVm.Status == "Signed" && !existingContract.SignedAt.HasValue)
                {
                    existingContract.SignedAt = now;
                }
            }

            var existingVersion = await _dbContext.ContractVersions
                .FirstOrDefaultAsync(v => v.ContractId == contractId && v.VersionNumber == versionNumber);

            if (existingVersion == null)
            {
                _dbContext.ContractVersions.Add(new ContractVersion
                {
                    ContractId = contractId,
                    VersionNumber = versionNumber,
                    XmlFilePath = relativePath,
                    FileHashSha256 = fileHash,
                    ChangeSummary = $"Import đồng bộ từ tệp XML ngoài (v{versionNumber}).",
                    CreatedByUserId = userId,
                    CreatedAt = now
                });
            }
            else
            {
                existingVersion.XmlFilePath = relativePath;
                existingVersion.FileHashSha256 = fileHash;
                existingVersion.ChangeSummary = $"Cập nhật ghi đè qua Import XML ngoài (v{versionNumber}).";
            }

            _dbContext.AuditLogs.Add(new AuditLog
            {
                ContractId = contractId,
                UserId = userId,
                Action = "ImportXmlToDb",
                Details = isUpdate
                    ? $"Đồng bộ cập nhật hợp đồng {contractId} (v{versionNumber}) từ tệp XML ngoài."
                    : $"Đồng bộ thêm mới hợp đồng {contractId} (v{versionNumber}) từ tệp XML ngoài.",
                IpAddress = ipAddress,
                Timestamp = now
            });

            await _dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            parsedVm.XmlFilePath = relativePath;
            parsedVm.SideAUserId = existingContract.SideAUserId;
            parsedVm.SideBUserId = existingContract.SideBUserId;

            var msg = isUpdate
                ? $"Đã đồng bộ cập nhật hợp đồng {contractId} (v{versionNumber}) từ XML vào SQL Server."
                : $"Đã đồng bộ thêm mới hợp đồng {contractId} (v{versionNumber}) từ XML vào SQL Server.";

            _logger.LogInformation("{Message}", msg);
            return ContractOperationResult<ContractViewModel>.Ok(parsedVm, msg);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();

            // Khôi phục lại file trên đĩa nếu DB lỗi
            if (existedOnDisk && previousDiskContent != null)
            {
                await File.WriteAllTextAsync(fullPath, previousDiskContent, new UTF8Encoding(false));
            }
            else
            {
                TryDeleteFile(fullPath);
            }

            _logger.LogError(ex, "Lỗi khi đồng bộ Import XML cho hợp đồng {ContractId}.", contractId);
            return ContractOperationResult<ContractViewModel>.Fail($"Không thể đồng bộ dữ liệu XML vào SQL Server: {ex.Message}");
        }
    }

    /// <summary>
    /// Gửi hợp đồng đi ký (Draft -&gt; PendingSign): khóa cứng không cho phép chỉnh sửa nội dung cho tới khi hoàn tất ký hoặc bị từ chối trả về Draft.
    /// </summary>
    public async Task<ContractOperationResult<bool>> SendForSignatureAsync(
        string contractId,
        int userId,
        string? ipAddress = null)
    {
        var contract = await _dbContext.Contracts.FirstOrDefaultAsync(c => c.ContractId == contractId);
        if (contract == null)
        {
            return ContractOperationResult<bool>.Fail($"Không tìm thấy hợp đồng '{contractId}'.");
        }

        if (contract.Status is not ("Draft" or "Pending"))
        {
            return ContractOperationResult<bool>.Fail(
                $"Chỉ hợp đồng ở trạng thái Nháp (Draft) mới có thể gửi đi ký (hiện tại: '{contract.Status}').");
        }

        var fullPath = ResolveFullPath(contract.XmlFilePath);
        string? updatedHash = null;

        if (File.Exists(fullPath))
        {
            var rawXml = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);
            var xDoc = XDocument.Parse(rawXml, LoadOptions.PreserveWhitespace);
            var hasSignatures = xDoc.Root?
                .Element(ContractNs + "Signatures")?
                .Elements(XmlDsigNs + "Signature")
                .Any() == true;

            if (!hasSignatures)
            {
                var statusEl = xDoc.Root?.Element(ContractNs + "Metadata")?.Element(ContractNs + "Status");
                if (statusEl != null)
                {
                    statusEl.Value = "PendingSign";
                    var updatedXml = SerializeXDocument(xDoc);
                    var validation = _validationService.ValidateXmlString(updatedXml);
                    if (!validation.IsValid)
                    {
                        return ContractOperationResult<bool>.Fail(
                            "Tệp XML hợp đồng không hợp lệ theo Contract.xsd khi chuyển trạng thái gửi ký.",
                            validation.Errors);
                    }

                    await File.WriteAllTextAsync(fullPath, updatedXml, new UTF8Encoding(false));
                    updatedHash = ComputeSha256(updatedXml);
                }
            }
        }

        var now = DateTime.UtcNow;
        contract.Status = "PendingSign";
        contract.UpdatedAt = now;

        if (!string.IsNullOrWhiteSpace(updatedHash))
        {
            var curVer = await _dbContext.ContractVersions
                .FirstOrDefaultAsync(v => v.ContractId == contractId && v.VersionNumber == contract.CurrentVersion);
            if (curVer != null)
            {
                curVer.FileHashSha256 = updatedHash;
            }
        }

        _dbContext.AuditLogs.Add(new AuditLog
        {
            ContractId = contractId,
            UserId = userId,
            Action = "SendForSignature",
            Details = $"Đã gửi hợp đồng {contractId} (v{contract.CurrentVersion}) đi ký (PendingSign) và khóa chỉnh sửa nội dung.",
            IpAddress = ipAddress,
            Timestamp = now
        });

        await _dbContext.SaveChangesAsync();
        return ContractOperationResult<bool>.Ok(true, $"Đã gửi hợp đồng {contractId} đi ký (PendingSign) và khóa chỉnh sửa nội dung.");
    }

    /// <summary>
    /// Bên B (hoặc bên chưa ký) từ chối ký / yêu cầu chỉnh sửa kèm lý do bắt buộc.
    /// Mặc định returnToDraft = true: ghi rõ lý do vào AuditLogs và tự động chuyển trạng thái về Draft để Bên A chỉnh sửa tạo phiên bản mới (v2, v3...).
    /// Nếu returnToDraft = false: chuyển sang trạng thái Rejected (từ chối hẳn).
    /// </summary>
    public async Task<ContractOperationResult<bool>> RejectContractAsync(
        string contractId,
        int userId,
        string reason,
        bool returnToDraft = true,
        string? ipAddress = null)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return ContractOperationResult<bool>.Fail("Vui lòng nhập lý do từ chối hoặc yêu cầu chỉnh sửa.");
        }

        var contract = await _dbContext.Contracts.FirstOrDefaultAsync(c => c.ContractId == contractId);
        if (contract == null)
        {
            return ContractOperationResult<bool>.Fail($"Không tìm thấy hợp đồng '{contractId}'.");
        }

        if (contract.Status is not ("PendingSign" or "Pending" or "PartiallySigned"))
        {
            return ContractOperationResult<bool>.Fail(
                $"Chỉ có thể từ chối / yêu cầu chỉnh sửa hợp đồng đang chờ ký (trạng thái hiện tại: '{contract.Status}').");
        }

        var targetStatus = returnToDraft ? "Draft" : "Rejected";
        var fullPath = ResolveFullPath(contract.XmlFilePath);
        string? updatedHash = null;

        if (File.Exists(fullPath))
        {
            var rawXml = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);
            var xDoc = XDocument.Parse(rawXml, LoadOptions.PreserveWhitespace);
            var hasSignatures = xDoc.Root?
                .Element(ContractNs + "Signatures")?
                .Elements(XmlDsigNs + "Signature")
                .Any() == true;

            // Chỉ sửa XML nếu chưa có chữ ký số; nếu đã có 1 chữ ký (PartiallySigned) thì giữ nguyên file cũ làm chứng cứ,
            // khi Bên A sửa sẽ tự tạo phiên bản mới sạch chữ ký (v2, v3...)
            if (!hasSignatures)
            {
                var statusEl = xDoc.Root?.Element(ContractNs + "Metadata")?.Element(ContractNs + "Status");
                if (statusEl != null)
                {
                    statusEl.Value = targetStatus;
                    var updatedXml = SerializeXDocument(xDoc);
                    var validation = _validationService.ValidateXmlString(updatedXml);
                    if (validation.IsValid)
                    {
                        await File.WriteAllTextAsync(fullPath, updatedXml, new UTF8Encoding(false));
                        updatedHash = ComputeSha256(updatedXml);
                    }
                }
            }
        }

        var now = DateTime.UtcNow;
        contract.Status = targetStatus;
        contract.UpdatedAt = now;

        if (!string.IsNullOrWhiteSpace(updatedHash))
        {
            var curVer = await _dbContext.ContractVersions
                .FirstOrDefaultAsync(v => v.ContractId == contractId && v.VersionNumber == contract.CurrentVersion);
            if (curVer != null)
            {
                curVer.FileHashSha256 = updatedHash;
            }
        }

        var cleanReason = reason.Trim();
        var actionLabel = returnToDraft
            ? $"Yêu cầu chỉnh sửa (trả về Draft để tạo phiên bản mới): {cleanReason}"
            : $"Từ chối hẳn hợp đồng (Rejected): {cleanReason}";

        _dbContext.AuditLogs.Add(new AuditLog
        {
            ContractId = contractId,
            UserId = userId,
            Action = "Reject",
            Details = actionLabel,
            IpAddress = ipAddress,
            Timestamp = now
        });

        await _dbContext.SaveChangesAsync();

        var successMsg = returnToDraft
            ? $"Đã ghi nhận yêu cầu chỉnh sửa và chuyển hợp đồng {contractId} về Bản nháp (Draft) để Bên A chỉnh sửa tạo phiên bản mới."
            : $"Đã từ chối hợp đồng {contractId} (Rejected) và lưu lý do vào Nhật ký kiểm toán.";

        return ContractOperationResult<bool>.Ok(true, successMsg);
    }

    /// <summary>
    /// Hủy hợp đồng (Draft / Pending / PartiallySigned). Không cho hủy hợp đồng đã Signed hoàn tất.
    /// Nếu chưa có chữ ký số nào thì cập nhật cả &lt;Metadata&gt;&lt;Status&gt;Cancelled&lt;/Status&gt;&lt;/Metadata&gt; trong XML;
    /// nếu đã có chữ ký 1 bên thì giữ nguyên file XML để bảo toàn chứng cứ chữ ký số và cập nhật Status = Cancelled trong DB.
    /// </summary>
    public async Task<ContractOperationResult<bool>> CancelContractAsync(
        string contractId,
        int cancelledByUserId,
        string? reason = null,
        string? ipAddress = null)
    {
        var contract = await _dbContext.Contracts.FirstOrDefaultAsync(c => c.ContractId == contractId);
        if (contract == null)
        {
            return ContractOperationResult<bool>.Fail($"Không tìm thấy hợp đồng '{contractId}'.");
        }

        if (contract.Status == "Signed")
        {
            return ContractOperationResult<bool>.Fail("Không thể hủy hợp đồng đã được cả 2 bên ký số hoàn tất.");
        }

        if (contract.Status == "Cancelled")
        {
            return ContractOperationResult<bool>.Fail("Hợp đồng này đã ở trạng thái hủy trước đó.");
        }

        var fullPath = ResolveFullPath(contract.XmlFilePath);
        string? updatedHash = null;

        if (File.Exists(fullPath))
        {
            var rawXml = await File.ReadAllTextAsync(fullPath, Encoding.UTF8);
            var xDoc = XDocument.Parse(rawXml, LoadOptions.PreserveWhitespace);
            var hasSignatures = xDoc.Root?
                .Element(ContractNs + "Signatures")?
                .Elements(XmlDsigNs + "Signature")
                .Any() == true;

            // Chỉ sửa Status trong XML khi chưa có chữ ký nào (tránh phá vỡ chữ ký 1 bên đã ký)
            if (!hasSignatures)
            {
                var statusEl = xDoc.Root?.Element(ContractNs + "Metadata")?.Element(ContractNs + "Status");
                if (statusEl != null)
                {
                    statusEl.Value = "Cancelled";
                    var updatedXml = SerializeXDocument(xDoc);
                    var validation = _validationService.ValidateXmlString(updatedXml);
                    if (validation.IsValid)
                    {
                        await File.WriteAllTextAsync(fullPath, updatedXml, new UTF8Encoding(false));
                        updatedHash = ComputeSha256(updatedXml);
                    }
                }
            }
        }

        var now = DateTime.UtcNow;
        contract.Status = "Cancelled";
        contract.UpdatedAt = now;

        if (!string.IsNullOrWhiteSpace(updatedHash))
        {
            var curVer = await _dbContext.ContractVersions
                .FirstOrDefaultAsync(v => v.ContractId == contractId && v.VersionNumber == contract.CurrentVersion);
            if (curVer != null)
            {
                curVer.FileHashSha256 = updatedHash;
            }
        }

        var reasonNote = string.IsNullOrWhiteSpace(reason) ? "Không nêu lý do." : reason.Trim();
        _dbContext.AuditLogs.Add(new AuditLog
        {
            ContractId = contractId,
            UserId = cancelledByUserId,
            Action = "Cancel",
            Details = $"Đã hủy hợp đồng {contractId} (v{contract.CurrentVersion}). Lý do: {reasonNote}",
            IpAddress = ipAddress,
            Timestamp = now
        });

        await _dbContext.SaveChangesAsync();
        return ContractOperationResult<bool>.Ok(true, $"Đã chuyển hợp đồng {contractId} sang trạng thái Đã hủy (Cancelled).");
    }

    /// <summary>
    /// Phân tích chuỗi XML thành ContractViewModel (dùng cho công cụ kiểm chứng độc lập không ghi DB).
    /// </summary>
    public static ContractViewModel? TryParseContractSummary(string xmlContent)
    {
        try
        {
            var xDoc = XDocument.Parse(xmlContent, LoadOptions.PreserveWhitespace);
            return MapXDocumentToViewModel(xDoc, string.Empty, xmlContent);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Kiểm tra quyền truy cập hợp đồng theo chủ sở hữu: Admin thấy tất cả; SideA/SideB chỉ thấy hợp đồng mình tạo
    /// hoặc khớp SideAUserId/SideBUserId hoặc khớp Email của Bên A / Bên B trong tệp XML.
    /// </summary>
    public static bool CanUserAccessContract(
        Contract dbContract,
        ContractViewModel? xmlVm,
        int userId,
        string userRole,
        string userEmail)
    {
        if (string.Equals(userRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (dbContract.CreatedByUserId == userId
            || dbContract.SideAUserId == userId
            || dbContract.SideBUserId == userId)
        {
            return true;
        }

        if (xmlVm != null && !string.IsNullOrWhiteSpace(userEmail))
        {
            if (string.Equals(xmlVm.SideA.Email?.Trim(), userEmail.Trim(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(xmlVm.SideB.Email?.Trim(), userEmail.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Xóa hợp đồng đồng bộ cả SQL Server (Contracts, ContractVersions) lẫn toàn bộ tệp XML các phiên bản trong Storage/Contracts/.
    /// Giữ nguyên lịch sử AuditLogs cũ (SetNull) và ghi thêm nhật ký hành động Delete.
    /// </summary>
    public async Task<ContractOperationResult<bool>> DeleteContractAsync(
        string contractId,
        int deletedByUserId,
        string? ipAddress = null)
    {
        if (string.IsNullOrWhiteSpace(contractId))
        {
            return ContractOperationResult<bool>.Fail("Mã hợp đồng không hợp lệ.");
        }

        var contract = await _dbContext.Contracts
            .Include(c => c.Versions)
            .FirstOrDefaultAsync(c => c.ContractId == contractId);

        if (contract == null)
        {
            return ContractOperationResult<bool>.Fail($"Không tìm thấy hợp đồng '{contractId}'.");
        }

        var title = contract.Title;
        var xmlPathsToDelete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(contract.XmlFilePath))
        {
            xmlPathsToDelete.Add(ResolveFullPath(contract.XmlFilePath));
        }

        foreach (var ver in contract.Versions)
        {
            if (!string.IsNullOrWhiteSpace(ver.XmlFilePath))
            {
                xmlPathsToDelete.Add(ResolveFullPath(ver.XmlFilePath));
            }
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync();
        try
        {
            // Xóa Contract (ContractVersions tự xóa theo Cascade; AuditLogs cũ tự chuyển ContractId = NULL theo SetNull)
            _dbContext.Contracts.Remove(contract);

            // Ghi nhật ký kiểm toán hành động xóa
            _dbContext.AuditLogs.Add(new AuditLog
            {
                ContractId = null,
                UserId = deletedByUserId,
                Action = "Delete",
                Details = $"Admin đã xóa vĩnh viễn hợp đồng '{title}' ({contractId}) cùng {xmlPathsToDelete.Count} tệp XML phiên bản.",
                IpAddress = ipAddress,
                Timestamp = DateTime.UtcNow
            });

            await _dbContext.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Lỗi khi xóa hợp đồng {ContractId} khỏi SQL Server.", contractId);
            return ContractOperationResult<bool>.Fail($"Không thể xóa hợp đồng khỏi cơ sở dữ liệu: {ex.Message}");
        }

        // Xóa toàn bộ tệp XML các phiên bản trên đĩa sau khi DB commit thành công
        int deletedFiles = 0;
        foreach (var fullPath in xmlPathsToDelete)
        {
            if (File.Exists(fullPath))
            {
                TryDeleteFile(fullPath);
                deletedFiles++;
            }
        }

        _logger.LogInformation("Admin (UserId={UserId}) đã xóa hợp đồng {ContractId} và {FileCount} tệp XML.", deletedByUserId, contractId, deletedFiles);
        return ContractOperationResult<bool>.Ok(true, $"Đã xóa vĩnh viễn hợp đồng {contractId} cùng {deletedFiles} tệp XML liên quan.");
    }

    /// <summary>
    /// Biến đổi tệp XML hợp đồng thành trang HTML chuẩn khổ giấy A4 bằng XslCompiledTransform (Storage/Transforms/Contract.xslt).
    /// Truyền tham số IsTampered qua XsltArgumentList để hiển thị dấu mộc xanh hoặc cảnh báo đỏ giả mạo.
    /// </summary>
    public string RenderContractHtml(string xmlFilePath, bool isTampered)
    {
        var fullXmlPath = ResolveFullPath(xmlFilePath);
        if (!File.Exists(fullXmlPath))
        {
            throw new FileNotFoundException($"Không tìm thấy tệp XML hợp đồng tại: {xmlFilePath}", fullXmlPath);
        }

        if (!File.Exists(_xsltFilePath))
        {
            throw new FileNotFoundException($"Không tìm thấy tệp biến đổi XSLT tại: {_xsltFilePath}", _xsltFilePath);
        }

        var transform = new XslCompiledTransform();
        transform.Load(_xsltFilePath);

        var xsltArgs = new XsltArgumentList();
        xsltArgs.AddParam("IsTampered", string.Empty, isTampered ? "true" : "false");

        var readerSettings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        };

        using var xmlReader = XmlReader.Create(fullXmlPath, readerSettings);
        using var stringWriter = new StringWriter();
        using var htmlWriter = XmlWriter.Create(stringWriter, transform.OutputSettings);
        transform.Transform(xmlReader, xsltArgs, htmlWriter);

        return stringWriter.ToString();
    }

    /// <summary>
    /// Xây dựng biểu thức XPath dùng prefix 'c' (được đăng ký trong XmlNamespaceManager).
    /// </summary>
    public static string BuildSearchXPath(ContractSearchFilter filter)
    {
        filter ??= new ContractSearchFilter();
        var conditions = new List<string>();

        if (!string.IsNullOrWhiteSpace(filter.TaxCode))
        {
            var taxLiteral = EscapeXPathLiteral(filter.TaxCode.Trim());
            conditions.Add(
                $"(contains(c:Parties/c:SideA/c:TaxCode, {taxLiteral}) or contains(c:Parties/c:SideB/c:TaxCode, {taxLiteral}))");
        }

        if (filter.MinTotalValue.HasValue)
        {
            var valueStr = filter.MinTotalValue.Value.ToString(CultureInfo.InvariantCulture);
            conditions.Add($"number(c:Metadata/c:TotalValue) >= {valueStr}");
        }

        if (filter.MaxTotalValue.HasValue)
        {
            var maxStr = filter.MaxTotalValue.Value.ToString(CultureInfo.InvariantCulture);
            conditions.Add($"number(c:Metadata/c:TotalValue) <= {maxStr}");
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var statusLiteral = EscapeXPathLiteral(filter.Status.Trim());
            conditions.Add($"c:Metadata/c:Status = {statusLiteral}");
        }

        if (!string.IsNullOrWhiteSpace(filter.ClauseKeyword))
        {
            var lowerKeyword = filter.ClauseKeyword.Trim().ToLower(CultureInfo.GetCultureInfo("vi-VN"));
            var keywordLiteral = EscapeXPathLiteral(lowerKeyword);
            var upperLit = EscapeXPathLiteral(UpperVietnamese);
            var lowerLit = EscapeXPathLiteral(LowerVietnamese);

            conditions.Add(
                $"c:Clauses/c:Clause[" +
                $"contains(translate(c:Title, {upperLit}, {lowerLit}), {keywordLiteral}) or " +
                $"contains(translate(c:Content, {upperLit}, {lowerLit}), {keywordLiteral})]");
        }

        return conditions.Count == 0
            ? "/c:Contract"
            : $"/c:Contract[{string.Join(" and ", conditions)}]";
    }

    private static string EscapeXPathLiteral(string value)
    {
        if (!value.Contains('\''))
        {
            return $"'{value}'";
        }

        if (!value.Contains('"'))
        {
            return $"\"{value}\"";
        }

        var parts = value.Split('\'');
        var sb = new StringBuilder("concat(");
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", \"'\", ");
            }
            sb.Append('\'').Append(parts[i]).Append('\'');
        }
        sb.Append(')');
        return sb.ToString();
    }

    private static XDocument BuildContractXDocument(ContractViewModel model)
    {
        var metadataElements = new List<object>
        {
            new XElement(ContractNs + "ContractId", model.ContractId.Trim()),
            new XElement(ContractNs + "Title", model.Title.Trim())
        };

        if (!string.IsNullOrWhiteSpace(model.ContractType))
        {
            metadataElements.Add(new XElement(ContractNs + "ContractType", model.ContractType.Trim()));
        }

        metadataElements.Add(new XElement(ContractNs + "CreatedAt",
            model.CreatedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
        metadataElements.Add(new XElement(ContractNs + "EffectiveDate",
            model.EffectiveDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));

        if (model.ExpirationDate.HasValue)
        {
            metadataElements.Add(new XElement(ContractNs + "ExpirationDate",
                model.ExpirationDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        metadataElements.Add(new XElement(ContractNs + "TotalValue",
            Math.Round(model.TotalValue, 2).ToString("0.00", CultureInfo.InvariantCulture)));
        metadataElements.Add(new XElement(ContractNs + "Currency", model.Currency));
        metadataElements.Add(new XElement(ContractNs + "Status", model.Status));
        metadataElements.Add(new XElement(ContractNs + "CurrentVersion", model.CurrentVersion));

        var clauseElements = model.Clauses
            .OrderBy(c => c.Order)
            .Select(c => new XElement(ContractNs + "Clause",
                new XAttribute("order", c.Order),
                !string.IsNullOrWhiteSpace(c.Id) ? new XAttribute("id", c.Id.Trim()) : null,
                new XElement(ContractNs + "Title", c.Title.Trim()),
                new XElement(ContractNs + "Content", c.Content.Trim())));

        return new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement(ContractNs + "Contract",
                new XElement(ContractNs + "Metadata", metadataElements),
                new XElement(ContractNs + "Parties",
                    BuildPartyElement("SideA", model.SideA),
                    BuildPartyElement("SideB", model.SideB)),
                new XElement(ContractNs + "Clauses", clauseElements),
                new XElement(ContractNs + "Signatures")
            )
        );
    }

    private static XElement BuildPartyElement(string elementName, PartyViewModel party)
    {
        var partyType = party.IsIndividual ? "Individual" : "Organization";
        var items = new List<object>
        {
            new XAttribute("partyType", partyType)
        };

        if (!string.IsNullOrWhiteSpace(party.RoleLabel))
        {
            items.Add(new XAttribute("roleLabel", party.RoleLabel.Trim()));
        }

        if (!party.IsIndividual && !string.IsNullOrWhiteSpace(party.OrganizationName))
        {
            items.Add(new XElement(ContractNs + "OrganizationName", party.OrganizationName.Trim()));
        }

        items.Add(new XElement(ContractNs + "TaxCode", party.TaxCode?.Trim() ?? string.Empty));
        items.Add(new XElement(ContractNs + "Representative", party.Representative?.Trim() ?? string.Empty));

        if (!party.IsIndividual && !string.IsNullOrWhiteSpace(party.Position))
        {
            items.Add(new XElement(ContractNs + "Position", party.Position.Trim()));
        }

        items.Add(new XElement(ContractNs + "Address", party.Address?.Trim() ?? string.Empty));
        items.Add(new XElement(ContractNs + "Email", party.Email?.Trim() ?? string.Empty));

        if (!string.IsNullOrWhiteSpace(party.Phone))
        {
            items.Add(new XElement(ContractNs + "Phone", party.Phone.Trim()));
        }

        return new XElement(ContractNs + elementName, items);
    }

    private static ContractViewModel MapXDocumentToViewModel(XDocument xDoc, string relativePath, string rawXml)
    {
        var root = xDoc.Root ?? throw new InvalidOperationException("Tệp XML không có phần tử gốc <Contract>.");
        var metadata = root.Element(ContractNs + "Metadata");
        var parties = root.Element(ContractNs + "Parties");
        var clauses = root.Element(ContractNs + "Clauses");
        var signatures = root.Element(ContractNs + "Signatures");

        var vm = new ContractViewModel
        {
            ContractId = metadata?.Element(ContractNs + "ContractId")?.Value ?? string.Empty,
            Title = metadata?.Element(ContractNs + "Title")?.Value ?? string.Empty,
            ContractType = metadata?.Element(ContractNs + "ContractType")?.Value,
            CreatedAt = ParseDateTime(metadata?.Element(ContractNs + "CreatedAt")?.Value),
            EffectiveDate = ParseDate(metadata?.Element(ContractNs + "EffectiveDate")?.Value),
            ExpirationDate = ParseNullableDate(metadata?.Element(ContractNs + "ExpirationDate")?.Value),
            TotalValue = ParseDecimal(metadata?.Element(ContractNs + "TotalValue")?.Value),
            Currency = metadata?.Element(ContractNs + "Currency")?.Value ?? "VND",
            Status = metadata?.Element(ContractNs + "Status")?.Value ?? "Draft",
            CurrentVersion = ParseInt(metadata?.Element(ContractNs + "CurrentVersion")?.Value, 1),
            XmlFilePath = relativePath,
            SideA = MapPartyElement(parties?.Element(ContractNs + "SideA")),
            SideB = MapPartyElement(parties?.Element(ContractNs + "SideB")),
            RawXml = rawXml
        };

        if (clauses != null)
        {
            int fallbackOrder = 1;
            foreach (var clauseEl in clauses.Elements(ContractNs + "Clause"))
            {
                var order = ParseInt(clauseEl.Attribute("order")?.Value, fallbackOrder);
                vm.Clauses.Add(new ClauseViewModel
                {
                    Order = order,
                    Id = clauseEl.Attribute("id")?.Value ?? $"C{order}",
                    Title = clauseEl.Element(ContractNs + "Title")?.Value ?? string.Empty,
                    Content = clauseEl.Element(ContractNs + "Content")?.Value ?? string.Empty
                });
                fallbackOrder++;
            }

            vm.Clauses = vm.Clauses.OrderBy(c => c.Order).ToList();
        }

        if (signatures != null)
        {
            var sigElements = signatures.Elements(XmlDsigNs + "Signature").ToList();
            vm.SignatureCount = sigElements.Count;
            vm.SignatureIds = sigElements
                .Select((s, idx) => s.Attribute("Id")?.Value ?? $"Signature-{idx + 1}")
                .ToList();
        }

        return vm;
    }

    private static PartyViewModel MapPartyElement(XElement? partyEl)
    {
        if (partyEl == null)
        {
            return new PartyViewModel();
        }

        var rawPartyType = partyEl.Attribute("partyType")?.Value?.Trim();
        var partyType = string.Equals(rawPartyType, "Individual", StringComparison.OrdinalIgnoreCase)
            ? "Individual"
            : "Organization";

        return new PartyViewModel
        {
            PartyType = partyType,
            RoleLabel = partyEl.Attribute("roleLabel")?.Value?.Trim(),
            OrganizationName = partyEl.Element(ContractNs + "OrganizationName")?.Value ?? string.Empty,
            TaxCode = partyEl.Element(ContractNs + "TaxCode")?.Value ?? string.Empty,
            Representative = partyEl.Element(ContractNs + "Representative")?.Value ?? string.Empty,
            Position = partyEl.Element(ContractNs + "Position")?.Value,
            Address = partyEl.Element(ContractNs + "Address")?.Value ?? string.Empty,
            Email = partyEl.Element(ContractNs + "Email")?.Value ?? string.Empty,
            Phone = partyEl.Element(ContractNs + "Phone")?.Value
        };
    }

    private static void NormalizeClauses(List<ClauseViewModel> clauses)
    {
        if (clauses == null)
        {
            return;
        }

        for (int i = 0; i < clauses.Count; i++)
        {
            clauses[i].Order = i + 1;
            if (string.IsNullOrWhiteSpace(clauses[i].Id))
            {
                clauses[i].Id = $"C{i + 1}";
            }
        }
    }

    private static string SerializeXDocument(XDocument document)
    {
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            OmitXmlDeclaration = false
        };

        using var ms = new MemoryStream();
        using (var writer = XmlWriter.Create(ms, settings))
        {
            document.Save(writer);
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private (string RelativePath, string FullPath) GetVersionFilePath(string contractId, int version)
    {
        var fileName = $"{contractId}-v{version}.xml";
        var relativePath = $"Storage/Contracts/{fileName}";
        var fullPath = Path.Combine(_contractsFolderPath, fileName);
        return (relativePath, fullPath);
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

    private async Task<int?> FindUserIdByEmailAsync(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        return await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Email.ToLower() == normalizedEmail)
            .Select(u => (int?)u.UserId)
            .FirstOrDefaultAsync();
    }

    private static string GenerateContractId()
    {
        var randomHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(2));
        return $"HD-{DateTime.UtcNow:yyyyMMdd}-{randomHex}";
    }

    private static string ComputeSha256(string content)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private static void TryDeleteFile(string fullPath)
    {
        try
        {
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }
        catch
        {
            // Bỏ qua nếu không thể xóa tệp tạm khi rollback
        }
    }

    private static DateTime ParseDateTime(string? value)
    {
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
            ? dt
            : DateTime.UtcNow;
    }

    private static DateTime ParseDate(string? value)
    {
        return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : DateTime.Today;
    }

    private static DateTime? ParseNullableDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;
    }

    private static decimal ParseDecimal(string? value)
    {
        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var dec)
            ? dec
            : 0m;
    }

    private static int ParseInt(string? value, int fallback)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num)
            ? num
            : fallback;
    }
}
