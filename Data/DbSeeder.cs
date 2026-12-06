using System.Security.Cryptography;
using EContractHub.Models.Entities;
using EContractHub.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EContractHub.Data;

public static class DbSeeder
{
    private static readonly PasswordHasher<User> PasswordHasher = new();

    /// <summary>
    /// Tự động tạo database EContractHubDB cùng 4 bảng (EnsureCreated), đồng bộ Check Constraint trạng thái mới,
    /// khởi tạo 3 tài khoản mẫu kèm cặp khóa RSA-2048 được mã hóa bằng Data Protection (IDataProtector)
    /// và mật khẩu băm bằng PasswordHasher&lt;User&gt;.
    /// </summary>
    public static void Seed(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var keyProtector = scope.ServiceProvider.GetRequiredService<KeyProtectionService>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbSeeder");

        // 1. Tự động tạo database EContractHubDB và 4 bảng nếu chưa tồn tại trên SQL Server
        var created = context.Database.EnsureCreated();
        if (created)
        {
            logger.LogInformation("Đã tự động khởi tạo cơ sở dữ liệu EContractHubDB và 4 bảng thành công.");
        }
        else
        {
            // Đồng bộ Check Constraint CK_Contracts_Status cho DB đã tạo từ trước (thêm PendingSign, Rejected)
            EnsureLatestStatusConstraint(context, logger);
        }

        // 2. Chỉ seed tài khoản mẫu khi bảng Users đang trống
        if (!context.Users.Any())
        {
            var adminKeys = GenerateRsaKeyPairXml();
            var sideAKeys = GenerateRsaKeyPairXml();
            var sideBKeys = GenerateRsaKeyPairXml();

            var adminUser = new User
            {
                Email = "admin@econtract.vn",
                FullName = "Quản trị viên Hệ thống",
                OrganizationName = "E-Contract Hub Vietnam",
                TaxCode = "0101234567",
                Role = "Admin",
                PublicKeyXml = adminKeys.PublicKeyXml,
                PrivateKeyXml = keyProtector.Protect(adminKeys.PrivateKeyXml),
                CreatedAt = DateTime.UtcNow
            };
            adminUser.PasswordHash = HashPassword(adminUser, "123456");

            var sideAUser = new User
            {
                Email = "bena@abc.vn",
                FullName = "Nguyễn Văn An (Đại diện Bên A)",
                OrganizationName = "Công ty TNHH Công nghệ ABC",
                TaxCode = "0312345678",
                Role = "SideA",
                PublicKeyXml = sideAKeys.PublicKeyXml,
                PrivateKeyXml = keyProtector.Protect(sideAKeys.PrivateKeyXml),
                CreatedAt = DateTime.UtcNow
            };
            sideAUser.PasswordHash = HashPassword(sideAUser, "123456");

            var sideBUser = new User
            {
                Email = "benb@xyz.vn",
                FullName = "Trần Thị Bình (Đại diện Bên B)",
                OrganizationName = "Công ty Cổ phần Giải pháp XYZ",
                TaxCode = "0109876543001",
                Role = "SideB",
                PublicKeyXml = sideBKeys.PublicKeyXml,
                PrivateKeyXml = keyProtector.Protect(sideBKeys.PrivateKeyXml),
                CreatedAt = DateTime.UtcNow
            };
            sideBUser.PasswordHash = HashPassword(sideBUser, "123456");

            context.Users.AddRange(adminUser, sideAUser, sideBUser);
            context.SaveChanges();

            logger.LogInformation("Đã khởi tạo 3 tài khoản mẫu (Admin, SideA, SideB) với PasswordHasher<User> và khóa RSA-2048 mã hóa IDataProtector.");
        }
        else
        {
            // 3. Tự động nâng cấp bảo mật: mã hóa PrivateKeyXml của các tài khoản cũ nếu đang lưu plain-text
            var existingUsers = context.Users.ToList();
            bool migratedAny = false;
            foreach (var u in existingUsers)
            {
                if (!string.IsNullOrWhiteSpace(u.PrivateKeyXml) && !keyProtector.IsProtected(u.PrivateKeyXml))
                {
                    u.PrivateKeyXml = keyProtector.Protect(u.PrivateKeyXml);
                    migratedAny = true;
                }
            }

            if (migratedAny)
            {
                context.SaveChanges();
                logger.LogInformation("Đã tự động mã hóa bảo vệ PrivateKeyXml cho các tài khoản hiện có bằng ASP.NET Core Data Protection.");
            }
        }
    }

