using System.ComponentModel.DataAnnotations;

namespace EContractHub.Models.ViewModels;

public class RegisterViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập họ và tên người đại diện.")]
    [MaxLength(200)]
    [Display(Name = "Họ và tên")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập địa chỉ Email.")]
    [EmailAddress(ErrorMessage = "Địa chỉ Email không đúng định dạng.")]
    [MaxLength(255)]
    [Display(Name = "Địa chỉ Email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [MinLength(6, ErrorMessage = "Mật khẩu phải có ít nhất 6 ký tự.")]
    [DataType(DataType.Password)]
    [Display(Name = "Mật khẩu")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu.")]
    [Compare(nameof(Password), ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    [DataType(DataType.Password)]
    [Display(Name = "Xác nhận mật khẩu")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tên tổ chức / doanh nghiệp.")]
    [MaxLength(255)]
    [Display(Name = "Tên tổ chức / doanh nghiệp")]
    public string OrganizationName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mã số thuế.")]
    [RegularExpression(@"^\d{10}(\d{3})?$", ErrorMessage = "Mã số thuế phải gồm đúng 10 hoặc 13 chữ số.")]
    [Display(Name = "Mã số thuế")]
    public string TaxCode { get; set; } = string.Empty;

    /// <summary>
    /// Người dùng tự đăng ký chỉ được chọn SideA hoặc SideB (không cho tự đăng ký Admin).
    /// </summary>
    [Required(ErrorMessage = "Vui lòng chọn vai trò tham gia.")]
    [RegularExpression("^(SideA|SideB)$", ErrorMessage = "Vai trò chỉ được chọn Bên A (SideA) hoặc Bên B (SideB).")]
    [Display(Name = "Vai trò tham gia")]
    public string Role { get; set; } = "SideA";
}

public class ProfileViewModel
{
    public int UserId { get; set; }

    [Display(Name = "Địa chỉ Email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
    [MaxLength(200)]
    [Display(Name = "Họ và tên")]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(255)]
    [Display(Name = "Tên tổ chức / doanh nghiệp")]
    public string? OrganizationName { get; set; }

    [RegularExpression(@"^$|^\d{10}(\d{3})?$", ErrorMessage = "Mã số thuế phải gồm đúng 10 hoặc 13 chữ số.")]
    [Display(Name = "Mã số thuế")]
    public string? TaxCode { get; set; }

    public string Role { get; set; } = string.Empty;
    public string PublicKeyXml { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int RelatedContractCount { get; set; }
}

public class ChangePasswordViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập mật khẩu hiện tại.")]
    [DataType(DataType.Password)]
    [Display(Name = "Mật khẩu hiện tại")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu mới.")]
    [MinLength(6, ErrorMessage = "Mật khẩu mới phải có ít nhất 6 ký tự.")]
    [DataType(DataType.Password)]
    [Display(Name = "Mật khẩu mới")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu mới.")]
    [Compare(nameof(NewPassword), ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    [DataType(DataType.Password)]
    [Display(Name = "Xác nhận mật khẩu mới")]
    public string ConfirmNewPassword { get; set; } = string.Empty;
}
