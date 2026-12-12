using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PatiRota.Web.Contracts;
using PatiRota.Web.Services;
using Xunit;

namespace PatiRota.Tests;

public sealed class ConsistencyHttpTests
{
    private static async Task<(PetDto Pet, DateOnly GivenOn)> PatientWithVaccination(
        ClinicWebApplication app, HttpClient owner, HttpClient admin)
    {
        var today = app.Services.GetRequiredService<ClinicClock>().Today;
        var created = await owner.PostAsJsonAsync("/api/pets", new PetInput
        {
            Name = "Tarih kontrol hastası", Species = "Kedi", Breed = "Tekir",
            BirthDate = today.AddYears(-2), Weight = 3.5m
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var pet = await created.Content.ReadFromJsonAsync<PetDto>();
        Assert.NotNull(pet);
        var givenOn = today.AddDays(-3);
        var vaccination = await admin.PostAsJsonAsync("/api/vaccinations", new VaccinationInput
        {
            PetId = pet.Id, Name = "Tarih kontrol aşısı", GivenOn = givenOn,
            NextDueOn = today.AddMonths(6)
        });
        Assert.Equal(HttpStatusCode.Created, vaccination.StatusCode);
        return (pet, givenOn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Owner_and_admin_cannot_move_birth_after_health_records_or_partially_update_the_pet(bool asAdmin)
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        using var other = await app.AuthorizedAsync("ece@example.com");
        var (before, givenOn) = await PatientWithVaccination(app, owner, admin);
        var resource = $"/api/pets/{before.Id}";
        var input = new PetInput
        {
            OwnerId = before.OwnerId, Name = "Kaydedilmemesi gereken ad", Species = "Köpek",
            Breed = "Melez", BirthDate = givenOn.AddDays(1), Weight = 8.25m
        };

        var denied = await other.PutAsJsonAsync(resource, input);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        var rejected = await (asAdmin ? admin : owner).PutAsJsonAsync(resource, input);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        var problem = await HttpIntegrationTests.Json(rejected);
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
        Assert.Contains("doğum", problem.GetProperty("title").GetString()!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, await owner.GetFromJsonAsync<PetDto>(resource));

        input.BirthDate = givenOn;
        var accepted = await (asAdmin ? admin : owner).PutAsJsonAsync(resource, input);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var after = await accepted.Content.ReadFromJsonAsync<PetDto>();
        Assert.NotNull(after);
        Assert.Equal(givenOn, after.BirthDate);
        Assert.Equal(input.Name, after.Name);
        Assert.Equal(input.Weight, after.Weight);
        Assert.Equal(before.OwnerId, after.OwnerId);
        var vaccines = await owner.GetFromJsonAsync<List<VaccinationDto>>($"/api/vaccinations?petId={before.Id}");
        Assert.Equal(givenOn, Assert.Single(vaccines!).GivenOn);
    }

    [Fact]
    public async Task MVC_birth_date_conflict_returns_the_edit_form_with_an_error_and_preserves_stored_data()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        using var browser = app.Browser();
        var (before, givenOn) = await PatientWithVaccination(app, owner, admin);
        var loginPage = await browser.GetStringAsync("/Account/Login");
        var login = await browser.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = "deniz@example.com", ["Password"] = "Pati123!",
            ["__RequestVerificationToken"] = Antiforgery(loginPage)
        }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var editUrl = $"/Pets/Edit/{before.Id}";
        var editPage = await browser.GetStringAsync(editUrl);
        var response = await browser.PostAsync(editUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Name"] = "Kaydedilmemesi gereken form adı", ["Species"] = before.Species,
            ["Breed"] = before.Breed, ["Weight"] = "9.25",
            ["BirthDate"] = givenOn.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["__RequestVerificationToken"] = Antiforgery(editPage)
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("validation-summary-errors", html);
        Assert.Contains("doğum", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("notice-success", html);
        Assert.Equal(before, await owner.GetFromJsonAsync<PetDto>($"/api/pets/{before.Id}"));
    }

    private static string Antiforgery(string html)
    {
        var match = Regex.Match(html, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase);
        Assert.True(match.Success, "The form must provide an antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }
}
