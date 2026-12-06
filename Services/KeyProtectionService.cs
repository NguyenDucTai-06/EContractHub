using Microsoft.AspNetCore.DataProtection;

namespace EContractHub.Services;

/// <summary>
/// Mã hóa và giải mã khóa bí mật RSA (PrivateKeyXml) của người dùng bằng ASP.NET Core Data Protection (IDataProtector)
/// trước khi lưu xuống SQL Server, tránh lộ khóa bí mật dạng plain-text trong cơ sở dữ liệu.
/// </summary>
public class KeyProtectionService
{
    private const string ProtectedPrefix = "DPv1:";
    private const string Purpose = "EContractHub.RsaPrivateKey.v1";

    private readonly IDataProtector _protector;

    public KeyProtectionService(IDataProtectionProvider dataProtectionProvider)
    {
        _protector = dataProtectionProvider.CreateProtector(Purpose);
    }

    public bool IsProtected(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.StartsWith(ProtectedPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Mã hóa PrivateKeyXml bằng IDataProtector trước khi lưu xuống SQL Server.
    /// </summary>
    public string Protect(string plainOrProtectedPrivateKeyXml)
    {
        if (string.IsNullOrWhiteSpace(plainOrProtectedPrivateKeyXml))
        {
            return string.Empty;
        }

        if (IsProtected(plainOrProtectedPrivateKeyXml))
        {
            return plainOrProtectedPrivateKeyXml;
        }

        return ProtectedPrefix + _protector.Protect(plainOrProtectedPrivateKeyXml);
    }

    /// <summary>
    /// Giải mã PrivateKeyXml trong bộ nhớ khi cần thực hiện ký số W3C XMLDSig.
    /// Hỗ trợ tương thích ngược nếu dữ liệu cũ chưa được mã hóa.
    /// </summary>
    public string Unprotect(string storedPrivateKey)
    {
        if (string.IsNullOrWhiteSpace(storedPrivateKey))
        {
            return string.Empty;
        }

        if (!IsProtected(storedPrivateKey))
        {
            return storedPrivateKey;
        }

        var payload = storedPrivateKey[ProtectedPrefix.Length..];
        return _protector.Unprotect(payload);
    }
}
