using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PatiRota.Web.Data;
using Xunit;

namespace PatiRota.Tests;

public sealed class AppointmentHistoryHttpTests
{
    private static async Task<JsonElement> History(HttpClient client, int id)
    {
        var response = await client.GetAsync($"/api/appointments/{id}/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return await HttpIntegrationTests.Json(response);
    }

    private static async Task<(int PetId, int ServiceId, int VetId)> Ids(ClinicWebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (await db.Pets.Where(p => p.Name == "Pamuk").Select(p => p.Id).SingleAsync(),
            await db.Services.Where(s => s.Name == "Genel muayene").Select(s => s.Id).SingleAsync(),
            await db.Veterinarians.Where(v => v.User.Email == "selin@patirota.test").Select(v => v.Id).SingleAsync());
    }

    [Fact]
    public async Task History_HTTP_contract_authorization_and_MVC_encoding_match_committed_operations()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        using var vet = await app.AuthorizedAsync("selin@patirota.test");
        using var anonymous = app.Browser();
        const string actorName = "<script>window.historyInjected=1</script>";
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.Users.SingleAsync(u => u.Email == "deniz@example.com")).FullName = actorName;
            await db.SaveChangesAsync();
        }
        var ids = await Ids(app);
        var start = app.FutureDay().ToDateTime(new TimeOnly(10, 0));
        var created = await owner.PostAsJsonAsync("/api/appointments", new { ids.PetId, ids.ServiceId, ids.VetId, StartsAt = start });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await HttpIntegrationTests.Json(created)).GetProperty("id").GetInt32();
        var entry = Assert.Single((await History(owner, id)).EnumerateArray());
        Assert.Equal("Created", entry.GetProperty("action").GetString());
        Assert.Equal(actorName, entry.GetProperty("actorName").GetString());
        Assert.Equal("Uye", entry.GetProperty("actorRole").GetString());
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("previousStatus").ValueKind);
        Assert.Equal(TimeSpan.FromHours(3), entry.GetProperty("occurredAt").GetDateTimeOffset().Offset);
        foreach (var privateField in new[] { "ownerId", "vetUserId", "examNote", "appointment", "actorId" })
            Assert.False(entry.TryGetProperty(privateField, out _));
        var mvc = await owner.GetAsync($"/Appointments/Details/{id}");
        Assert.Equal(HttpStatusCode.OK, mvc.StatusCode);
        Assert.True(mvc.Headers.CacheControl?.NoStore);
        var html = await mvc.Content.ReadAsStringAsync();
        Assert.Contains(actorName, WebUtility.HtmlDecode(html));
        Assert.DoesNotContain(actorName, html);
        Assert.Contains("appointment-history-entry", html);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/appointments/{id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/appointments/{id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Appointments/Details/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/appointments/2147483647/history")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await vet.PatchAsJsonAsync($"/api/appointments/{id}/status", new { status = "Approved" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await vet.PatchAsJsonAsync($"/api/appointments/{id}/status", new { status = "Approved" })).StatusCode);
        var approved = (await History(owner, id)).EnumerateArray().ToArray();
        Assert.Equal(2, approved.Length);
        Assert.Equal("StatusChanged", approved[0].GetProperty("action").GetString());
        Assert.Equal("Pending", approved[0].GetProperty("previousStatus").GetString());
        Assert.Equal("Approved", approved[0].GetProperty("status").GetString());
        Assert.Equal("Veteriner", approved[0].GetProperty("actorRole").GetString());
    }

    [Fact]
    public async Task Reassignment_through_HTTP_limits_history_to_the_new_participants_event_scope()
    {
        await using var app = new ClinicWebApplication();
        using var owner = await app.AuthorizedAsync();
        using var other = await app.AuthorizedAsync("ece@example.com");
        using var oldVet = await app.AuthorizedAsync("selin@patirota.test");
        using var newVet = await app.AuthorizedAsync("emre@patirota.test");
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        var ids = await Ids(app);
        var start = app.FutureDay().ToDateTime(new TimeOnly(10, 0));
        var response = await owner.PostAsJsonAsync("/api/appointments", new { ids.PetId, ids.ServiceId, ids.VetId, StartsAt = start });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await HttpIntegrationTests.Json(response)).GetProperty("id").GetInt32();
        int newPetId, newVetId;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            newPetId = await db.Pets.Where(p => p.Name == "Luna").Select(p => p.Id).SingleAsync();
            newVetId = await db.Veterinarians.Where(v => v.User.Email == "emre@patirota.test").Select(v => v.Id).SingleAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/appointments/{id}",
            new { PetId = newPetId, ids.ServiceId, VetId = newVetId, StartsAt = start.AddHours(1) })).StatusCode);
        var visible = Assert.Single((await History(other, id)).EnumerateArray());
        Assert.Equal("Rescheduled", visible.GetProperty("action").GetString());
        Assert.Equal("Luna", visible.GetProperty("petName").GetString());
        Assert.Equal("Admin", visible.GetProperty("actorRole").GetString());
        Assert.Single((await History(newVet, id)).EnumerateArray());
        Assert.Equal(2, (await History(admin, id)).GetArrayLength());
        foreach (var client in new[] { owner, oldVet })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/appointments/{id}/history")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Appointments/Details/{id}")).StatusCode);
        }
        var html = WebUtility.HtmlDecode(await other.GetStringAsync($"/Appointments/Details/{id}"));
        Assert.DoesNotContain("Pamuk", html);
        Assert.DoesNotContain("Deniz Yılmaz", html);
        Assert.DoesNotContain("Selin Arslan", html);
        Assert.Contains("Randevu yeniden planlandı", html);
    }
}
