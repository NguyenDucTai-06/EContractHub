using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using EContractHub.Data;
using EContractHub.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EContractHub.Controllers.Api;

[ApiController]
[Route("api/contracts")]
public class ContractApiController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly XmlContractService _contractService;
    private readonly XmlSignatureService _signatureService;
    private readonly XmlDiffService _diffService;

    public ContractApiController(
        AppDbContext dbContext,
        XmlContractService contractService,
        XmlSignatureService signatureService,
        XmlDiffService diffService)
    {
        _dbContext = dbContext;
        _contractService = contractService;
        _signatureService = signatureService;
        _diffService = diffService;
    }

    /// <summary>
    /// POST /api/contracts/{id}/sign: Ký số XML (W3C XMLDSig RSA-SHA256) cho user đang đăng nhập.
    /// </summary>
    [HttpPost("{id}/sign")]
    [Authorize]
    public async Task<IActionResult> SignContract(string id)
    {
        var userIdStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(userIdStr, out var userId))
        {
            return Unauthorized(new { success = false, message = "Không xác định được phiên đăng nhập." });
        }

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        var result = await _signatureService.SignContractAsync(id, userId, ip);

        if (!result.Success)
        {
            return BadRequest(new
            {
                success = false,
                message = result.Message,
                validationErrors = result.ValidationErrors.Select(e => e.ToString())
            });
        }

        var updatedStatus = await _dbContext.Contracts
            .AsNoTracking()
            .Where(c => c.ContractId == id)
            .Select(c => c.Status)
            .FirstOrDefaultAsync();

        return Ok(new
        {
            success = true,
            message = result.Message,
            contractStatus = updatedStatus,
            verification = result.Data
        });
    }

    /// <summary>
    /// GET /api/contracts/{id}/diff?v1=1&amp;v2=2: Trả về JSON kết quả so sánh 2 phiên bản XML qua XmlDiffService.
    /// </summary>
    [HttpGet("{id}/diff")]
    [Authorize]
    public async Task<IActionResult> DiffVersions(string id, [FromQuery] int v1 = 1, [FromQuery] int v2 = 2)
    {
        if (v1 < 1 || v2 < 1)
        {
            return BadRequest(new { success = false, message = "Số phiên bản v1 và v2 phải lớn hơn hoặc bằng 1." });
        }

        // Kiểm tra quyền truy cập hợp đồng theo chủ sở hữu
        var dbContract = await _dbContext.Contracts.AsNoTracking().FirstOrDefaultAsync(c => c.ContractId == id);
        if (dbContract == null)
        {
            return NotFound(new { success = false, message = $"Không tìm thấy hợp đồng '{id}'." });
        }

        var xmlVm = await _contractService.GetContractDetailAsync(id);
        var userId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : 0;
        var userRole = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var userEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

        if (!XmlContractService.CanUserAccessContract(dbContract, xmlVm, userId, userRole, userEmail))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                message = "Bạn không có quyền xem so sánh phiên bản của hợp đồng này."
            });
        }

        var versions = await _dbContext.ContractVersions
            .AsNoTracking()
            .Where(v => v.ContractId == id && (v.VersionNumber == v1 || v.VersionNumber == v2))
            .ToListAsync();

        var ver1 = versions.FirstOrDefault(v => v.VersionNumber == v1);
        var ver2 = versions.FirstOrDefault(v => v.VersionNumber == v2);

        if (ver1 == null || ver2 == null)
        {
            return NotFound(new
            {
                success = false,
                message = $"Không tìm thấy đủ 2 phiên bản v{v1} và v{v2} của hợp đồng '{id}'."
            });
        }

        try
        {
            var diff = _diffService.CompareXmlFiles(ver1.XmlFilePath, ver2.XmlFilePath);

            return Ok(new
            {
                success = true,
                contractId = diff.ContractId,
                oldVersion = diff.OldVersion,
                newVersion = diff.NewVersion,
                hasChanges = diff.HasChanges,
                summary = new
                {
                    added = diff.AddedCount,
                    modified = diff.ModifiedCount,
                    removed = diff.RemovedCount,
                    unchanged = diff.UnchangedCount
                },
                metadataDiffs = diff.MetadataDiffs.Select(d => new
                {
                    d.Section,
                    d.FieldName,
                    d.FieldLabel,
                    d.OldValue,
                    d.NewValue,
                    status = d.Status.ToString()
                }),
                sideADiffs = diff.SideADiffs.Select(d => new
                {
                    d.Section,
                    d.FieldName,
                    d.FieldLabel,
                    d.OldValue,
                    d.NewValue,
                    status = d.Status.ToString()
                }),
                sideBDiffs = diff.SideBDiffs.Select(d => new
                {
                    d.Section,
                    d.FieldName,
                    d.FieldLabel,
                    d.OldValue,
                    d.NewValue,
                    status = d.Status.ToString()
                }),
                clauseDiffs = diff.ClauseDiffs.Select(c => new
                {
                    c.ClauseId,
                    c.OldOrder,
                    c.NewOrder,
                    c.OldTitle,
                    c.NewTitle,
                    c.OldContent,
                    c.NewContent,
                    status = c.Status.ToString()
                })
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new { success = false, message = $"Không thể so sánh phiên bản: {ex.Message}" });
        }
    }

    /// <summary>
    /// GET /api/contracts/rss: Trả về nguồn cấp dữ liệu RSS 2.0 (application/xml) danh sách các hợp đồng mới ký / mới nhất.
    /// </summary>
    [HttpGet("rss")]
    [AllowAnonymous]
    [Produces("application/xml")]
    public async Task<IActionResult> GetRssFeed([FromQuery] bool onlySigned = false)
    {
        var query = _dbContext.Contracts.AsNoTracking();
        if (onlySigned)
        {
            query = query.Where(c => c.Status == "Signed");
        }

        // Ưu tiên hợp đồng mới ký lên đầu, sau đó tới các hợp đồng cập nhật gần nhất
        var contracts = await query
            .OrderByDescending(c => c.Status == "Signed")
            .ThenByDescending(c => c.SignedAt ?? c.UpdatedAt)
            .Take(30)
            .ToListAsync();

        var baseUrl = $"{Request.Scheme}://{Request.Host}";
        var nowRfc1123 = DateTime.UtcNow.ToString("R", CultureInfo.InvariantCulture);

        var items = contracts.Select(c =>
        {
            var detailUrl = $"{baseUrl}/Contract/Details/{Uri.EscapeDataString(c.ContractId)}";
            var pubDate = (c.SignedAt ?? c.UpdatedAt).ToUniversalTime().ToString("R", CultureInfo.InvariantCulture);
            var formattedValue = c.TotalValue.ToString("#,##0.##", CultureInfo.InvariantCulture);
            var statusVi = c.Status switch
            {
                "Signed" => "Đã ký số hợp lệ",
                "PartiallySigned" => "Đã ký 1 bên",
                "PendingSign" => "Đã gửi ký (khóa sửa)",
                "Pending" => "Chờ ký",
                "Rejected" => "Bị từ chối",
                "Draft" => "Bản nháp",
                "Tampered" => "Cảnh báo bị giả mạo",
                "Cancelled" => "Đã hủy",
                _ => c.Status
            };

            return new XElement("item",
                new XElement("title", $"[{c.ContractId}] {c.Title} (v{c.CurrentVersion})"),
                new XElement("link", detailUrl),
                new XElement("guid", new XAttribute("isPermaLink", "true"), detailUrl),
                new XElement("category", c.Status),
                new XElement("pubDate", pubDate),
                new XElement("description",
                    $"Mã hợp đồng: {c.ContractId} | Trạng thái: {statusVi} | Giá trị: {formattedValue} {c.Currency} | Phiên bản hiện tại: v{c.CurrentVersion}")
            );
        });

        var rssDoc = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement("rss",
                new XAttribute("version", "2.0"),
                new XElement("channel",
                    new XElement("title", "E-Contract Hub - Nguồn cấp RSS Hợp đồng Điện tử"),
                    new XElement("link", $"{baseUrl}/Contract"),
                    new XElement("description", "Danh sách các hợp đồng điện tử mới ký và cập nhật mới nhất trên hệ thống E-Contract Hub (XML-First & W3C XMLDSig)."),
                    new XElement("language", "vi-vn"),
                    new XElement("lastBuildDate", nowRfc1123),
                    items
                )
            )
        );

        var settings = new XmlWriterSettings
        {
            Indent = true,
            Encoding = new UTF8Encoding(false),
            OmitXmlDeclaration = false
        };

        using var ms = new MemoryStream();
        using (var writer = XmlWriter.Create(ms, settings))
        {
            rssDoc.Save(writer);
        }

        var xmlOutput = Encoding.UTF8.GetString(ms.ToArray());
        return Content(xmlOutput, "application/xml; charset=utf-8");
    }
}
