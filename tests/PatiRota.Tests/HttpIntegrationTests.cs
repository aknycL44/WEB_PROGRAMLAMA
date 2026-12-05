using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PatiRota.Web.Data;
using PatiRota.Web.Models;
using PatiRota.Web.Services;
using Xunit;

namespace PatiRota.Tests;

// Run real authentication, authorization, MVC/API middleware and MCP transport against a fresh database.
internal sealed class ClinicWebApplication : WebApplicationFactory<Program>
{
    private readonly string databasePath = Path.Combine(Path.GetTempPath(), $"patirota-http-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        var connection = $"Data Source={databasePath};Default Timeout=5;Pooling=False";
        builder.UseSetting("ConnectionStrings:DefaultConnection", connection);
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureServices(services =>
        {
            // Each test host owns transient cryptographic keys; tests never write user-profile key rings.
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection));
        });
    }

    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public async Task<HttpClient> AuthorizedAsync(string email = "deniz@example.com", string password = "Pati123!")
    {
        var client = Browser();
        var response = await client.PostAsJsonAsync("/api/auth/token", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var token = await HttpIntegrationTests.Json(response);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("accessToken").GetString());
        return client;
    }

    public DateOnly FutureDay()
    {
        var day = Services.GetRequiredService<ClinicClock>().Today.AddDays(14);
        while (day.DayOfWeek == DayOfWeek.Sunday) day = day.AddDays(1);
        return day;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            if (File.Exists(databasePath + suffix)) File.Delete(databasePath + suffix);
    }
}