    private static void EnsureLatestStatusConstraint(AppDbContext context, ILogger logger)
    {
        try
        {
            const string sql = """
                IF EXISTS (
                    SELECT 1 FROM sys.check_constraints
                    WHERE name = 'CK_Contracts_Status'
                      AND definition NOT LIKE '%PendingSign%'
                )
                BEGIN
                    ALTER TABLE [Contracts] DROP CONSTRAINT [CK_Contracts_Status];
                    ALTER TABLE [Contracts] WITH CHECK ADD CONSTRAINT [CK_Contracts_Status]
                        CHECK ([Status] IN ('Draft', 'Pending', 'PendingSign', 'PartiallySigned', 'Signed', 'Rejected', 'Cancelled', 'Tampered'));
                END
                """;
            context.Database.ExecuteSqlRaw(sql);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không thể kiểm tra/cập nhật CK_Contracts_Status tự động.");
        }
    }

    /// <summary>
    /// Sinh cặp khóa RSA-2048 định dạng XML tương thích với SignedXml (W3C XMLDSig).
    /// </summary>
    public static (string PublicKeyXml, string PrivateKeyXml) GenerateRsaKeyPairXml()
    {
        using var rsa = RSA.Create(2048);
        return (rsa.ToXmlString(false), rsa.ToXmlString(true));
    }

    /// <summary>
    /// Băm mật khẩu chuẩn ASP.NET Core Identity PasswordHasher&lt;User&gt;.
    /// </summary>
    public static string HashPassword(User user, string password)
        => PasswordHasher.HashPassword(user, password);

    public static string HashPassword(string password)
        => PasswordHasher.HashPassword(new User(), password);

    /// <summary>
    /// Xác thực mật khẩu hỗ trợ cả PasswordHasher&lt;User&gt; và định dạng PBKDF2 cũ (tương thích ngược).
    /// </summary>
    public static bool VerifyPassword(User user, string password, string storedHash, out bool needsRehash)
    {
        needsRehash = false;
        if (string.IsNullOrWhiteSpace(storedHash))
        {
            return false;
        }

        // 1. Tương thích ngược với chuỗi băm PBKDF2 3 phần (iterations.salt.hash) của Phase 1
        var parts = storedHash.Split('.');
        if (parts.Length == 3 && int.TryParse(parts[0], out var iterations))
        {
            try
            {
                var salt = Convert.FromBase64String(parts[1]);
                var expectedHash = Convert.FromBase64String(parts[2]);
                var actualHash = Rfc2898DeriveBytes.Pbkdf2(
                    password,
                    salt,
                    iterations,
                    HashAlgorithmName.SHA256,
                    expectedHash.Length);

                if (CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
                {
                    needsRehash = true; // Đánh dấu nâng cấp lên PasswordHasher<User>
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        // 2. Xác thực chuẩn ASP.NET Core PasswordHasher<User>
        try
        {
            var verifyResult = PasswordHasher.VerifyHashedPassword(user, storedHash, password);
            if (verifyResult == PasswordVerificationResult.SuccessRehashNeeded)
            {
                needsRehash = true;
                return true;
            }
            return verifyResult == PasswordVerificationResult.Success;
        }
        catch
        {
            return false;
        }
    }

    public static bool VerifyPassword(string password, string storedHash)
        => VerifyPassword(new User(), password, storedHash, out _);
}
