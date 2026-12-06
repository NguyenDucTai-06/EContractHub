using System.Security.Claims;
using System.Text;
using EContractHub.Data;
using EContractHub.Models.ViewModels;
using EContractHub.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EContractHub.Controllers;

[Authorize]
public class ContractController : Controller
{
    private readonly AppDbContext _dbContext;
    private readonly XmlContractService _contractService;
    private readonly XmlSignatureService _signatureService;
    private readonly XmlValidationService _validationService;
    private readonly IWebHostEnvironment _env;

    public ContractController(
        AppDbContext dbContext,
        XmlContractService contractService,
        XmlSignatureService signatureService,
        XmlValidationService validationService,
        IWebHostEnvironment env)
    {
        _dbContext = dbContext;
        _contractService = contractService;
        _signatureService = signatureService;
        _validationService = validationService;
        _env = env;
    }

    /// <summary>
    /// Dashboard thống kê + Tìm kiếm nâng cao bằng XPath (XmlNamespaceManager).
    /// Tự động lọc theo quyền chủ sở hữu: Admin thấy toàn bộ; SideA/SideB chỉ thấy hợp đồng liên quan đến mình.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] ContractSearchFilter filter)
    {
        filter ??= new ContractSearchFilter();

        var currentUserId = GetCurrentUserId();
        var currentRole = GetCurrentUserRole();
        var currentEmail = GetCurrentUserEmail();

        var dbContracts = await _dbContext.Contracts
            .AsNoTracking()
            .ToListAsync();
        var dbMap = dbContracts.ToDictionary(c => c.ContractId);

        var isFiltered = !string.IsNullOrWhiteSpace(filter.TaxCode)
                         || filter.MinTotalValue.HasValue
                         || filter.MaxTotalValue.HasValue
                         || !string.IsNullOrWhiteSpace(filter.Status)
                         || !string.IsNullOrWhiteSpace(filter.ClauseKeyword);

        var executedXPath = XmlContractService.BuildSearchXPath(filter);

        // Lấy toàn bộ hợp đồng mà người dùng hiện tại có quyền xem để tính đúng 5 chỉ số KPI
        var allAccessibleXml = (await _contractService.SearchContractsByXPathAsync(new ContractSearchFilter()))
            .Where(vm => dbMap.TryGetValue(vm.ContractId, out var dbC)
                         && XmlContractService.CanUserAccessContract(dbC, vm, currentUserId, currentRole, currentEmail))
            .ToList();

        foreach (var item in allAccessibleXml)
        {
            if (dbMap.TryGetValue(item.ContractId, out var dbC))
            {
                item.Status = dbC.Status;
            }
        }

        List<ContractViewModel> matchedContracts;
        if (!isFiltered)
        {
            matchedContracts = allAccessibleXml;
        }
        else if (!string.IsNullOrWhiteSpace(filter.Status)
                 && filter.Status is "PartiallySigned" or "Signed" or "Tampered" or "PendingSign" or "Rejected")
        {
            var filterNoStatus = new ContractSearchFilter
            {
                TaxCode = filter.TaxCode,
                MinTotalValue = filter.MinTotalValue,
                MaxTotalValue = filter.MaxTotalValue,
                ClauseKeyword = filter.ClauseKeyword
            };
            var xpathMatched = await _contractService.SearchContractsByXPathAsync(filterNoStatus);
            matchedContracts = xpathMatched
                .Where(vm => dbMap.TryGetValue(vm.ContractId, out var dbC)
                             && XmlContractService.CanUserAccessContract(dbC, vm, currentUserId, currentRole, currentEmail))
                .Select(vm =>
                {
                    vm.Status = dbMap[vm.ContractId].Status;
                    return vm;
                })
                .Where(vm => string.Equals(vm.Status, filter.Status, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        else
        {
            var xpathMatched = await _contractService.SearchContractsByXPathAsync(filter);
            matchedContracts = xpathMatched
                .Where(vm => dbMap.TryGetValue(vm.ContractId, out var dbC)
                             && XmlContractService.CanUserAccessContract(dbC, vm, currentUserId, currentRole, currentEmail))
                .Select(vm =>
                {
                    vm.Status = dbMap[vm.ContractId].Status;
                    return vm;
                })
                .ToList();
        }

        var vm = new ContractDashboardViewModel
        {
            TotalCount = allAccessibleXml.Count,
            DraftCount = allAccessibleXml.Count(c => c.Status == "Draft"),
            PendingCount = allAccessibleXml.Count(c => c.Status is "Pending" or "PendingSign" or "PartiallySigned"),
            SignedCount = allAccessibleXml.Count(c => c.Status == "Signed"),
            TamperedCount = allAccessibleXml.Count(c => c.Status == "Tampered"),
            Filter = filter,
            IsFiltered = isFiltered,
            ExecutedXPath = executedXPath,
            Contracts = matchedContracts
        };

        return View(vm);
    }

    /// <summary>
    /// Form tạo mới hợp đồng điện tử (tự động điền sẵn thông tin doanh nghiệp của người đang đăng nhập nếu có).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var currentUser = await _dbContext.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.UserId == GetCurrentUserId());

        var sideA = new PartyViewModel
        {
            OrganizationName = "Công ty TNHH Công nghệ ABC",
            TaxCode = "0312345678",
            Representative = "Nguyễn Văn An",
            Position = "Giám đốc",
            Address = "Số 123 Nguyễn Huệ, Quận 1, TP. Hồ Chí Minh",
            Email = "bena@abc.vn",
            Phone = "0901234567"
        };

        var sideB = new PartyViewModel
        {
            OrganizationName = "Công ty Cổ phần Giải pháp XYZ",
            TaxCode = "0109876543001",
            Representative = "Trần Thị Bình",
            Position = "Tổng Giám đốc",
            Address = "Tầng 10, Tòa nhà Keangnam, Cầu Giấy, Hà Nội",
            Email = "benb@xyz.vn",
            Phone = "0987654321"
        };

        // Truyền thông tin doanh nghiệp hiện tại ra View để bấm điền nhanh vào Bên A hoặc Bên B tùy hợp đồng
        if (currentUser != null)
        {
            ViewBag.CurrentUserFullName = currentUser.FullName;
            ViewBag.CurrentUserEmail = currentUser.Email;
            ViewBag.CurrentUserOrg = currentUser.OrganizationName ?? string.Empty;
            ViewBag.CurrentUserTaxCode = currentUser.TaxCode ?? string.Empty;
        }

        // Mặc định điền sẵn thông tin người tạo vào Bên A nếu không phải Admin (có thể đổi sang Bên B chỉ bằng 1 click)
        if (currentUser != null && !string.Equals(currentUser.Role, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            sideA.OrganizationName = currentUser.OrganizationName ?? sideA.OrganizationName;
            sideA.TaxCode = currentUser.TaxCode ?? sideA.TaxCode;
            sideA.Representative = currentUser.FullName;
            sideA.Email = currentUser.Email;
        }

        var model = new ContractViewModel
        {
            EffectiveDate = DateTime.Today,
            ExpirationDate = DateTime.Today.AddYears(1),
            Currency = "VND",
            Status = "Draft",
            TotalValue = 100_000_000m,
            SideA = sideA,
            SideB = sideB,
            Clauses = new List<ClauseViewModel>
            {
                new ClauseViewModel
                {
                    Order = 1,
                    Id = "C1",
                    Title = "Điều 1: Phạm vi công việc và đối tượng hợp đồng",
                    Content = "Bên A cam kết cung cấp giải pháp phần mềm và dịch vụ triển khai đúng tiến độ, đảm bảo chất lượng theo yêu cầu kỹ thuật của Bên B."
                },
                new ClauseViewModel
                {
                    Order = 2,
                    Id = "C2",
                    Title = "Điều 2: Giá trị hợp đồng và phương thức thanh toán",
                    Content = "Bên B thanh toán bằng hình thức chuyển khoản ngân hàng trong vòng 15 ngày làm việc kể từ ngày nghiệm thu hoàn tất."
                }
            }
        };

        return View(model);
    }

    /// <summary>
    /// Xử lý tạo mới hợp đồng -&gt; bắt buộc kiểm tra XSD qua XmlValidationService -&gt; lưu XML &amp; SQL Server.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ContractViewModel model)
    {
        model.Clauses ??= new List<ClauseViewModel>();

        var userId = GetCurrentUserId();
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        var result = await _contractService.CreateContractAsync(model, userId, ip);
        if (!result.Success)
        {
            ViewBag.ErrorMessage = result.Message;
            ViewBag.XsdErrors = result.ValidationErrors;
            return View(model);
        }

        TempData["SuccessMessage"] = result.Message;
        return RedirectToAction(nameof(Details), new { id = result.Data!.ContractId });
    }

    /// <summary>
    /// Form chỉnh sửa hợp đồng / điều khoản (chỉ Admin hoặc người tạo hợp đồng).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Edit(string id)
    {
        var dbContract = await _dbContext.Contracts.AsNoTracking().FirstOrDefaultAsync(c => c.ContractId == id);
        if (dbContract == null)
        {
            return NotFound();
        }

        if (!IsAdminOrCreator(dbContract.CreatedByUserId))
        {
            return Forbid();
        }

        if (dbContract.Status != "Draft")
        {
            TempData["ErrorMessage"] = $"Hợp đồng '{id}' đang ở trạng thái '{dbContract.Status}' (đã gửi ký hoặc khóa), không thể chỉnh sửa. Chỉ hợp đồng ở trạng thái Nháp (Draft) mới được phép chỉnh sửa.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var model = await _contractService.GetContractDetailAsync(id);
        if (model == null)
        {
            return NotFound();
        }

        model.Status = dbContract.Status;
        return View(model);
    }

    /// <summary>
    /// Xử lý chỉnh sửa hợp đồng -&gt; Validate XSD -&gt; tạo phiên bản mới (v2, v3...).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(string id, ContractViewModel model)
    {
        var dbContract = await _dbContext.Contracts.AsNoTracking().FirstOrDefaultAsync(c => c.ContractId == id);
        if (dbContract == null)
        {
            return NotFound();
        }

        if (!IsAdminOrCreator(dbContract.CreatedByUserId))
        {
            return Forbid();
        }

        model.ContractId = id;
        model.Clauses ??= new List<ClauseViewModel>();

        var userId = GetCurrentUserId();
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        var result = await _contractService.UpdateContractAsync(id, model, userId, model.ChangeSummary, ip);
        if (!result.Success)
        {
            ViewBag.ErrorMessage = result.Message;
            ViewBag.XsdErrors = result.ValidationErrors;
            return View(model);
        }

        TempData["SuccessMessage"] = result.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Trang chi tiết hợp đồng: kiểm tra quyền truy cập, tự động VerifyContractSignatures khi mở trang,
    /// ký số qua Fetch API, hủy hợp đồng, xem bản in XSLT và so sánh phiên bản XML Diff.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Details(string id)
    {
        var dbContract = await _dbContext.Contracts
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.ContractId == id);

        if (dbContract == null)
        {
            return NotFound();
        }

        var contractVm = await _contractService.GetContractDetailAsync(id);
        if (contractVm == null)
        {
            return NotFound();
        }

        var currentUserId = GetCurrentUserId();
        var currentRole = GetCurrentUserRole();
        var currentEmail = GetCurrentUserEmail();

        if (!XmlContractService.CanUserAccessContract(dbContract, contractVm, currentUserId, currentRole, currentEmail))
        {
            return Forbid();
        }

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        // Tự động xác thực chữ ký W3C XMLDSig và đồng bộ trạng thái Tampered nếu tệp bị sửa trái phép
        var verification = await _signatureService.VerifyAndSyncTamperStatusAsync(id, currentUserId, ip);

        var latestStatus = await _dbContext.Contracts
            .AsNoTracking()
            .Where(c => c.ContractId == id)
            .Select(c => c.Status)
            .FirstOrDefaultAsync() ?? dbContract.Status;

        contractVm.Status = verification.IsTampered ? "Tampered" : latestStatus;

        var versions = await _dbContext.ContractVersions
            .AsNoTracking()
            .Include(v => v.CreatedByUser)
            .Where(v => v.ContractId == id)
            .OrderByDescending(v => v.VersionNumber)
            .Select(v => new ContractVersionItem
            {
                VersionNumber = v.VersionNumber,
                XmlFilePath = v.XmlFilePath,
                FileHashSha256 = v.FileHashSha256,
                ChangeSummary = v.ChangeSummary,
                CreatedByName = v.CreatedByUser.FullName,
                CreatedAt = v.CreatedAt
            })
            .ToListAsync();

        var auditLogs = await _dbContext.AuditLogs
            .AsNoTracking()
            .Include(a => a.User)
            .Where(a => a.ContractId == id)
            .OrderByDescending(a => a.Timestamp)
            .Take(20)
            .Select(a => new AuditLogItem
            {
                Action = a.Action,
                Details = a.Details,
                UserEmail = a.User != null ? a.User.Email : "Hệ thống",
                IpAddress = a.IpAddress,
                Timestamp = a.Timestamp
            })
            .ToListAsync();

        // Xác định động vai trò ký của user hiện tại trên RIÊNG hợp đồng này (dựa theo Email trong XML)
        bool isNotAdmin = !string.Equals(currentRole, "Admin", StringComparison.OrdinalIgnoreCase);
        bool matchesSideA = isNotAdmin
                            && string.Equals(contractVm.SideA.Email?.Trim(), currentEmail, StringComparison.OrdinalIgnoreCase);
        bool matchesSideB = isNotAdmin
                            && string.Equals(contractVm.SideB.Email?.Trim(), currentEmail, StringComparison.OrdinalIgnoreCase);

        string signingSide = (matchesSideA && !matchesSideB) ? "SideA"
                           : (matchesSideB && !matchesSideA) ? "SideB"
                           : string.Empty;

        bool canSign = !verification.IsTampered
                       && contractVm.Status is not ("Cancelled" or "Rejected")
                       && ((signingSide == "SideA" && !verification.IsSideASigned)
                           || (signingSide == "SideB" && !verification.IsSideBSigned));

        bool isOwnerOrAdmin = IsAdminOrCreator(dbContract.CreatedByUserId);
        bool canSendForSignature = isOwnerOrAdmin
                                   && !verification.IsTampered
                                   && contractVm.Status is ("Draft" or "Pending");

        bool canReject = !verification.IsTampered
                         && contractVm.Status is ("PendingSign" or "Pending" or "PartiallySigned")
                         && (signingSide == "SideB"
                             || (signingSide == "SideA" && !verification.IsSideASigned)
                             || string.Equals(currentRole, "Admin", StringComparison.OrdinalIgnoreCase));

        var latestRejectLog = auditLogs.FirstOrDefault(a => a.Action == "Reject");

        var vm = new ContractDetailsViewModel
        {
            Contract = contractVm,
            Verification = verification,
            Versions = versions,
            AuditLogs = auditLogs,
            CurrentUserRole = currentRole,
            CurrentUserEmail = currentEmail,
            CurrentUserSigningSide = signingSide,
            CanCurrentUserSign = canSign,
            CanEdit = isOwnerOrAdmin && contractVm.Status == "Draft",
            CanSendForSignature = canSendForSignature,
            CanReject = canReject,
            CanCancel = isOwnerOrAdmin && contractVm.Status is not ("Signed" or "Cancelled"),
            LastRejectDetails = latestRejectLog?.Details,
            LastRejectTime = latestRejectLog?.Timestamp
        };

        return View(vm);
    }

    /// <summary>
    /// Xem bản in chuẩn khổ A4 render trực tiếp từ Storage/Transforms/Contract.xslt.
    /// Hỗ trợ xem bản in cho cả các phiên bản cũ qua tham số ?version=1, 2...
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Print(string id, int? version = null)
    {
        var dbContract = await _dbContext.Contracts
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.ContractId == id);

        if (dbContract == null)
        {
            return NotFound();
        }

        var contractVm = await _contractService.GetContractDetailAsync(id, version);
        if (contractVm == null)
        {
            return NotFound();
        }

        if (!XmlContractService.CanUserAccessContract(dbContract, contractVm, GetCurrentUserId(), GetCurrentUserRole(), GetCurrentUserEmail()))
        {
            return Forbid();
        }

        bool isTampered;
        if (!version.HasValue || version.Value == dbContract.CurrentVersion)
        {
            var verification = await _signatureService.VerifyAndSyncTamperStatusAsync(
                id,
                GetCurrentUserId(),
                HttpContext.Connection.RemoteIpAddress?.ToString());
            isTampered = verification.IsTampered;
        }
        else
        {
            var verification = _signatureService.VerifyContractSignatures(contractVm.XmlFilePath);
            isTampered = verification.IsTampered;
        }

        var html = _contractService.RenderContractHtml(contractVm.XmlFilePath, isTampered);
        return Content(html, "text/html; charset=utf-8");
    }

    /// <summary>
    /// Tải xuống tệp XML gốc của hợp đồng (phiên bản hiện tại hoặc phiên bản cũ).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> DownloadXml(string id, int? version = null)
    {
        var dbContract = await _dbContext.Contracts
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.ContractId == id);

        if (dbContract == null)
        {
            return NotFound();
        }

        var contractVm = await _contractService.GetContractDetailAsync(id, version);
        if (contractVm == null)
        {
            return NotFound();
        }

        if (!XmlContractService.CanUserAccessContract(dbContract, contractVm, GetCurrentUserId(), GetCurrentUserRole(), GetCurrentUserEmail()))
        {
            return Forbid();
        }

        var fullPath = Path.Combine(_env.ContentRootPath, contractVm.XmlFilePath.Replace('/', Path.DirectorySeparatorChar));
        if (!System.IO.File.Exists(fullPath))
        {
            return NotFound();
        }

        var bytes = await System.IO.File.ReadAllBytesAsync(fullPath);
        return File(bytes, "application/xml", Path.GetFileName(fullPath));
    }

    /// <summary>
    /// Gửi hợp đồng đi ký (Draft -&gt; PendingSign) và khóa chỉnh sửa nội dung.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendForSignature(string id)
    {
        var dbContract = await _dbContext.Contracts.AsNoTracking().FirstOrDefaultAsync(c => c.ContractId == id);
        if (dbContract == null)
        {
            return NotFound();
        }

        if (!IsAdminOrCreator(dbContract.CreatedByUserId))
        {
            return Forbid();
        }

        var result = await _contractService.SendForSignatureAsync(
            id,
            GetCurrentUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString());

        if (result.Success)
        {
            TempData["SuccessMessage"] = result.Message;
        }
        else
        {
            TempData["ErrorMessage"] = result.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Bên B (hoặc bên chưa ký) từ chối ký / yêu cầu chỉnh sửa kèm lý do (ghi AuditLogs và chuyển về Draft để tạo V2, V3 hoặc Rejected).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(string id, string reason, bool returnToDraft = true)
    {
        var dbContract = await _dbContext.Contracts.AsNoTracking().FirstOrDefaultAsync(c => c.ContractId == id);
        if (dbContract == null)
        {
            return NotFound();
        }

        var contractVm = await _contractService.GetContractDetailAsync(id);
        if (!XmlContractService.CanUserAccessContract(dbContract, contractVm, GetCurrentUserId(), GetCurrentUserRole(), GetCurrentUserEmail()))
        {
            return Forbid();
        }

        var result = await _contractService.RejectContractAsync(
            id,
            GetCurrentUserId(),
            reason,
            returnToDraft,
            HttpContext.Connection.RemoteIpAddress?.ToString());

        if (result.Success)
        {
            TempData["SuccessMessage"] = result.Message;
        }
        else
        {
            TempData["ErrorMessage"] = result.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Hủy hợp đồng (chỉ Admin hoặc người tạo; không hủy được hợp đồng đã Signed).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(string id, string? reason)
    {
        var dbContract = await _dbContext.Contracts.AsNoTracking().FirstOrDefaultAsync(c => c.ContractId == id);
        if (dbContract == null)
        {
            return NotFound();
        }

        if (!IsAdminOrCreator(dbContract.CreatedByUserId))
        {
            return Forbid();
        }

        var result = await _contractService.CancelContractAsync(
            id,
            GetCurrentUserId(),
            reason,
            HttpContext.Connection.RemoteIpAddress?.ToString());

        if (result.Success)
        {
            TempData["SuccessMessage"] = result.Message;
        }
        else
        {
            TempData["ErrorMessage"] = result.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Xóa hợp đồng đồng bộ cả SQL Server và toàn bộ tệp XML các phiên bản (chỉ dành cho Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "Admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string id)
    {
        var result = await _contractService.DeleteContractAsync(
            id,
            GetCurrentUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString());

        if (result.Success)
        {
            TempData["SuccessMessage"] = result.Message;
        }
        else
        {
            TempData["ErrorMessage"] = result.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Công cụ Kiểm định XSD và Xác thực chữ ký số W3C XMLDSig độc lập (không lưu DB).
    /// Mở công khai ([AllowAnonymous]) để bất kỳ đối tác nào cũng có thể kiểm chứng file XML hợp đồng.
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public IActionResult VerifyXml()
    {
        return View(new VerifyXmlViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyXml(IFormFile? xmlFile)
    {
        var vm = new VerifyXmlViewModel { HasResult = true };

        if (xmlFile == null || xmlFile.Length == 0)
        {
            vm.ErrorMessage = "Vui lòng chọn một tệp .xml để kiểm định.";
            return View(vm);
        }

        vm.FileName = xmlFile.FileName;
        if (!Path.GetExtension(xmlFile.FileName).Equals(".xml", StringComparison.OrdinalIgnoreCase))
        {
            vm.ErrorMessage = "Chỉ chấp nhận tệp có định dạng .xml.";
            return View(vm);
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"econtract-verify-{Guid.NewGuid():N}.xml");
        try
        {
            string xmlContent;
            using (var reader = new StreamReader(xmlFile.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                xmlContent = await reader.ReadToEndAsync();
            }

            await System.IO.File.WriteAllTextAsync(tempFile, xmlContent, new UTF8Encoding(false));

            // 1. Kiểm định lược đồ Contract.xsd
            vm.XsdResult = _validationService.ValidateXmlFile(tempFile);

            // 2. Xác thực chữ ký số W3C XMLDSig
            vm.SignatureResult = _signatureService.VerifyContractSignatures(tempFile);

            // 3. Đọc tóm tắt nội dung hợp đồng (nếu parse được XML)
            vm.ContractSummary = XmlContractService.TryParseContractSummary(xmlContent);
        }
        catch (Exception ex)
        {
            vm.ErrorMessage = $"Không thể xử lý tệp XML: {ex.Message}";
        }
        finally
        {
            try
            {
                if (System.IO.File.Exists(tempFile))
                {
                    System.IO.File.Delete(tempFile);
                }
            }
            catch
            {
                // Bỏ qua nếu không thể xóa tệp tạm
            }
        }

        return View(vm);
    }

    /// <summary>
    /// Trang Quản trị Đồng bộ 2 chiều DB &lt;-&gt; XML (dành riêng cho Admin).
    /// </summary>
    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Sync()
    {
        var vm = await BuildSyncViewModelAsync();
        return View(vm);
    }

    /// <summary>
    /// Xuất toàn bộ metadata Database ra tệp XML tổng hợp để tải về (Admin).
    /// </summary>
    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> ExportXml()
    {
        var result = await _contractService.ExportDbToXmlAsync(
            GetCurrentUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString());

        return File(result.FileBytes, result.ContentType, result.FileName);
    }

    /// <summary>
    /// Nhận 1 hoặc nhiều file XML upload từ ngoài -&gt; Validate Contract.xsd từng tệp -&gt; Lưu &amp; đồng bộ vào SQL Server
    /// kèm báo cáo chi tiết số lượng thành công / thất bại và dòng lỗi XSD (Admin).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = "Admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ImportXml(List<IFormFile>? xmlFiles, IFormFile? xmlFile)
    {
        var filesToProcess = new List<IFormFile>();
        if (xmlFiles != null && xmlFiles.Count > 0)
        {
            filesToProcess.AddRange(xmlFiles);
        }
        else if (xmlFile != null)
        {
            filesToProcess.Add(xmlFile);
        }

        var vm = await BuildSyncViewModelAsync();
        vm.HasImportResult = true;

        if (filesToProcess.Count == 0)
        {
            vm.ImportSuccess = false;
            vm.ImportMessage = "Vui lòng chọn ít nhất một tệp .xml hợp lệ để tải lên.";
            return View("Sync", vm);
        }

        var reports = new List<XmlImportFileReportItem>();
        var currentUserId = GetCurrentUserId();
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        foreach (var file in filesToProcess)
        {
            if (file.Length == 0)
            {
                reports.Add(new XmlImportFileReportItem
                {
                    FileName = file.FileName,
                    Success = false,
                    Message = "Tệp rỗng (0 byte)."
                });
                continue;
            }

            if (!Path.GetExtension(file.FileName).Equals(".xml", StringComparison.OrdinalIgnoreCase))
            {
                reports.Add(new XmlImportFileReportItem
                {
                    FileName = file.FileName,
                    Success = false,
                    Message = "Chỉ chấp nhận tệp định dạng .xml."
                });
                continue;
            }

            using var stream = file.OpenReadStream();
            var result = await _contractService.ImportXmlToDbAsync(stream, currentUserId, ip);
            reports.Add(new XmlImportFileReportItem
            {
                FileName = file.FileName,
                Success = result.Success,
                Message = result.Message,
                ContractId = result.Data?.ContractId,
                ValidationErrors = result.ValidationErrors
            });
        }

        vm = await BuildSyncViewModelAsync();
        vm.HasImportResult = true;
        vm.ImportReports = reports;
        vm.ImportSuccess = reports.All(r => r.Success);
        vm.ImportedContractId = reports.FirstOrDefault(r => r.Success)?.ContractId;
        vm.ValidationErrors = reports.SelectMany(r => r.ValidationErrors).ToList();
        vm.ImportMessage = $"Kết quả Import {reports.Count} tệp XML: thành công {vm.SuccessFileCount} tệp, thất bại {vm.FailedFileCount} tệp.";

        return View("Sync", vm);
    }

    private async Task<XmlSyncViewModel> BuildSyncViewModelAsync()
    {
        var totalContracts = await _dbContext.Contracts.CountAsync();
        var totalVersions = await _dbContext.ContractVersions.CountAsync();
        var lastSync = await _dbContext.AuditLogs
            .AsNoTracking()
            .Where(a => a.Action == "ExportDbToXml" || a.Action == "ImportXmlToDb")
            .OrderByDescending(a => a.Timestamp)
            .Select(a => (DateTime?)a.Timestamp)
            .FirstOrDefaultAsync();

        return new XmlSyncViewModel
        {
            TotalContractsInDb = totalContracts,
            TotalVersionsInDb = totalVersions,
            LastSyncTime = lastSync
        };
    }

    private bool IsAdminOrCreator(int createdByUserId)
        => string.Equals(GetCurrentUserRole(), "Admin", StringComparison.OrdinalIgnoreCase)
           || createdByUserId == GetCurrentUserId();

    private int GetCurrentUserId()
    {
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(claim, out var userId) ? userId : 0;
    }

    private string GetCurrentUserRole()
        => User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

    private string GetCurrentUserEmail()
        => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
}
