using System.ComponentModel.DataAnnotations;

namespace PatiRota.Web.Contracts;

public class LoginInput
{
    [Required(ErrorMessage = "E-posta adresinizi girin."), EmailAddress, Display(Name = "E-posta adresi")]
    public string Email { get; set; } = "";
    [Required(ErrorMessage = "Şifrenizi girin."), DataType(DataType.Password), Display(Name = "Şifre")]
    public string Password { get; set; } = "";
    [Display(Name = "Beni hatırla")]
    public bool RememberMe { get; set; }
    public string? ReturnUrl { get; set; }
}

public sealed class RegisterInput
{
    [Required, StringLength(150), Display(Name = "Ad soyad")]
    public string FullName { get; set; } = "";
    [Required, EmailAddress, Display(Name = "E-posta adresi")]
    public string Email { get; set; } = "";
    [Required, StringLength(100, MinimumLength = 8), DataType(DataType.Password), Display(Name = "Şifre")]
    public string Password { get; set; } = "";
    [Required, Compare(nameof(Password), ErrorMessage = "Şifreler eşleşmiyor."), DataType(DataType.Password), Display(Name = "Şifre tekrar")]
    public string ConfirmPassword { get; set; } = "";
}

public sealed class ChangePasswordInput
{
    [Required(ErrorMessage = "Mevcut şifrenizi girin."), StringLength(100), DataType(DataType.Password), Display(Name = "Mevcut şifre")]
    public string CurrentPassword { get; set; } = "";
    [Required(ErrorMessage = "Yeni şifrenizi girin."),
     StringLength(100, MinimumLength = 8, ErrorMessage = "Yeni şifre 8–100 karakter arasında olmalıdır."),
     DataType(DataType.Password), Display(Name = "Yeni şifre")]
    public string NewPassword { get; set; } = "";
    [Required(ErrorMessage = "Yeni şifrenizi tekrar girin."), StringLength(100),
     Compare(nameof(NewPassword), ErrorMessage = "Yeni şifreler eşleşmiyor."),
     DataType(DataType.Password), Display(Name = "Yeni şifre tekrar")]
    public string ConfirmPassword { get; set; } = "";
}
