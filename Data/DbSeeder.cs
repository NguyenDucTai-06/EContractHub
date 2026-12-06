using System.Security.Cryptography;
using EContractHub.Models.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EContractHub.Data;

public static class DbSeeder
{
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 100_000;

    /// <summary>
    /// Tự động tạo database EContractHubDB cùng 4 bảng (EnsureCreated) và khởi tạo 3 tài khoản mẫu kèm cặp khóa RSA.
    /// </summary>
    public static void Seed(IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbSeeder");

        // Tự động tạo database EContractHubDB và 4 bảng nếu chưa tồn tại trên SQL Server
        var created = context.Database.EnsureCreated();
        if (created)
        {
            logger.LogInformation("Đã tự động khởi tạo cơ sở dữ liệu EContractHubDB và 4 bảng thành công.");
        }

        // Chỉ seed tài khoản mẫu khi bảng Users đang trống
        if (!context.Users.Any())
        {
            var adminKeys = GenerateRsaKeyPairXml();
            var sideAKeys = GenerateRsaKeyPairXml();
            var sideBKeys = GenerateRsaKeyPairXml();

            var defaultUsers = new List<User>
            {
                new User
                {
                    Email = "admin@econtract.vn",
                    PasswordHash = HashPassword("123456"),
                    FullName = "Quản trị viên Hệ thống",
                    OrganizationName = "E-Contract Hub Vietnam",
                    TaxCode = "0101234567",
                    Role = "Admin",
                    PublicKeyXml = adminKeys.PublicKeyXml,
                    PrivateKeyXml = adminKeys.PrivateKeyXml,
                    CreatedAt = DateTime.UtcNow
                },
                new User
                {
                    Email = "bena@abc.vn",
                    PasswordHash = HashPassword("123456"),
                    FullName = "Nguyễn Văn An (Đại diện Bên A)",
                    OrganizationName = "Công ty TNHH Công nghệ ABC",
                    TaxCode = "0312345678",
                    Role = "SideA",
                    PublicKeyXml = sideAKeys.PublicKeyXml,
                    PrivateKeyXml = sideAKeys.PrivateKeyXml,
                    CreatedAt = DateTime.UtcNow
                },
                new User
                {
                    Email = "benb@xyz.vn",
                    PasswordHash = HashPassword("123456"),
                    FullName = "Trần Thị Bình (Đại diện Bên B)",
                    OrganizationName = "Công ty Cổ phần Giải pháp XYZ",
                    TaxCode = "0109876543001",
                    Role = "SideB",
                    PublicKeyXml = sideBKeys.PublicKeyXml,
                    PrivateKeyXml = sideBKeys.PrivateKeyXml,
                    CreatedAt = DateTime.UtcNow
                }
            };

            context.Users.AddRange(defaultUsers);
            context.SaveChanges();

            logger.LogInformation("Đã khởi tạo 3 tài khoản mẫu (Admin, SideA, SideB) kèm cặp khóa RSA-2048.");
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
    /// Băm mật khẩu bằng PBKDF2-SHA256 kèm salt ngẫu nhiên.
    /// </summary>
    public static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

        return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    /// <summary>
    /// Xác thực mật khẩu so với chuỗi băm PBKDF2-SHA256 đã lưu.
    /// </summary>
    public static bool VerifyPassword(string password, string storedHash)
    {
        var parts = storedHash.Split('.');
        if (parts.Length != 3 || !int.TryParse(parts[0], out var iterations))
        {
            return false;
        }

        var salt = Convert.FromBase64String(parts[1]);
        var expectedHash = Convert.FromBase64String(parts[2]);
        var actualHash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            expectedHash.Length);

        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }
}
