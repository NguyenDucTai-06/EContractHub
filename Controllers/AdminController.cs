using EContractHub.Data;
using EContractHub.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EContractHub.Controllers;

[Authorize(Roles = "Admin")]
public class AdminController : Controller
{
    private readonly AppDbContext _dbContext;

    public AdminController(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <summary>
    /// Danh sách toàn bộ người dùng và trạng thái cặp khóa RSA-2048 (Admin).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Users()
    {
        var users = await _dbContext.Users
            .AsNoTracking()
            .OrderByDescending(u => u.CreatedAt)
            .Select(u => new AdminUserItemViewModel
            {
                UserId = u.UserId,
                Email = u.Email,
                FullName = u.FullName,
                OrganizationName = u.OrganizationName,
                TaxCode = u.TaxCode,
                Role = u.Role,
                PublicKeyXml = u.PublicKeyXml,
                HasRsaKeyPair = !string.IsNullOrEmpty(u.PublicKeyXml) && !string.IsNullOrEmpty(u.PrivateKeyXml),
                CreatedAt = u.CreatedAt,
                CreatedContractCount = u.CreatedContracts.Count
            })
            .ToListAsync();

        return View(users);
    }

    /// <summary>
    /// Nhật ký kiểm toán toàn hệ thống (AuditLogs) có bộ lọc theo hành động và từ khóa (Admin).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> AuditLogs(string? actionFilter = null, string? keyword = null)
    {
        var query = _dbContext.AuditLogs
            .AsNoTracking()
            .Include(a => a.User)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(actionFilter))
        {
            var act = actionFilter.Trim();
            query = query.Where(a => a.Action == act);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(a =>
                (a.ContractId != null && a.ContractId.Contains(kw))
                || (a.Details != null && a.Details.Contains(kw))
                || (a.User != null && a.User.Email.Contains(kw)));
        }

        var totalCount = await query.CountAsync();

        var logs = await query
            .OrderByDescending(a => a.Timestamp)
            .Take(100)
            .Select(a => new AdminAuditLogItemViewModel
            {
                AuditLogId = a.AuditLogId,
                ContractId = a.ContractId,
                Action = a.Action,
                Details = a.Details,
                UserEmail = a.User != null ? a.User.Email : "Hệ thống",
                UserRole = a.User != null ? a.User.Role : null,
                IpAddress = a.IpAddress,
                Timestamp = a.Timestamp
            })
            .ToListAsync();

        var availableActions = await _dbContext.AuditLogs
            .AsNoTracking()
            .Select(a => a.Action)
            .Distinct()
            .OrderBy(a => a)
            .ToListAsync();

        var vm = new AdminAuditLogPageViewModel
        {
            ActionFilter = actionFilter,
            Keyword = keyword,
            TotalCount = totalCount,
            AvailableActions = availableActions,
            Logs = logs
        };

        return View(vm);
    }
}
