using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PatiRota.Web.Contracts;
using PatiRota.Web.Data;
using Xunit;

namespace PatiRota.Tests;

public sealed class VetDirectoryHttpTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // Follow the rendered links so a lost filter or a missing route value fails the test.
    private static string Link(string html, string path, params (string Key, int Id)[] values)
    {
        var links = Regex.Matches(html, @"<a\b[^>]*\bhref=""(/[^""]*)""", RegexOptions.IgnoreCase)
            .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))
            .Where(href => href.StartsWith(path + "?", StringComparison.OrdinalIgnoreCase));
        return Assert.Single(links, href =>
        {
            var query = QueryHelpers.ParseQuery(href[path.Length..]);
            return values.All(pair => query.TryGetValue(pair.Key, out var value) && value.ToString() == pair.Id.ToString());
        });
    }

    private static void AssertSelected(string html, string name, int id)
    {
        var select = Regex.Match(html, $@"<select\b[^>]*\bname=""{name}""[^>]*>(.*?)</select>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        Assert.True(select.Success, $"Missing select for {name}.");
        Assert.Matches($@"<option\b(?=[^>]*\bvalue=""{id}"")(?=[^>]*\bselected\b)[^>]*>", select.Groups[1].Value);
    }

    [Fact]
    public async Task Service_and_profile_links_preserve_the_filter_and_preselect_the_booking_form()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        var services = await owner.GetFromJsonAsync<ServiceDto[]>("/api/services");
        var dental = Assert.Single(services!, s => s.Name == "Diş sağlığı");
        var matches = await owner.GetFromJsonAsync<VetDto[]>($"/api/vets?serviceId={dental.Id}", Json);
        var vet = Assert.Single(matches!);
        Assert.Equal("Selin Arslan", vet.FullName);

        var catalog = await owner.GetStringAsync("/Services");
        var directoryUrl = Link(catalog, "/Vets", ("serviceId", dental.Id));
        var directory = await owner.GetStringAsync(directoryUrl);
        AssertSelected(directory, "serviceId", dental.Id);
        Assert.Contains(vet.FullName, directory);
        Assert.DoesNotContain("Emre Demir", directory);
        var profilePath = $"/Vets/Details/{vet.Id}";
        var profile = await owner.GetStringAsync(Link(directory, profilePath, ("serviceId", dental.Id)));
        Assert.Equal(directoryUrl, Link(profile, "/Vets", ("serviceId", dental.Id)));

        const string create = "/Appointments/Create";
        var both = await owner.GetStringAsync(Link(profile, create, ("serviceId", dental.Id), ("vetId", vet.Id)));
        AssertSelected(both, "ServiceId", dental.Id);
        AssertSelected(both, "VetId", vet.Id);
        var byService = await owner.GetStringAsync(Link(catalog, create, ("serviceId", dental.Id)));
        AssertSelected(byService, "ServiceId", dental.Id);
        var unfilteredProfile = await owner.GetStringAsync(profilePath);
        var byVet = await owner.GetStringAsync(Link(unfilteredProfile, create, ("vetId", vet.Id)));
        AssertSelected(byVet, "VetId", vet.Id);
    }

    [Fact]
    public async Task Invalid_filters_and_incompatible_or_foreign_booking_selections_are_rejected()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        var pets = await other.GetFromJsonAsync<PetDto[]>("/api/pets");
        var services = await owner.GetFromJsonAsync<ServiceDto[]>("/api/services");
        var dental = Assert.Single(services!, s => s.Name == "Diş sağlığı");
        var vets = await owner.GetFromJsonAsync<VetDto[]>("/api/vets", Json);
        var incompatible = Assert.Single(vets!, v => !v.ServiceIds.Contains(dental.Id));

        foreach (var url in new[]
        {
            "/Vets?serviceId=0", "/Vets?serviceId=abc", "/api/vets?serviceId=0",
            "/Appointments/Create?serviceId=0", "/Appointments/Create?vetId=abc", "/Appointments/Create?petId=-1",
            $"/Appointments/Create?serviceId={dental.Id}&vetId={incompatible.Id}"
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync(url)).StatusCode);
        foreach (var url in new[]
        {
            $"/Vets?serviceId={int.MaxValue}", $"/Appointments/Create?serviceId={int.MaxValue}",
            $"/Appointments/Create?vetId={int.MaxValue}", $"/Appointments/Create?petId={Assert.Single(pets!).Id}"
        })
            Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(url)).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<VetDto[]>($"/api/vets?serviceId={int.MaxValue}", Json))!);
    }

    [Fact]
    public async Task Only_admins_can_see_inactive_vets_and_services_in_the_directory()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var doctor = await app.AuthorizedAsync("selin@patirota.test");
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var hiddenService = await db.Services.SingleAsync(s => s.Name == "Diş sağlığı");
        var hiddenVet = await db.Veterinarians.SingleAsync(v => v.User.Email == "emre@patirota.test");
        hiddenService.IsActive = false;
        hiddenVet.IsActive = false;
        await db.SaveChangesAsync();

        var filtered = $"/api/vets?serviceId={hiddenService.Id}";
        var visible = Assert.Single((await admin.GetFromJsonAsync<VetDto[]>(filtered, Json))!);
        Assert.Contains(hiddenService.Id, visible.ServiceIds);
        Assert.Contains(hiddenService.Name, visible.ServiceNames);
        var hiddenProfile = $"/api/vets/{hiddenVet.Id}";
        var inactive = await admin.GetFromJsonAsync<VetDto>(hiddenProfile, Json);
        Assert.NotNull(inactive);
        Assert.False(inactive.IsActive);
        foreach (var client in new[] { owner, doctor })
        {
            Assert.Empty((await client.GetFromJsonAsync<VetDto[]>(filtered, Json))!);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(hiddenProfile)).StatusCode);
            var listed = Assert.Single((await client.GetFromJsonAsync<VetDto[]>("/api/vets", Json))!);
            var detail = await client.GetFromJsonAsync<VetDto>($"/api/vets/{visible.Id}", Json);
            Assert.NotNull(detail);
            foreach (var vet in new[] { listed, detail })
            {
                Assert.Equal(visible.Id, vet.Id);
                Assert.DoesNotContain(hiddenService.Id, vet.ServiceIds);
                Assert.DoesNotContain(hiddenService.Name, vet.ServiceNames);
                Assert.Contains("Genel muayene", vet.ServiceNames);
            }
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Vets?serviceId={hiddenService.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Vets/Details/{hiddenVet.Id}")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/Appointments/Create?serviceId={hiddenService.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/Appointments/Create?vetId={hiddenVet.Id}")).StatusCode);
    }
}
