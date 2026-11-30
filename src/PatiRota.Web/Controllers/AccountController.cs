using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;

namespace PatiRota.Web.Controllers;

public sealed class AccountController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn) : Controller
{
    [HttpGet, AllowAnonymous]
    public IActionResult Login(string? returnUrl = null) => View(new LoginInput { ReturnUrl = returnUrl });

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginInput input)
    {
        if (!ModelState.IsValid) return View(input);
        var result = await signIn.PasswordSignInAsync(input.Email.Trim(), input.Password, input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded) return LocalRedirect(Url.IsLocalUrl(input.ReturnUrl) ? input.ReturnUrl! : "/");
        ModelState.AddModelError("", result.IsLockedOut ? "Çok fazla deneme yapıldı. 5 dakika sonra tekrar deneyin." : "E-posta veya şifre hatalı.");
        return View(input);
    }

    [HttpGet, AllowAnonymous]
    public IActionResult Register() => View(new RegisterInput());

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterInput input)
    {
        if (!ModelState.IsValid) return View(input);
        var user = new ApplicationUser { UserName = input.Email.Trim(), Email = input.Email.Trim(), FullName = input.FullName.Trim() };
        var result = await users.CreateAsync(user, input.Password);
        if (result.Succeeded)
        {
            var role = await users.AddToRoleAsync(user, AppRoles.Uye);
            if (!role.Succeeded) { await users.DeleteAsync(user); throw new InvalidOperationException("Üye rolü atanamadı."); }
            await signIn.SignInAsync(user, false);
            return RedirectToAction("Index", "Home");
        }
        foreach (var error in result.Errors) ModelState.AddModelError("", TranslateError(error));
        return View(input);
    }

    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet, Authorize]
    public IActionResult Token() => View();

    [HttpGet, Authorize(Roles = AppRoles.Admin)]
    public IActionResult CreateVeterinarian() => View(new RegisterInput());

    [HttpPost, Authorize(Roles = AppRoles.Admin), ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateVeterinarian(RegisterInput input)
    {
        if (!ModelState.IsValid) return View(input);
        var user = new ApplicationUser { UserName = input.Email.Trim(), Email = input.Email.Trim(), FullName = input.FullName.Trim() };
        var result = await users.CreateAsync(user, input.Password);
        if (result.Succeeded)
        {
            var role = await users.AddToRoleAsync(user, AppRoles.Veteriner);
            if (!role.Succeeded) { await users.DeleteAsync(user); throw new InvalidOperationException("Veteriner rolü atanamadı."); }
            TempData["Success"] = "Veteriner hesabı oluşturuldu. Şimdi hekimin hizmetlerini ve çalışma saatlerini tanımlayın.";
            return RedirectToAction("Create", "Vets");
        }
        foreach (var error in result.Errors) ModelState.AddModelError("", TranslateError(error));
        return View(input);
    }

    [HttpGet]
    public IActionResult AccessDenied() { Response.StatusCode = 403; return View(); }

    // Issues bearer tokens only: this endpoint never changes a browser's cookie session.
    [HttpPost("/api/auth/token"), AllowAnonymous]
    public async Task<IActionResult> ApiToken([FromBody] LoginInput input)
    {
        Response.Headers.CacheControl = "no-store";
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var user = await users.FindByEmailAsync(input.Email.Trim());
        if (user is null) return Unauthorized(new ProblemDetails { Status = 401, Title = "E-posta veya şifre hatalı." });
        var result = await signIn.CheckPasswordSignInAsync(user, input.Password, lockoutOnFailure: true);
        if (!result.Succeeded) return Unauthorized(new ProblemDetails { Status = 401, Title = "Giriş başarısız. Bilgilerinizi kontrol edin veya kilit süresinin dolmasını bekleyin." });
        return SignIn(await signIn.CreateUserPrincipalAsync(user), IdentityConstants.BearerScheme);
    }

    private static string TranslateError(IdentityError error) => error.Code switch
    {
        "DuplicateUserName" or "DuplicateEmail" => "Bu e-posta adresi zaten kayıtlı.",
        "PasswordTooShort" => "Şifreniz en az 8 karakter olmalıdır.",
        "PasswordRequiresNonAlphanumeric" => "Şifreniz en az bir özel karakter içermelidir.",
        "PasswordRequiresDigit" => "Şifreniz en az bir rakam içermelidir.",
        "PasswordRequiresUpper" => "Şifreniz en az bir büyük harf içermelidir.",
        "PasswordRequiresLower" => "Şifreniz en az bir küçük harf içermelidir.",
        _ => "Bilgilerinizi kontrol ederek tekrar deneyin."
    };
}