public sealed class HttpIntegrationTests
{
    internal static async Task<JsonElement> Json(HttpResponseMessage response)
        => (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync())).RootElement.Clone();

    private static async Task<JsonElement[]> GetArray(HttpClient client, string uri)
    {
        var response = await client.GetAsync(uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response)).EnumerateArray().ToArray();
    }

    private static async Task<JsonElement> Rpc(HttpClient client, string method, object arguments, int id = 1)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id, method, @params = arguments })
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
            body = string.Join("\n", body.Split('\n').Where(line => line.StartsWith("data:", StringComparison.Ordinal)).Select(line => line[5..].TrimStart()));
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static Task<JsonElement> Tool(HttpClient client, string name, object arguments)
        => Rpc(client, "tools/call", new { name, arguments });

    private static string ToolText(JsonElement response)
    {
        var result = response.GetProperty("result");
        return string.Join("\n", result.GetProperty("content").EnumerateArray()
            .Where(content => content.GetProperty("type").GetString() == "text")
            .Select(content => content.GetProperty("text").GetString()));
    }

    private static bool ToolError(JsonElement response) => response.GetProperty("result").TryGetProperty("isError", out var error) && error.GetBoolean();

    [Fact]
    public async Task Anonymous_API_and_MCP_return_401_and_MVC_redirects_to_login()
    {
        await using var app = new ClinicWebApplication();
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/pets")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" })).StatusCode);
        var page = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Contains("/Account/Login", page.Headers.Location!.OriginalString);
        using var invalid = new HttpRequestMessage(HttpMethod.Get, "/api/pets");
        invalid.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "invalid-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(invalid)).StatusCode);
    }

    [Fact]
    public async Task Bearer_authentication_preserves_owner_scope_and_admin_report_authorization()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        var ownPets = await GetArray(owner, "/api/pets");
        var otherPets = await GetArray(other, "/api/pets");
        Assert.NotEmpty(ownPets);
        Assert.NotEmpty(otherPets);
        Assert.Empty(ownPets.Select(p => p.GetProperty("id").GetInt32()).Intersect(otherPets.Select(p => p.GetProperty("id").GetInt32())));
        Assert.All(ownPets, pet =>
        {
            Assert.False(pet.TryGetProperty("owner", out _));
            Assert.False(pet.TryGetProperty("appointments", out _));
            Assert.False(pet.TryGetProperty("passwordHash", out _));
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/reports")).StatusCode);
        var denied = await owner.GetAsync($"/api/pets/{otherPets[0].GetProperty("id").GetInt32()}");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal(404, (await Json(denied)).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task API_pet_CRUD_returns_correct_codes_and_cannot_overwrite_another_owner()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        var invalid = await owner.PostAsJsonAsync("/api/pets", new { name = "", species = "Kedi", breed = "Tekir", birthDate = "2024-01-01", weight = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var input = new { name = "HTTP Boncuk", species = "Kedi", breed = "Tekir", birthDate = "2024-01-01", weight = 3.5m };
        var created = await owner.PostAsJsonAsync("/api/pets", input);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var pet = await Json(created);
        var resource = $"/api/pets/{pet.GetProperty("id").GetInt32()}";
        Assert.Equal(resource, created.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync(resource, input)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(resource)).StatusCode);
        var update = await owner.PutAsJsonAsync(resource, new { input.name, input.species, input.breed, input.birthDate, weight = 4.25m });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(4.25m, (await Json(update)).GetProperty("weight").GetDecimal());
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(resource)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(resource)).StatusCode);
    }

    [Fact]
    public async Task API_booking_conflicts_and_approval_use_the_same_domain_rules()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        var pet = (await GetArray(owner, "/api/pets"))[0];
        var service = (await GetArray(owner, "/api/services"))[0];
        var serviceId = service.GetProperty("id").GetInt32();
        var slot = (await GetArray(owner, $"/api/slots?serviceId={serviceId}&date={app.FutureDay():yyyy-MM-dd}"))[0];
        var input = new { petId = pet.GetProperty("id").GetInt32(), serviceId, vetId = slot.GetProperty("vetId").GetInt32(), startsAt = slot.GetProperty("startsAt").GetString() };
        var created = await owner.PostAsJsonAsync("/api/appointments", input);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var appointment = await Json(created);
        var uri = $"/api/appointments/{appointment.GetProperty("id").GetInt32()}";
        Assert.Equal("Pending", appointment.GetProperty("status").GetString());
        Assert.Equal(service.GetProperty("durationMinutes").GetInt32(), appointment.GetProperty("durationMinutes").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsJsonAsync("/api/appointments", input)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(uri)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync(uri, input)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(uri)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PatchAsJsonAsync(uri + "/status", new { status = "Approved" })).StatusCode);
        var approved = await admin.PatchAsJsonAsync(uri + "/status", new { status = "Approved" });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal("Approved", (await Json(approved)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task API_and_MCP_slot_search_respect_the_pet_and_authorized_editing_context()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        var petId = (await GetArray(owner, "/api/pets"))[0].GetProperty("id").GetInt32();
        var foreignPetId = (await GetArray(other, "/api/pets"))[0].GetProperty("id").GetInt32();
        var serviceId = Assert.Single(await GetArray(owner, "/api/services"), s => s.GetProperty("name").GetString() == "Genel muayene").GetProperty("id").GetInt32();
        var date = app.FutureDay().ToString("yyyy-MM-dd");
        var query = $"/api/slots?serviceId={serviceId}&date={date}";
        var initialSlots = await GetArray(owner, query);
        var slot = initialSlots[0];
        var vetId = slot.GetProperty("vetId").GetInt32();
        var startsAt = slot.GetProperty("startsAt").GetString();
        var otherVetId = initialSlots.First(s => s.GetProperty("vetId").GetInt32() != vetId).GetProperty("vetId").GetInt32();
        var created = await owner.PostAsJsonAsync("/api/appointments", new { petId, serviceId, vetId, startsAt });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var appointmentId = (await Json(created)).GetProperty("id").GetInt32();

        Assert.Contains(await GetArray(owner, query + $"&vetId={otherVetId}"), s => s.GetProperty("startsAt").GetString() == startsAt);
        Assert.DoesNotContain(await GetArray(owner, query + $"&vetId={otherVetId}&petId={petId}"), s => s.GetProperty("startsAt").GetString() == startsAt);
        Assert.Contains(await GetArray(owner, query + $"&vetId={vetId}&excludeAppointmentId={appointmentId}"), s => s.GetProperty("startsAt").GetString() == startsAt);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(query + $"&excludeAppointmentId={appointmentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(query + $"&petId={foreignPetId}")).StatusCode);

        var mcpSlots = await Tool(owner, "uygun_saatler", new { hizmetId = serviceId, tarih = date, hayvanId = petId, hekimId = otherVetId });
        Assert.False(ToolError(mcpSlots), ToolText(mcpSlots));
        var slots = JsonDocument.Parse(ToolText(mcpSlots)).RootElement;
        Assert.DoesNotContain(slots.EnumerateArray(), s => s.GetProperty("startsAt").GetString() == startsAt);
        Assert.True(ToolError(await Tool(owner, "uygun_saatler", new { hizmetId = serviceId, tarih = date, hayvanId = foreignPetId })));
    }

    [Fact]
    public async Task Vaccination_period_filters_match_between_API_and_MCP_and_keep_owner_scope()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        using var other = await app.AuthorizedAsync("ece@example.com");
        var today = app.Services.GetRequiredService<ClinicClock>().Today;
        const string petName = "Takvim test hastası";
        var petResponse = await owner.PostAsJsonAsync("/api/pets", new { name = petName, species = "Kedi", breed = "Tekir", birthDate = today.AddYears(-2), weight = 4 });
        Assert.Equal(HttpStatusCode.Created, petResponse.StatusCode);
        var petId = (await Json(petResponse)).GetProperty("id").GetInt32();
        var ids = new List<int>();
        foreach (var offset in new int?[] { -1, 0, 30, 31, null })
        {
            var created = await admin.PostAsJsonAsync("/api/vaccinations", new
            {
                petId, name = "Takvim kontrolü", givenOn = today.AddYears(-1),
                nextDueOn = offset.HasValue ? today.AddDays(offset.Value) : (DateOnly?)null
            });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            ids.Add((await Json(created)).GetProperty("id").GetInt32());
        }

        var periods = new[] { ("All", "tumu", ids.ToArray()), ("Upcoming", "yaklasan", new[] { ids[1], ids[2] }),
            ("Overdue", "geciken", new[] { ids[0] }), ("Unscheduled", "planlanmamis", new[] { ids[4] }) };
        foreach (var (period, donem, expected) in periods)
        {
            var apiRows = await GetArray(owner, $"/api/vaccinations?petId={petId}&period={period}");
            Assert.Equal(expected, apiRows.Select(v => v.GetProperty("id").GetInt32()).ToArray());
            var mcp = await Tool(owner, "asi_takvimi", new { hayvanAdi = petName, hayvanId = petId, donem });
            Assert.False(ToolError(mcp), ToolText(mcp));
            using var parsed = JsonDocument.Parse(ToolText(mcp));
            Assert.Equal(expected, parsed.RootElement.EnumerateArray().Select(v => v.GetProperty("id").GetInt32()).ToArray());
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/Vaccinations?petId={petId}&period={period}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/vaccinations?petId={petId}&period={period}")).StatusCode);
            Assert.DoesNotContain(await GetArray(other, $"/api/vaccinations?period={period}"), v => v.GetProperty("petId").GetInt32() == petId);
            Assert.True(ToolError(await Tool(other, "asi_takvimi", new { hayvanAdi = petName, hayvanId = petId, donem })));
        }
        // The original single-argument MCP call still returns the complete history.
        var original = await Tool(owner, "asi_takvimi", new { hayvanAdi = petName });
        Assert.False(ToolError(original), ToolText(original));
        using var all = JsonDocument.Parse(ToolText(original));
        Assert.Equal(5, all.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Invalid_vaccination_period_is_rejected_in_API_MVC_and_MCP()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        foreach (var period in new[] { "invalid", "999" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync($"/api/vaccinations?period={period}")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync($"/Vaccinations?period={period}")).StatusCode);
            Assert.True(ToolError(await Tool(owner, "asi_takvimi", new { hayvanAdi = "Pamuk", donem = period })));
        }
    }

    [Fact]
    public async Task Report_CSV_and_JSON_use_the_same_date_and_service_filters()
    {
        await using var app = new ClinicWebApplication();
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        var appointment = (await GetArray(admin, "/api/appointments")).First(a => a.GetProperty("status").GetString() == "Completed");
        var serviceId = appointment.GetProperty("serviceId").GetInt32();
        var date = appointment.GetProperty("startsAt").GetString()![..10];
        var query = $"?from={date}&to={date}&serviceId={serviceId}";
        var row = Assert.Single(await GetArray(admin, "/api/reports" + query));
        var export = await admin.GetAsync("/api/reports/export" + query);
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("text/csv", export.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", export.Content.Headers.ContentType?.CharSet);
        Assert.Equal("attachment", export.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("patirota-hizmet-raporu.csv", export.Content.Headers.ContentDisposition?.ToString());
        Assert.True(export.Headers.CacheControl?.NoStore);
        var bytes = await export.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3));
        using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(new MemoryStream(bytes), Encoding.UTF8)
        { TextFieldType = Microsoft.VisualBasic.FileIO.FieldType.Delimited, HasFieldsEnclosedInQuotes = true };
        parser.SetDelimiters(";");
        Assert.Equal(new[] { "Hizmet", "Toplam randevu", "Tamamlanan", "Gelir (TRY)" }, parser.ReadFields());
        Assert.Equal(new[] { row.GetProperty("serviceName").GetString(), row.GetProperty("appointmentCount").ToString(),
            row.GetProperty("completedCount").ToString(), row.GetProperty("revenue").GetDecimal().ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("tr-TR")) }, parser.ReadFields());
        Assert.True(parser.EndOfData);
    }

    [Fact]
    public async Task Report_export_requires_admin_and_rejects_invalid_filters()
    {
        await using var app = new ClinicWebApplication();
        using var anonymous = app.Browser();
        using var owner = await app.AuthorizedAsync();
        using var vet = await app.AuthorizedAsync("selin@patirota.test");
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/reports/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/reports/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await vet.GetAsync("/api/reports/export")).StatusCode);
        foreach (var route in new[] { "/api/reports", "/api/reports/export" })
        {
            foreach (var query in new[] { "?serviceId=0", "?serviceId=-1", "?serviceId=invalid", "?from=not-a-date", "?from=2030-02-01&to=2030-01-01" })
                Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(route + query)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(route + "?serviceId=999999")).StatusCode);
        }
    }

    [Fact]
    public async Task Pet_health_API_MCP_and_MVC_share_owner_scope_and_expose_read_only_tool()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        using var anonymous = app.Browser();
        var petId = (await GetArray(owner, "/api/pets")).First(p => p.GetProperty("name").GetString() == "Pamuk").GetProperty("id").GetInt32();
        var response = await owner.GetAsync($"/api/pets/{petId}/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var health = await Json(response);
        Assert.Equal(petId, health.GetProperty("pet").GetProperty("id").GetInt32());
        Assert.NotEmpty(health.GetProperty("appointments").EnumerateArray());
        Assert.All(health.GetProperty("appointments").EnumerateArray(), a => Assert.Equal(petId, a.GetProperty("petId").GetInt32()));
        Assert.All(health.GetProperty("vaccinations").EnumerateArray(), v => Assert.Equal(petId, v.GetProperty("petId").GetInt32()));
        Assert.True(DateTime.TryParse(health.GetProperty("generatedAt").GetString(), out _));
        var tool = await Tool(owner, "saglik_ozeti", new { hayvanId = petId });
        Assert.False(ToolError(tool), ToolText(tool));
        using var parsed = JsonDocument.Parse(ToolText(tool));
        foreach (var property in new[] { "pet", "appointments", "vaccinations" })
            Assert.True(JsonElement.DeepEquals(health.GetProperty(property), parsed.RootElement.GetProperty(property)), $"REST/MCP differ in {property}.");
        var tools = (await Rpc(owner, "tools/list", new { })).GetProperty("result").GetProperty("tools");
        var listed = Assert.Single(tools.EnumerateArray(), t => t.GetProperty("name").GetString() == "saglik_ozeti");
        Assert.True(listed.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        foreach (var route in new[] { $"/api/pets/{petId}/health", $"/Pets/Details/{petId}", $"/Pets/HealthReport/{petId}" })
        {
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(route)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(route)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/pets/{petId}/health")).StatusCode);
        Assert.True(ToolError(await Tool(other, "saglik_ozeti", new { hayvanId = petId })));
        Assert.True(ToolError(await Tool(owner, "saglik_ozeti", new { hayvanId = 999999 })));
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/Pets/HealthReport/999999")).StatusCode);
    }

    [Fact]
    public async Task Pet_health_limits_vet_notes_and_print_encodes_clinical_text_and_unplanned_doses()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var vet = await app.AuthorizedAsync("selin@patirota.test");
        const string privateNote = "HEKIM_2_NOTU <script>window.healthInjected=true</script>\nİkinci satır";
        int petId, vetId;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var ownVisit = await db.Appointments.FirstAsync(a => a.Pet.Name == "Pamuk" && a.Status == AppointmentStatus.Completed);
            petId = ownVisit.PetId; vetId = ownVisit.VetId;
            var otherVetId = await db.Veterinarians.Where(v => v.Id != vetId).Select(v => v.Id).FirstAsync();
            db.Appointments.Add(new Appointment
            {
                PetId = petId, VetId = otherVetId, ServiceId = ownVisit.ServiceId,
                StartsAt = ownVisit.StartsAt.AddHours(2), EndsAt = ownVisit.EndsAt.AddHours(2),
                DurationMinutes = ownVisit.DurationMinutes, Fee = ownVisit.Fee,
                Status = AppointmentStatus.Completed, ExamNote = privateNote
            });
            db.Vaccinations.Add(new Vaccination { PetId = petId, Name = "Tarihsiz örnek aşı", GivenOn = DateOnly.FromDateTime(ownVisit.StartsAt), NextDueOn = null });
            await db.SaveChangesAsync();
        }
        var health = await Json(await vet.GetAsync($"/api/pets/{petId}/health"));
        Assert.NotEmpty(health.GetProperty("appointments").EnumerateArray());
        Assert.All(health.GetProperty("appointments").EnumerateArray(), a => Assert.Equal(vetId, a.GetProperty("vetId").GetInt32()));
        var tool = await Tool(vet, "saglik_ozeti", new { hayvanId = petId });
        Assert.False(ToolError(tool), ToolText(tool));
        using var parsed = JsonDocument.Parse(ToolText(tool));
        var unplanned = Assert.Single(parsed.RootElement.GetProperty("vaccinations").EnumerateArray(), v => v.GetProperty("name").GetString() == "Tarihsiz örnek aşı");
        Assert.Equal(JsonValueKind.Null, unplanned.GetProperty("nextDueOn").ValueKind);
        Assert.DoesNotContain("HEKIM_2_NOTU", ToolText(tool));
        Assert.DoesNotContain("HEKIM_2_NOTU", await vet.GetStringAsync($"/Pets/HealthReport/{petId}"));
        var print = await owner.GetAsync($"/Pets/HealthReport/{petId}");
        Assert.Equal(HttpStatusCode.OK, print.StatusCode);
        Assert.True(print.Headers.CacheControl?.NoStore);
        var html = await print.Content.ReadAsStringAsync();
        Assert.Contains("HEKIM_2_NOTU", html);
        Assert.DoesNotContain("<script>window.healthInjected=true</script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("Planlanmadı", WebUtility.HtmlDecode(html));
        Assert.DoesNotContain("Tek doz", WebUtility.HtmlDecode(html));
        var profile = WebUtility.HtmlDecode(await owner.GetStringAsync($"/Pets/Details/{petId}"));
        Assert.Contains("Planlanmadı", profile);
        Assert.DoesNotContain("Tek doz", profile);
    }

    [Fact]
    public async Task Appointment_search_pages_only_visible_rows_and_preserves_the_legacy_array()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        var original = await GetArray(owner, "/api/appointments");
        Assert.True(original.Length > 1);
        var seen = new List<int>();
        for (var page = 1; page <= original.Length; page++)
        {
            var response = await owner.GetAsync($"/api/appointments/search?page={page}&pageSize=1");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var result = await Json(response);
            Assert.Equal(original.Length, result.GetProperty("totalCount").GetInt32());
            Assert.Equal(original.Length, result.GetProperty("totalPages").GetInt32());
            Assert.Equal(page, result.GetProperty("page").GetInt32());
            seen.Add(Assert.Single(result.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt32());
        }
        Assert.Equal(original.Select(a => a.GetProperty("id").GetInt32()), seen);
        Assert.Equal(seen.Count, seen.Distinct().Count());
        var chosen = original.First(a => a.GetProperty("status").GetString() == "Completed");
        var petId = chosen.GetProperty("petId").GetInt32();
        var date = chosen.GetProperty("startsAt").GetString()![..10];
        var filters = $"petId={petId}&status=Completed&date={date}&serviceId={chosen.GetProperty("serviceId")}&vetId={chosen.GetProperty("vetId")}&pageSize=1";
        var filtered = await Json(await owner.GetAsync("/api/appointments/search?" + filters));
        Assert.Equal(chosen.GetProperty("id").GetInt32(), Assert.Single(filtered.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt32());
        Assert.Equal(1, filtered.GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/Appointments?" + filters)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/appointments/search?" + filters)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/Appointments?" + filters)).StatusCode);
        Assert.Equal(original.Length, (await GetArray(owner, "/api/appointments")).Length);
    }

    [Fact]
    public async Task Appointment_search_validates_MVC_and_API_queries_and_handles_empty_or_large_pages()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var anonymous = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/appointments/search")).StatusCode);
        foreach (var route in new[] { "/api/appointments/search", "/Appointments" })
            foreach (var query in new[] { "page=0", "page=-1", "page=2147483648", "pageSize=0", "pageSize=51", "status=invalid", "status=999", "date=not-a-date", "petId=0", "serviceId=-1", "vetId=0" })
                Assert.Equal(HttpStatusCode.BadRequest, (await owner.GetAsync(route + "?" + query)).StatusCode);
        var empty = await Json(await owner.GetAsync("/api/appointments/search?serviceId=2147483647&page=2147483647"));
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        Assert.Equal(0, empty.GetProperty("totalCount").GetInt32());
        Assert.Equal(0, empty.GetProperty("totalPages").GetInt32());
        Assert.Equal(1, empty.GetProperty("page").GetInt32());
        var all = await GetArray(owner, "/api/appointments");
        var last = await Json(await owner.GetAsync("/api/appointments/search?page=2147483647&pageSize=1"));
        Assert.Equal(all.Length, last.GetProperty("page").GetInt32());
        Assert.Equal(all.Last().GetProperty("id").GetInt32(), Assert.Single(last.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Vet_can_filter_cancelled_history_with_inactive_service_without_gaining_health_access()
    {
        await using var app = new ClinicWebApplication();
        using var vet = await app.AuthorizedAsync("selin@patirota.test");
        int petId, serviceId, appointmentId;
        const string historicalService = "Pasif geçmiş hizmeti";
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            petId = await db.Pets.Where(p => p.Name == "Luna").Select(p => p.Id).SingleAsync();
            var vetId = await db.Veterinarians.Where(v => v.User.Email == "selin@patirota.test").Select(v => v.Id).SingleAsync();
            var service = await db.Services.FirstAsync(s => s.Name == "Cerrahi değerlendirme");
            service.IsActive = false; service.Name = historicalService; serviceId = service.Id;
            var start = app.Services.GetRequiredService<ClinicClock>().Today.AddDays(-2).ToDateTime(new TimeOnly(10, 0));
            var appointment = new Appointment { PetId = petId, VetId = vetId, ServiceId = serviceId, StartsAt = start,
                EndsAt = start.AddMinutes(30), DurationMinutes = 30, Fee = 50, Status = AppointmentStatus.Cancelled };
            db.Appointments.Add(appointment); await db.SaveChangesAsync(); appointmentId = appointment.Id;
        }
        var query = $"?petId={petId}&serviceId={serviceId}&status=Cancelled";
        var result = await Json(await vet.GetAsync("/api/appointments/search" + query));
        Assert.Equal(appointmentId, Assert.Single(result.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt32());
        var html = WebUtility.HtmlDecode(await vet.GetStringAsync("/Appointments" + query));
        Assert.Contains("Luna", html);
        Assert.Contains(historicalService, html);
        Assert.Equal(HttpStatusCode.NotFound, (await vet.GetAsync($"/api/pets/{petId}/health")).StatusCode);
    }

    [Fact]
    public async Task Cookie_authenticated_writes_need_antiforgery_and_cookie_alone_cannot_authorize_MCP()
    {
        await using var app = new ClinicWebApplication();
        using var browser = app.Browser();
        var loginPage = await browser.GetStringAsync("/Account/Login");
        var match = Regex.Match(loginPage, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase);
        Assert.True(match.Success, "The login form must include an antiforgery token.");
        var login = await browser.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = "deniz@example.com", ["Password"] = "Pati123!", ["__RequestVerificationToken"] = WebUtility.HtmlDecode(match.Groups[1].Value)
        }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/pets")).StatusCode);
        var payload = new { name = "CSRF", species = "Kedi", breed = "Tekir", birthDate = "2024-01-01", weight = 3.5m };
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsJsonAsync("/api/pets", payload)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" })).StatusCode);
    }

    [Fact]
    public async Task Public_registration_assigns_owner_role_even_when_form_contains_an_admin_role()
    {
        await using var app = new ClinicWebApplication();
        using var browser = app.Browser();
        var registerPage = await browser.GetStringAsync("/Account/Register");
        var match = Regex.Match(registerPage, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase);
        Assert.True(match.Success);
        var register = await browser.PostAsync("/Account/Register", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["FullName"] = "Yeni Üye", ["Email"] = "new-owner@example.com", ["Password"] = "Pati123!",
            ["ConfirmPassword"] = "Pati123!", ["Role"] = "Admin", ["__RequestVerificationToken"] = WebUtility.HtmlDecode(match.Groups[1].Value)
        }));
        Assert.Equal(HttpStatusCode.Redirect, register.StatusCode);
        using var registered = await app.AuthorizedAsync("new-owner@example.com");
        Assert.Empty(await GetArray(registered, "/api/pets"));
        Assert.Equal(HttpStatusCode.Forbidden, (await registered.GetAsync("/api/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await registered.PostAsJsonAsync("/api/services", new { name = "Yetkisiz", durationMinutes = 30, price = 50 })).StatusCode);
    }

    [Fact]
    public async Task MCP_lists_tools_and_returns_only_the_authenticated_owners_animals()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        var initialized = await Rpc(owner, "initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "PatiRota integration test", version = "1.0.0" } });
        Assert.True(initialized.GetProperty("result").TryGetProperty("serverInfo", out _));
        var listed = await Rpc(owner, "tools/list", new { });
        var tools = listed.GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        Assert.Contains(tools, t => t.GetProperty("name").GetString() == "uygun_saatler");
        Assert.Contains(tools, t => t.GetProperty("name").GetString() == "asi_takvimi");
        Assert.Contains(tools, t => t.GetProperty("name").GetString() == "randevu_olustur");
        var mine = await Tool(owner, "hayvanlarim", new { });
        Assert.False(ToolError(mine));
        var ownPets = await GetArray(owner, "/api/pets");
        var otherPets = await GetArray(other, "/api/pets");
        var text = ToolText(mine);
        foreach (var pet in ownPets) Assert.Contains(pet.GetProperty("name").GetString()!, text);
        foreach (var pet in otherPets) Assert.DoesNotContain(pet.GetProperty("name").GetString()!, text);
        var malformed = await Tool(owner, "uygun_saatler", new { hizmetId = 1, tarih = "tarih-değil" });
        Assert.True(ToolError(malformed));
    }

    [Fact]
    public async Task MCP_booking_writes_pending_record_and_rejects_duplicate_and_foreign_pet()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        var petId = (await GetArray(owner, "/api/pets"))[0].GetProperty("id").GetInt32();
        var foreignId = (await GetArray(other, "/api/pets"))[0].GetProperty("id").GetInt32();
        var serviceId = (await GetArray(owner, "/api/services"))[0].GetProperty("id").GetInt32();
        var slot = (await GetArray(owner, $"/api/slots?serviceId={serviceId}&date={app.FutureDay():yyyy-MM-dd}"))[0];
        var args = new { hayvanId = petId, hizmetId = serviceId, hekimId = slot.GetProperty("vetId").GetInt32(), tarihSaat = slot.GetProperty("startsAt").GetString() };
        var created = await Tool(owner, "randevu_olustur", args);
        Assert.False(ToolError(created), ToolText(created));
        var saved = Assert.Single(await GetArray(owner, "/api/appointments"), a =>
            a.GetProperty("petId").GetInt32() == petId && a.GetProperty("startsAt").GetString() == args.tarihSaat);
        Assert.Equal("Pending", saved.GetProperty("status").GetString());
        var historyUrl = $"/api/appointments/{saved.GetProperty("id")}/history";
        var history = Assert.Single(await GetArray(owner, historyUrl));
        Assert.Equal("Created", history.GetProperty("action").GetString());
        Assert.Equal("Uye", history.GetProperty("actorRole").GetString());
        var conflict = await Tool(owner, "randevu_olustur", args);
        Assert.True(ToolError(conflict));
        var foreign = await Tool(owner, "randevu_olustur", new { hayvanId = foreignId, args.hizmetId, args.hekimId, args.tarihSaat });
        Assert.True(ToolError(foreign));
        Assert.Single(await GetArray(owner, "/api/appointments"), a => a.GetProperty("startsAt").GetString() == args.tarihSaat);
        Assert.Single(await GetArray(owner, historyUrl));
    }
}
