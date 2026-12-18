using System.Security.Claims;
using System.Text;
using EContractHub.Data;
using EContractHub.Models.Entities;
using EContractHub.Models.ViewModels;
using EContractHub.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EContractHub.Controllers;

public class AccountController : Controller
{
    private readonly AppDbContext _dbContext;
    private readonly KeyProtectionService _keyProtectionService;

    public AccountController(AppDbContext dbContext, KeyProtectionService keyProtectionService)
    {
        _dbContext = dbContext;
        _keyProtectionService = keyProtectionService;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Contract");
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var normalizedEmail = model.Email.Trim().ToLowerInvariant();
        var user = await _dbContext.Users
            .FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail);

        if (user == null || !DbSeeder.VerifyPassword(user, model.Password, user.PasswordHash, out var needsRehash))
        {
            ModelState.AddModelError(string.Empty, "Email hoặc mật khẩu không chính xác.");
            return View(model);
        }

        // Tự động nâng cấp băm mật khẩu sang chuẩn PasswordHasher<User> nếu tài khoản đang dùng định dạng cũ
        if (needsRehash)
        {
            user.PasswordHash = DbSeeder.HashPassword(user, model.Password);
        }

        await SignInUserAsync(user, model.RememberMe);

        _dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = user.UserId,
            Action = "Login",
            Details = $"Tài khoản {user.Email} ({user.Role}) đăng nhập thành công.",
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            Timestamp = DateTime.UtcNow
        });
        await _dbContext.SaveChangesAsync();

        if (!string.IsNullOrWhiteSpace(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
        {
            return Redirect(model.ReturnUrl);
        }

        return RedirectToAction("Index", "Contract");
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Contract");
        }

        return View(new RegisterViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var normalizedEmail = model.Email.Trim().ToLowerInvariant();
        var exists = await _dbContext.Users.AnyAsync(u => u.Email.ToLower() == normalizedEmail);
        if (exists)
        {
            ModelState.AddModelError(nameof(model.Email), "Địa chỉ Email này đã được đăng ký trong hệ thống.");
            return View(model);
        }

        // Tự động sinh cặp khóa RSA-2048 chuẩn XML cho tài khoản mới để ký số W3C XMLDSig
        var (publicKeyXml, privateKeyXml) = DbSeeder.GenerateRsaKeyPairXml();

        // Lưu Role = "SideA" để thỏa mãn ràng buộc CK_Users_Role của Phase 1;
        // vai trò thực tế Bên A / Bên B sẽ được xác định linh hoạt theo Email trên từng hợp đồng.
        // PrivateKeyXml được mã hóa bằng ASP.NET Core Data Protection (IDataProtector) trước khi lưu SQL Server.
        var newUser = new User
        {
            Email = normalizedEmail,
            FullName = model.FullName.Trim(),
            OrganizationName = model.OrganizationName.Trim(),
            TaxCode = model.TaxCode.Trim(),
            Role = "SideA",
            PublicKeyXml = publicKeyXml,
            PrivateKeyXml = _keyProtectionService.Protect(privateKeyXml),
            CreatedAt = DateTime.UtcNow
        };
        newUser.PasswordHash = DbSeeder.HashPassword(newUser, model.Password);

        _dbContext.Users.Add(newUser);
        await _dbContext.SaveChangesAsync();

        _dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = newUser.UserId,
            Action = "Register",
            Details = $"Đăng ký tài khoản doanh nghiệp mới {newUser.Email} ({newUser.OrganizationName}) và tự động cấp cặp khóa RSA-2048.",
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            Timestamp = DateTime.UtcNow
        });
        await _dbContext.SaveChangesAsync();

        await SignInUserAsync(newUser, isPersistent: true);
        TempData["SuccessMessage"] = $"Đăng ký thành công! Hệ thống đã tự động cấp cặp khóa chữ ký số RSA-2048 cho tài khoản {newUser.Email}.";
        return RedirectToAction("Index", "Contract");
    }

    [HttpGet]
    [Authorize]
    public async Task<IActionResult> Profile()
    {
        var user = await GetCurrentUserEntityAsync();
        if (user == null)
        {
            return RedirectToAction(nameof(Login));
        }

        var relatedCount = await _dbContext.Contracts.CountAsync(c =>
            c.CreatedByUserId == user.UserId
            || c.SideAUserId == user.UserId
            || c.SideBUserId == user.UserId);

        var vm = new ProfileViewModel
        {
            UserId = user.UserId,
            Email = user.Email,
            FullName = user.FullName,
            OrganizationName = user.OrganizationName,
            TaxCode = user.TaxCode,
            Role = user.Role,
            PublicKeyXml = user.PublicKeyXml,
            CreatedAt = user.CreatedAt,
            RelatedContractCount = relatedCount
        };

        return View(vm);
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateProfile(ProfileViewModel model)
    {
        var user = await GetCurrentUserEntityAsync();
        if (user == null)
        {
            return RedirectToAction(nameof(Login));
        }

        if (string.IsNullOrWhiteSpace(model.FullName))
        {
            TempData["ErrorMessage"] = "Họ và tên không được để trống.";
            return RedirectToAction(nameof(Profile));
        }

        if (!string.IsNullOrWhiteSpace(model.TaxCode)
            && !System.Text.RegularExpressions.Regex.IsMatch(model.TaxCode.Trim(), @"^(\d{9}|\d{10}|\d{12}|\d{13})$"))
        {
            TempData["ErrorMessage"] = "Mã số thuế / Số CCCD phải gồm đúng 9, 10, 12 hoặc 13 chữ số.";
            return RedirectToAction(nameof(Profile));
        }

        user.FullName = model.FullName.Trim();
        user.OrganizationName = string.IsNullOrWhiteSpace(model.OrganizationName) ? null : model.OrganizationName.Trim();
        user.TaxCode = string.IsNullOrWhiteSpace(model.TaxCode) ? null : model.TaxCode.Trim();

        await _dbContext.SaveChangesAsync();

        // Cập nhật lại Claims trong Cookie để thanh điều hướng hiện tên mới ngay
        await SignInUserAsync(user, isPersistent: true);

        TempData["SuccessMessage"] = "Đã cập nhật thông tin hồ sơ doanh nghiệp thành công.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = string.Join(" ", ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(Profile));
        }

        var user = await GetCurrentUserEntityAsync();
        if (user == null)
        {
            return RedirectToAction(nameof(Login));
        }

        if (!DbSeeder.VerifyPassword(user, model.CurrentPassword, user.PasswordHash, out _))
        {
            TempData["ErrorMessage"] = "Mật khẩu hiện tại không chính xác.";
            return RedirectToAction(nameof(Profile));
        }

        user.PasswordHash = DbSeeder.HashPassword(user, model.NewPassword);
        _dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = user.UserId,
            Action = "ChangePassword",
            Details = $"Tài khoản {user.Email} đã đổi mật khẩu đăng nhập.",
            IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            Timestamp = DateTime.UtcNow
        });
        await _dbContext.SaveChangesAsync();

        TempData["SuccessMessage"] = "Đổi mật khẩu thành công!";
        return RedirectToAction(nameof(Profile));
    }

    [HttpGet]
    [Authorize]
    public async Task<IActionResult> DownloadPublicKey()
    {
        var user = await GetCurrentUserEntityAsync();
        if (user == null || string.IsNullOrWhiteSpace(user.PublicKeyXml))
        {
            return NotFound();
        }

        var safeName = user.Email.Replace("@", "_at_").Replace(".", "_");
        var bytes = new UTF8Encoding(false).GetBytes(user.PublicKeyXml);
        return File(bytes, "application/xml", $"{safeName}-PublicKey.xml");
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        return View();
    }

    private async Task SignInUserAsync(User user, bool isPersistent)
    {
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.FullName),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim("OrganizationName", user.OrganizationName ?? string.Empty)
        };

        var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var authProperties = new AuthenticationProperties
        {
            IsPersistent = isPersistent,
            ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8)
        };

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(claimsIdentity),
            authProperties);
    }

    private async Task<User?> GetCurrentUserEntityAsync()
    {
        var idStr = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(idStr, out var userId))
        {
            return null;
        }

        return await _dbContext.Users.FirstOrDefaultAsync(u => u.UserId == userId);
    }
}
