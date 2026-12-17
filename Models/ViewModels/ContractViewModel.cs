using System.ComponentModel.DataAnnotations;

namespace EContractHub.Models.ViewModels;

public class PartyViewModel
{
    /// <summary>
    /// Loại chủ thể: "Organization" (Tổ chức / Doanh nghiệp) hoặc "Individual" (Cá nhân)
    /// </summary>
    [Display(Name = "Loại chủ thể")]
    public string PartyType { get; set; } = "Organization";

    /// <summary>
    /// Vai trò pháp lý theo loại hợp đồng (VD: Bên Bán, Bên Mua, Bên Cho thuê, Người Lao động...)
    /// </summary>
    [Display(Name = "Vai trò trong hợp đồng")]
    public string? RoleLabel { get; set; }

    public bool IsIndividual => string.Equals(PartyType, "Individual", StringComparison.OrdinalIgnoreCase);

    public string DisplayName => IsIndividual
        ? (string.IsNullOrWhiteSpace(Representative) ? "Cá nhân" : Representative)
        : (string.IsNullOrWhiteSpace(OrganizationName) ? Representative : OrganizationName);

    [Display(Name = "Tên tổ chức / doanh nghiệp")]
    public string OrganizationName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mã số thuế hoặc số CCCD/CMND.")]
    [RegularExpression(@"^(\d{9}|\d{10}|\d{12}|\d{13})$", ErrorMessage = "Mã số thuế / Số CCCD phải gồm 9, 10, 12 hoặc 13 chữ số.")]
    [Display(Name = "Mã số thuế / Số CCCD")]
    public string TaxCode { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập họ tên / người đại diện.")]
    [Display(Name = "Họ tên / Người đại diện")]
    public string Representative { get; set; } = string.Empty;

    [Display(Name = "Chức vụ")]
    public string? Position { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập địa chỉ.")]
    [Display(Name = "Địa chỉ")]
    public string Address { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập email.")]
    [EmailAddress(ErrorMessage = "Địa chỉ email không đúng định dạng.")]
    [Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    [Display(Name = "Số điện thoại")]
    public string? Phone { get; set; }
}

public class ClauseViewModel
{
    public string Id { get; set; } = string.Empty;

    public int Order { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập tiêu đề điều khoản.")]
    [Display(Name = "Tiêu đề điều khoản")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập nội dung điều khoản.")]
    [Display(Name = "Nội dung điều khoản")]
    public string Content { get; set; } = string.Empty;
}

public class ContractViewModel
{
    [Display(Name = "Mã hợp đồng")]
    public string ContractId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tiêu đề hợp đồng.")]
    [Display(Name = "Tiêu đề hợp đồng")]
    public string Title { get; set; } = string.Empty;

    [Display(Name = "Loại hợp đồng")]
    public string? ContractType { get; set; }

    [Display(Name = "Ngày tạo")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [Required(ErrorMessage = "Vui lòng chọn ngày hiệu lực.")]
    [Display(Name = "Ngày hiệu lực")]
    public DateTime EffectiveDate { get; set; } = DateTime.Today;

    [Display(Name = "Ngày hết hạn")]
    public DateTime? ExpirationDate { get; set; }

    [Range(0.01, double.MaxValue, ErrorMessage = "Giá trị hợp đồng phải lớn hơn 0.")]
    [Display(Name = "Giá trị hợp đồng")]
    public decimal TotalValue { get; set; }

    [Required]
    [Display(Name = "Đơn vị tiền tệ")]
    public string Currency { get; set; } = "VND";

    [Display(Name = "Trạng thái")]
    public string Status { get; set; } = "Draft";

    [Display(Name = "Phiên bản hiện tại")]
    public int CurrentVersion { get; set; } = 1;

    public string XmlFilePath { get; set; } = string.Empty;

    public int? SideAUserId { get; set; }
    public int? SideBUserId { get; set; }

    [Display(Name = "Tóm tắt thay đổi")]
    public string? ChangeSummary { get; set; }

    public PartyViewModel SideA { get; set; } = new();
    public PartyViewModel SideB { get; set; } = new();

    public List<ClauseViewModel> Clauses { get; set; } = new();

    public int SignatureCount { get; set; }
    public List<string> SignatureIds { get; set; } = new();
    public string? RawXml { get; set; }
}

public class ContractSearchFilter
{
    [Display(Name = "MST / CCCD (Bên A / Bên B)")]
    public string? TaxCode { get; set; }

    [Display(Name = "Giá trị hợp đồng từ")]
    public decimal? MinTotalValue { get; set; }

    [Display(Name = "Giá trị hợp đồng đến")]
    public decimal? MaxTotalValue { get; set; }

    [Display(Name = "Trạng thái")]
    public string? Status { get; set; }

    [Display(Name = "Từ khóa trong điều khoản")]
    public string? ClauseKeyword { get; set; }
}

public class ContractOperationResult<T>
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public T? Data { get; set; }
    public List<XmlValidationError> ValidationErrors { get; set; } = new();

    public static ContractOperationResult<T> Ok(T data, string message = "Thao tác thành công.")
        => new() { Success = true, Message = message, Data = data };

    public static ContractOperationResult<T> Fail(string message, List<XmlValidationError>? validationErrors = null)
        => new()
        {
            Success = false,
            Message = message,
            ValidationErrors = validationErrors ?? new List<XmlValidationError>()
        };
}

public class XmlExportResult
{
    public byte[] FileBytes { get; set; } = Array.Empty<byte>();
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/xml";
    public int TotalContracts { get; set; }
}
