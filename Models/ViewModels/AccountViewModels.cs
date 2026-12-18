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

    [Required(ErrorMessage = "Vui lòng nhập mã số thuế hoặc số CCCD.")]
    [RegularExpression(@"^(\d{9}|\d{10}|\d{12}|\d{13})$", ErrorMessage = "Mã số thuế / Số CCCD phải gồm đúng 9, 10, 12 hoặc 13 chữ số.")]
    [Display(Name = "Mã số thuế / Số CCCD")]
    public string TaxCode { get; set; } = string.Empty;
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

    [RegularExpression(@"^$|^(\d{9}|\d{10}|\d{12}|\d{13})$", ErrorMessage = "Mã số thuế / Số CCCD phải gồm đúng 9, 10, 12 hoặc 13 chữ số.")]
    [Display(Name = "Mã số thuế / Số CCCD")]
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
