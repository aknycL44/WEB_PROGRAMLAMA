using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PatiRota.Web.Data;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class PasswordChangeTests
{
    private const string ChangeUrl = "/Account/ChangePassword";
    private const string NewPassword = "YeniPati456!";

    private static string Antiforgery(string html)
    {
        var match = Regex.Match(html, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase);
        Assert.True(match.Success, "The form must provide an antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static async Task Login(HttpClient browser, string email = "deniz@example.com", string password = "Pati123!", bool rememberMe = false)
    {
        var html = await browser.GetStringAsync("/Account/Login");
        var response = await browser.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email, ["Password"] = password, ["RememberMe"] = rememberMe.ToString(),
            ["__RequestVerificationToken"] = Antiforgery(html)
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    private static async Task<HttpResponseMessage> Change(HttpClient browser, string current, string next = NewPassword,
        string? confirm = null, Dictionary<string, string>? extras = null)
    {
        var page = await browser.GetAsync(ChangeUrl);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.True(page.Headers.CacheControl?.NoStore);
        var fields = new Dictionary<string, string>
        {
            ["CurrentPassword"] = current, ["NewPassword"] = next, ["ConfirmPassword"] = confirm ?? next,
            ["__RequestVerificationToken"] = Antiforgery(await page.Content.ReadAsStringAsync())
        };
        if (extras is not null)
            foreach (var field in extras) fields[field.Key] = field.Value;
        return await browser.PostAsync(ChangeUrl, new FormUrlEncodedContent(fields));
    }

    private sealed record AccountSnapshot(string Id, string PasswordHash, string SecurityStamp, string[] Roles);

    private static async Task<AccountSnapshot> Snapshot(ClinicWebApplication app, string email)
    {
        using var scope = app.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        return new(user.Id, user.PasswordHash!, user.SecurityStamp!, (await users.GetRolesAsync(user)).Order().ToArray());
    }

    private static void AssertBlankPasswordFields(string html)
    {
        foreach (var field in new[] { "CurrentPassword", "NewPassword", "ConfirmPassword" })
        {
            var input = Regex.Match(html, $"<input\\b(?=[^>]*\\bname=\"{field}\")[^>]*>", RegexOptions.IgnoreCase);
            Assert.True(input.Success, $"Expected password input {field}.");
            Assert.Contains("type=\"password\"", input.Value);
            var value = Regex.Match(input.Value, "\\bvalue=\"([^\"]*)\"", RegexOptions.IgnoreCase);
            Assert.True(!value.Success || value.Groups[1].Value.Length == 0, $"Do not return submitted passwords in {field}.");
        }
    }

    [Theory]
    [InlineData("deniz@example.com", "Pati123!", AppRoles.Uye, true)]
    [InlineData("selin@patirota.test", "Pati123!", AppRoles.Veteriner, false)]
    [InlineData("b241200034@sakarya.edu.tr", "sau", AppRoles.Admin, true)]
    public async Task Every_role_can_change_only_its_own_password_and_keep_its_current_session(
        string email, string previousPassword, string role, bool rememberMe)
    {
        await using var app = new ClinicWebApplication();
        using var browser = app.Browser();
        await Login(browser, email, previousPassword, rememberMe);
        var before = await Snapshot(app, email);
        var otherBefore = await Snapshot(app, "ece@example.com");

        // Extra identity/role fields must not select a different user or grant a new role.
        var response = await Change(browser, previousPassword, extras: new()
        {
            ["UserId"] = otherBefore.Id, ["Email"] = "ece@example.com", ["Role"] = AppRoles.Admin
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ChangeUrl, response.Headers.Location?.OriginalString);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var refreshedCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith("PatiRota.Session=", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(rememberMe, refreshedCookie.Contains("expires=", StringComparison.OrdinalIgnoreCase));
        var page = await browser.GetAsync(ChangeUrl);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.True(page.Headers.CacheControl?.NoStore);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("notice-success", html);
        AssertBlankPasswordFields(html);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).StatusCode);

        var after = await Snapshot(app, email);
        var otherAfter = await Snapshot(app, "ece@example.com");
        Assert.NotEqual(before.PasswordHash, after.PasswordHash);
        Assert.NotEqual(before.SecurityStamp, after.SecurityStamp);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(new[] { role }, after.Roles);
        Assert.Equal(otherBefore.PasswordHash, otherAfter.PasswordHash);
        Assert.Equal(otherBefore.SecurityStamp, otherAfter.SecurityStamp);
        Assert.Equal(otherBefore.Roles, otherAfter.Roles);

        using var fresh = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await fresh.PostAsJsonAsync("/api/auth/token", new { email, password = previousPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await fresh.PostAsJsonAsync("/api/auth/token", new { email, password = NewPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await fresh.PostAsJsonAsync("/api/auth/token", new { email = "ece@example.com", password = "Pati123!" })).StatusCode);
    }

    [Fact]
    public async Task Anonymous_and_bearer_only_clients_must_sign_in_through_the_browser()
    {
        await using var app = new ClinicWebApplication();
        using var anonymous = app.Browser();
        using var bearer = await app.AuthorizedAsync();
        var before = await Snapshot(app, "deniz@example.com");
        foreach (var client in new[] { anonymous, bearer })
        {
            var get = await client.GetAsync(ChangeUrl);
            Assert.Equal(HttpStatusCode.Redirect, get.StatusCode);
            Assert.Contains("/Account/Login", get.Headers.Location!.OriginalString);
            var post = await client.PostAsync(ChangeUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["CurrentPassword"] = "Pati123!", ["NewPassword"] = NewPassword, ["ConfirmPassword"] = NewPassword
            }));
            Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
            Assert.Contains("/Account/Login", post.Headers.Location!.OriginalString);
        }
        Assert.Equal(before.PasswordHash, (await Snapshot(app, "deniz@example.com")).PasswordHash);
    }

    [Fact]
    public async Task Missing_and_invalid_antiforgery_tokens_cannot_change_the_password()
    {
        await using var app = new ClinicWebApplication();
        using var browser = app.Browser();
        await Login(browser);
        var before = await Snapshot(app, "deniz@example.com");
        foreach (var token in new[] { "", "invalid-antiforgery-token" })
        {
            var response = await browser.PostAsync(ChangeUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["CurrentPassword"] = "Pati123!", ["NewPassword"] = NewPassword,
                ["ConfirmPassword"] = NewPassword, ["__RequestVerificationToken"] = token
            }));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        var after = await Snapshot(app, "deniz@example.com");
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        Assert.Equal(before.SecurityStamp, after.SecurityStamp);
    }

    [Fact]
    public async Task Invalid_passwords_leave_credentials_unchanged_and_do_not_echo_input_values()
    {
        await using var app = new ClinicWebApplication();
        using var browser = app.Browser();
        await Login(browser);
        var before = await Snapshot(app, "deniz@example.com");
        foreach (var input in new[]
        {
            (Current: "Yanlis123!", Next: NewPassword, Confirm: NewPassword),
            (Current: "Pati123!", Next: "abcdefgh", Confirm: "abcdefgh"),
            (Current: "Pati123!", Next: NewPassword, Confirm: "Farkli456!"),
            (Current: "Pati123!", Next: "Pati123!", Confirm: "Pati123!"),
            (Current: "Pati123!", Next: "Kisa1!", Confirm: "Kisa1!"),
            (Current: "", Next: NewPassword, Confirm: NewPassword),
            (Current: new string('X', 101), Next: NewPassword, Confirm: NewPassword),
            (Current: "Pati123!", Next: new string('X', 101) + "a1!", Confirm: new string('X', 101) + "a1!")
        })
        {
            var response = await Change(browser, input.Current, input.Next, input.Confirm);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var html = await response.Content.ReadAsStringAsync();
            Assert.Matches("validation-summary-errors|field-validation-error", html);
            AssertBlankPasswordFields(html);
            Assert.Equal(before.PasswordHash, (await Snapshot(app, "deniz@example.com")).PasswordHash);
        }
        Assert.Equal(before.SecurityStamp, (await Snapshot(app, "deniz@example.com")).SecurityStamp);
    }

    [Fact]
    public async Task Five_wrong_current_password_attempts_lock_the_account_and_end_this_browser_session()
    {
        await using var app = new ClinicWebApplication();
        using var browser = app.Browser();
        await Login(browser);
        var before = await Snapshot(app, "deniz@example.com");
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var response = await Change(browser, "Yanlis123!");
            if (attempt < 5) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            else
            {
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                Assert.Contains("/Account/Login", response.Headers.Location!.OriginalString);
            }
        }
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync(ChangeUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/pets")).StatusCode);
        using var fresh = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await fresh.PostAsJsonAsync("/api/auth/token", new { email = "deniz@example.com", password = "Pati123!" })).StatusCode);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var locked = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "deniz@example.com");
        Assert.True(locked.LockoutEnd > DateTimeOffset.UtcNow);
        Assert.Equal(before.PasswordHash, locked.PasswordHash);
    }
}
