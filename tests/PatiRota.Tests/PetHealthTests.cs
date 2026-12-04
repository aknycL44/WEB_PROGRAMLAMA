using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class PetHealthTests
{
    private static Appointment Visit(int id, int petId, int vetId, DateTime start,
        AppointmentStatus status = AppointmentStatus.Completed, string? note = null) => new()
    {
        Id = id, PetId = petId, VetId = vetId, ServiceId = 1,
        StartsAt = start, EndsAt = start.AddMinutes(30), DurationMinutes = 30, Fee = 500,
        Status = status, ExamNote = note, CreatedAtUtc = new(2030, 1, 1, 5, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public async Task Owner_gets_only_the_selected_pets_history_with_deterministic_ordering()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        db.Appointments.AddRange(
            Visit(10, 1, 1, new(2030, 1, 9, 10, 0, 0), AppointmentStatus.Pending),
            Visit(11, 1, 2, new(2030, 1, 8, 10, 0, 0), AppointmentStatus.Approved),
            Visit(12, 1, 1, new(2030, 1, 6, 10, 0, 0), AppointmentStatus.Rejected),
            Visit(13, 1, 1, new(2030, 1, 5, 10, 0, 0), note: "Muayene notu"),
            Visit(14, 1, 1, new(2030, 1, 5, 10, 0, 0), AppointmentStatus.Cancelled),
            Visit(20, 3, 1, new(2030, 1, 10, 10, 0, 0), note: "Diğer kendi hayvanı"),
            Visit(21, 2, 2, new(2030, 1, 10, 11, 0, 0), note: "Başka sahip"));
        db.Vaccinations.AddRange(
            new Vaccination { Id = 10, PetId = 1, Name = "Aşı A", GivenOn = new(2029, 12, 1) },
            new Vaccination { Id = 11, PetId = 1, Name = "Aşı B", GivenOn = new(2029, 12, 1), NextDueOn = new(2030, 12, 1) },
            new Vaccination { Id = 12, PetId = 3, Name = "Diğer hayvan aşısı", GivenOn = new(2029, 12, 2) });
        await db.SaveChangesAsync();

        var health = await h.As().GetPetHealthAsync(1);

        Assert.Equal(1, health.Pet.Id);
        Assert.Equal("Pamuk", health.Pet.Name);
        Assert.Equal("owner-1", health.Pet.OwnerId);
        Assert.Equal(new[] { 10, 11, 12, 14, 13 }, health.Appointments.Select(a => a.Id).ToArray());
        Assert.All(health.Appointments, a => Assert.Equal(1, a.PetId));
        Assert.Equal(new[] { 10, 11, 1 }, health.Vaccinations.Select(v => v.Id).ToArray());
        Assert.All(health.Vaccinations, v => Assert.Equal(1, v.PetId));
    }

    [Fact]
    public async Task Veterinarians_see_only_their_own_visits_while_owner_and_admin_see_both()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        db.Appointments.AddRange(
            Visit(10, 1, 1, new(2030, 1, 5, 10, 0, 0), note: "Selin'in muayene notu"),
            Visit(11, 1, 2, new(2030, 1, 6, 10, 0, 0), note: "Emre'nin muayene notu"));
        await db.SaveChangesAsync();

        var firstVet = await h.As("vet-1", AppRoles.Veteriner).GetPetHealthAsync(1);
        var firstVisit = Assert.Single(firstVet.Appointments);
        Assert.Equal(10, firstVisit.Id);
        Assert.Equal("Selin'in muayene notu", firstVisit.ExamNote);
        Assert.Equal(1, Assert.Single(firstVet.Vaccinations).PetId);

        var secondVet = await h.As("vet-2", AppRoles.Veteriner).GetPetHealthAsync(1);
        Assert.Equal("Emre'nin muayene notu", Assert.Single(secondVet.Appointments).ExamNote);
        var owner = await h.As().GetPetHealthAsync(1);
        var admin = await h.As("admin", AppRoles.Admin).GetPetHealthAsync(1);
        Assert.Equal(new[] { 11, 10 }, owner.Appointments.Select(a => a.Id).ToArray());
        Assert.Equal(owner.Appointments, admin.Appointments);
    }

    [Theory]
    [InlineData(AppointmentStatus.Cancelled)]
    [InlineData(AppointmentStatus.Rejected)]
    public async Task A_cancelled_or_rejected_relationship_does_not_grant_health_record_access(AppointmentStatus status)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        db.Appointments.AddRange(
            Visit(10, 1, 1, new(2030, 1, 8, 10, 0, 0), status),
            Visit(11, 3, 1, new(2030, 1, 8, 11, 0, 0), AppointmentStatus.Pending));
        await db.SaveChangesAsync();

        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() =>
            h.As("vet-1", AppRoles.Veteriner).GetPetHealthAsync(1))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() =>
            h.As("vet-2", AppRoles.Veteriner).GetPetHealthAsync(1))).StatusCode);
        Assert.Equal(status, Assert.Single((await h.As().GetPetHealthAsync(1)).Appointments).Status);
        Assert.Equal(3, (await h.As("vet-1", AppRoles.Veteriner).GetPetHealthAsync(3)).Pet.Id);
    }

    [Fact]
    public async Task Foreign_and_missing_pets_are_not_found_but_admin_can_read_either_owner()
    {
        await using var h = await ClinicHarness.CreateAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetPetHealthAsync(2))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As("owner-2").GetPetHealthAsync(1))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetPetHealthAsync(999))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As("admin", AppRoles.Admin).GetPetHealthAsync(999))).StatusCode);
        Assert.Equal("owner-1", (await h.As("admin", AppRoles.Admin).GetPetHealthAsync(1)).Pet.OwnerId);
        Assert.Equal("owner-2", (await h.As("admin", AppRoles.Admin).GetPetHealthAsync(2)).Pet.OwnerId);
    }

    [Fact]
    public async Task New_owned_pet_returns_empty_history_and_a_current_Istanbul_timestamp()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var pet = await h.As().SavePetAsync(null, new PetInput
        { Name = "Boncuk", Species = "Kedi", Breed = "Tekir", BirthDate = new(2029, 1, 1), Weight = 2.5m });

        var first = await h.As().GetPetHealthAsync(pet.Id);
        Assert.Equal(pet, first.Pet);
        Assert.Empty(first.Appointments);
        Assert.Empty(first.Vaccinations);
        Assert.Equal(new DateTime(2030, 1, 7, 8, 0, 0), first.GeneratedAt);
        Assert.Equal(DateTimeKind.Unspecified, first.GeneratedAt.Kind);

        h.Clock.UtcNow = new(2030, 1, 7, 22, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTime(2030, 1, 8, 1, 0, 0), (await h.As().GetPetHealthAsync(pet.Id)).GeneratedAt);
    }

    [Fact]
    public async Task Reading_health_preserves_unplanned_dates_and_does_not_modify_saved_records()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        var vaccine = await db.Vaccinations.SingleAsync(v => v.Id == 1);
        vaccine.NextDueOn = null;
        vaccine.Notes = "Sonraki doz tarihi henüz belirlenmedi.";
        db.Appointments.Add(Visit(10, 1, 1, new(2030, 1, 5, 10, 0, 0), note: "Kaydedilmiş bulgular\nTakip notu"));
        await db.SaveChangesAsync();
        var before = await Snapshot(h);

        var health = await h.As().GetPetHealthAsync(1);
        Assert.Null(Assert.Single(health.Vaccinations).NextDueOn);
        Assert.Equal(vaccine.Notes, health.Vaccinations[0].Notes);
        Assert.Equal("Kaydedilmiş bulgular\nTakip notu", Assert.Single(health.Appointments).ExamNote);
        await h.As("vet-1", AppRoles.Veteriner).GetPetHealthAsync(1);
        await h.As("admin", AppRoles.Admin).GetPetHealthAsync(1);

        Assert.Equal(before, await Snapshot(h));
    }

    private static async Task<string> Snapshot(ClinicHarness h)
    {
        var db = h.Db();
        return JsonSerializer.Serialize(new
        {
            Pets = await db.Pets.AsNoTracking().OrderBy(p => p.Id)
                .Select(p => new { p.Id, p.OwnerId, p.Name, p.Species, p.Breed, p.BirthDate, p.Weight }).ToListAsync(),
            Appointments = await db.Appointments.AsNoTracking().OrderBy(a => a.Id)
                .Select(a => new { a.Id, a.PetId, a.VetId, a.ServiceId, a.StartsAt, a.EndsAt, a.DurationMinutes, a.Fee, a.Status, a.ExamNote, a.CreatedAtUtc }).ToListAsync(),
            Vaccinations = await db.Vaccinations.AsNoTracking().OrderBy(v => v.Id)
                .Select(v => new { v.Id, v.PetId, v.Name, v.GivenOn, v.NextDueOn, v.Notes }).ToListAsync()
        });
    }
}
