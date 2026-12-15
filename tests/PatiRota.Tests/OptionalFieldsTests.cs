using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PatiRota.Web.Contracts;
using Xunit;

namespace PatiRota.Tests;

public sealed class OptionalFieldsTests
{
    private static async Task<HttpResponseMessage> PostForm(HttpClient client, string url, List<KeyValuePair<string, string>> fields)
    {
        var page = await client.GetStringAsync(url);
        var token = Regex.Match(page, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase);
        Assert.True(token.Success);
        fields.Add(new("__RequestVerificationToken", WebUtility.HtmlDecode(token.Groups[1].Value)));
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(url, content);
    }

    [Fact]
    public async Task Service_description_can_be_empty_in_forms_and_null_in_JSON_but_has_a_length_limit()
    {
        await using var app = new ClinicWebApplication();
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        using var form = await PostForm(admin, "/Services/Create",
            [new("Name", "Form hizmeti"), new("Description", ""), new("DurationMinutes", "30"), new("Price", "100")]);
        Assert.Equal(HttpStatusCode.Redirect, form.StatusCode);
        using var api = await admin.PostAsJsonAsync("/api/services", new { name = "API hizmeti", description = (string?)null });
        Assert.Equal(HttpStatusCode.Created, api.StatusCode);
        var services = (await admin.GetFromJsonAsync<ServiceDto[]>("/api/services"))!;
        Assert.Equal("", Assert.Single(services, s => s.Name == "Form hizmeti").Description);
        Assert.Equal("", Assert.Single(services, s => s.Name == "API hizmeti").Description);

        using var invalid = await PostForm(admin, "/Services/Create",
            [new("Name", "Uzun açıklama"), new("Description", new string('a', 1001))]);
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Contains("Açıklama en fazla 1000 karakter olabilir.", WebUtility.HtmlDecode(await invalid.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Vet_biography_can_be_cleared_in_forms_and_JSON_but_has_a_length_limit()
    {
        await using var app = new ClinicWebApplication();
        using var admin = await app.AuthorizedAsync("b241200034@sakarya.edu.tr", "sau");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var vet = (await admin.GetFromJsonAsync<VetDto[]>("/api/vets", options))!.First();
        var url = $"/api/vets/{vet.Id}";
        var input = (await admin.GetFromJsonAsync<VetInput>(url, options))!;
        input.Biography = null;
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(url, input)).StatusCode);
        Assert.Equal("", (await admin.GetFromJsonAsync<VetDto>(url, options))!.Biography);
        input.Biography = new string('a', 2000);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(url, input)).StatusCode);
        input.Biography += "a";
        using var invalid = await admin.PutAsJsonAsync(url, input);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = (await HttpIntegrationTests.Json(invalid)).GetProperty("errors");
        Assert.Equal("Hakkında alanı en fazla 2000 karakter olabilir.", errors.GetProperty("Biography")[0].GetString());

        List<KeyValuePair<string, string>> fields =
        [
            new("UserId", vet.UserId), new("FullName", vet.FullName), new("Specialty", vet.Specialty),
            new("Biography", ""), new("IsActive", vet.IsActive.ToString())
        ];
        foreach (var id in vet.ServiceIds) fields.Add(new("ServiceIds", id.ToString(CultureInfo.InvariantCulture)));
        for (var i = 0; i < vet.Availability.Count; i++)
        {
            var shift = vet.Availability[i];
            fields.Add(new($"Availability[{i}].DayOfWeek", shift.DayOfWeek.ToString()));
            fields.Add(new($"Availability[{i}].StartTime", shift.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture)));
            fields.Add(new($"Availability[{i}].EndTime", shift.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture)));
        }
        using var form = await PostForm(admin, $"/Vets/Edit/{vet.Id}", fields);
        Assert.Equal(HttpStatusCode.Redirect, form.StatusCode);
        Assert.Equal("", (await admin.GetFromJsonAsync<VetDto>(url, options))!.Biography);
    }
}
