using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class ServiceConsistencyTests
{
    private static PetInput PetEdit(PetDto pet, DateOnly birthDate) => new()
    {
        OwnerId = pet.OwnerId, Name = "Güncellenmiş ad", Species = pet.Species,
        Breed = pet.Breed, BirthDate = birthDate, Weight = 5.25m
    };

    [Theory]
    [InlineData("owner-1", AppRoles.Uye)]
    [InlineData("admin", AppRoles.Admin)]
    public async Task Birth_date_cannot_move_after_an_existing_vaccination_and_failed_edit_changes_nothing(string userId, string role)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var service = h.As(userId, role);
        var before = await service.GetPetAsync(1);
        var vaccineBefore = await h.Db().Vaccinations.AsNoTracking().SingleAsync(v => v.Id == 1);

        var error = await Assert.ThrowsAsync<ClinicException>(() => service.SavePetAsync(1,
            PetEdit(before, vaccineBefore.GivenOn.AddDays(1))));

        Assert.Equal(409, error.StatusCode);
        Assert.Contains("aşı", error.Message);
        Assert.Equal(before, await h.As(userId, role).GetPetAsync(1));
        var vaccineAfter = await h.Db().Vaccinations.AsNoTracking().SingleAsync(v => v.Id == 1);
        Assert.Equal(vaccineBefore.GivenOn, vaccineAfter.GivenOn);
        Assert.Equal(vaccineBefore.NextDueOn, vaccineAfter.NextDueOn);
    }

    [Fact]
    public async Task Birth_date_on_the_vaccination_day_is_allowed()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var pet = await h.As().GetPetAsync(1);
        var vaccinationDay = (await h.Db().Vaccinations.SingleAsync(v => v.Id == 1)).GivenOn;

        var saved = await h.As().SavePetAsync(1, PetEdit(pet, vaccinationDay));

        Assert.Equal(vaccinationDay, saved.BirthDate);
        Assert.Equal("Güncellenmiş ad", saved.Name);
    }

    [Theory]
    [InlineData("owner-1", AppRoles.Uye)]
    [InlineData("admin", AppRoles.Admin)]
    public async Task Birth_date_cannot_move_after_a_completed_examination_and_failed_edit_changes_nothing(string userId, string role)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var appointment = await Visit(h, AppointmentStatus.Completed);
        var before = await h.As(userId, role).GetPetAsync(3);

        var error = await Assert.ThrowsAsync<ClinicException>(() => h.As(userId, role).SavePetAsync(3,
            PetEdit(before, DateOnly.FromDateTime(appointment.StartsAt).AddDays(1))));

        Assert.Equal(409, error.StatusCode);
        Assert.Contains("muayene", error.Message);
        Assert.Equal(before, await h.As(userId, role).GetPetAsync(3));
        Assert.Equal(appointment, await h.As().GetAppointmentAsync(appointment.Id));
    }

    [Theory]
    [InlineData(AppointmentStatus.Approved)]
    [InlineData(AppointmentStatus.Completed)]
    public async Task Birth_date_on_the_visit_day_is_allowed(AppointmentStatus status)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var appointment = await Visit(h, status);
        var day = DateOnly.FromDateTime(appointment.StartsAt);

        var saved = await h.As().SavePetAsync(3, PetEdit(await h.As().GetPetAsync(3), day));

        Assert.Equal(day, saved.BirthDate);
        Assert.Equal(status, (await h.As().GetAppointmentAsync(appointment.Id)).Status);
    }

    [Fact]
    public async Task Birth_edit_cannot_invalidate_an_approved_visit_awaiting_its_exam_note()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var visit = await Visit(h, AppointmentStatus.Approved);
        var before = await h.As().GetPetAsync(3);
        var dayAfter = DateOnly.FromDateTime(visit.StartsAt).AddDays(1);

        var error = await Assert.ThrowsAsync<ClinicException>(() => h.As().SavePetAsync(3, PetEdit(before, dayAfter)));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal(before, await h.As().GetPetAsync(3));
        var completed = await h.As("vet-1", AppRoles.Veteriner)
            .ChangeAppointmentStatusAsync(visit.Id, AppointmentStatus.Completed, "Kontrol yapıldı.");
        Assert.Equal(AppointmentStatus.Completed, completed.Status);
    }

    [Fact]
    public async Task A_legacy_visit_before_birth_cannot_be_completed_until_the_birth_date_is_corrected()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var visit = await Visit(h, AppointmentStatus.Approved);
        var day = DateOnly.FromDateTime(visit.StartsAt);
        var db = h.Db();
        var pet = await db.Pets.SingleAsync(p => p.Id == visit.PetId);
        pet.BirthDate = day.AddDays(1);
        await db.SaveChangesAsync();
        var historyBefore = await h.As().GetAppointmentHistoryAsync(visit.Id);

        var error = await Assert.ThrowsAsync<ClinicException>(() => h.As("vet-1", AppRoles.Veteriner)
            .ChangeAppointmentStatusAsync(visit.Id, AppointmentStatus.Completed, "Kaydedilmemeli."));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal(visit, await h.As().GetAppointmentAsync(visit.Id));
        Assert.Equal(historyBefore, await h.As().GetAppointmentHistoryAsync(visit.Id));
        await h.As().SavePetAsync(visit.PetId, PetEdit(await h.As().GetPetAsync(visit.PetId), day));
        var completed = await h.As("vet-1", AppRoles.Veteriner)
            .ChangeAppointmentStatusAsync(visit.Id, AppointmentStatus.Completed, "Tarih düzeltildi.");
        Assert.Equal(AppointmentStatus.Completed, completed.Status);
    }

    [Theory]
    [InlineData(AppointmentStatus.Cancelled)]
    [InlineData(AppointmentStatus.Rejected)]
    public async Task A_cancelled_or_rejected_visit_does_not_count_as_an_examination(AppointmentStatus status)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var appointment = await Visit(h, status);
        var day = DateOnly.FromDateTime(appointment.StartsAt).AddDays(1);

        var saved = await h.As().SavePetAsync(3, PetEdit(await h.As().GetPetAsync(3), day));

        Assert.Equal(day, saved.BirthDate);
        Assert.Equal(status, (await h.As().GetAppointmentAsync(appointment.Id)).Status);
    }

    [Theory]
    [InlineData("owner-2", AppRoles.Uye, 404)]
    [InlineData("vet-1", AppRoles.Veteriner, 403)]
    public async Task Birth_date_checks_do_not_expand_pet_edit_permissions(string userId, string role, int expectedStatus)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var before = await h.As().GetPetAsync(1);

        var error = await Assert.ThrowsAsync<ClinicException>(() => h.As(userId, role).SavePetAsync(1,
            PetEdit(before, new(2029, 1, 2))));

        Assert.Equal(expectedStatus, error.StatusCode);
        Assert.Equal(before, await h.As().GetPetAsync(1));
    }

    [Theory]
    [InlineData(2030, 1, 7)]
    [InlineData(2032, 2, 29)]
    public async Task A_slot_later_in_the_day_on_the_one_year_boundary_can_be_booked(int year, int month, int day)
    {
        await using var h = await ClinicHarness.CreateAsync();
        h.Clock.UtcNow = new(year, month, day, 5, 0, 0, TimeSpan.Zero); // 08:00 Istanbul.
        var lastDay = new DateOnly(year, month, day).AddYears(1);
        var slots = await h.As().GetSlotsAsync(1, lastDay, vetId: 1, petId: 3);
        var lastSlot = slots.Last();
        Assert.Equal(lastDay.ToDateTime(new TimeOnly(17, 30)), lastSlot.StartsAt);

        var booked = await h.As().CreateAppointmentAsync(new()
        {
            PetId = 3, ServiceId = 1, VetId = lastSlot.VetId, StartsAt = lastSlot.StartsAt
        });

        Assert.Equal(lastSlot.StartsAt, booked.StartsAt);
        Assert.Equal(lastSlot.EndsAt, booked.EndsAt);
        Assert.Equal(AppointmentStatus.Pending, booked.Status);
    }

    [Fact]
    public async Task The_day_after_the_one_year_boundary_is_rejected_by_slots_and_booking()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var beyond = new DateOnly(2031, 1, 8);

        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() =>
            h.As().GetSlotsAsync(1, beyond, vetId: 1, petId: 3))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() =>
            h.As().CreateAppointmentAsync(new()
            {
                PetId = 3, ServiceId = 1, VetId = 1, StartsAt = beyond.ToDateTime(new TimeOnly(9, 0))
            }))).StatusCode);
        Assert.Empty(await h.Db().Appointments.ToListAsync());
        Assert.Empty(await h.Db().AppointmentHistoryEntries.ToListAsync());
    }

    private static async Task<AppointmentDto> Visit(ClinicHarness h, AppointmentStatus status)
    {
        var appointment = await h.As().CreateAppointmentAsync(new()
        {
            PetId = 3, ServiceId = 1, VetId = 1, StartsAt = ClinicHarness.FutureStart
        });
        var vet = h.As("vet-1", AppRoles.Veteriner);
        if (status == AppointmentStatus.Completed)
            await vet.ChangeAppointmentStatusAsync(appointment.Id, AppointmentStatus.Approved);
        else
            await vet.ChangeAppointmentStatusAsync(appointment.Id, status);
        h.Clock.UtcNow = new(2030, 1, 9, 5, 0, 0, TimeSpan.Zero);
        return status == AppointmentStatus.Completed
            ? await vet.ChangeAppointmentStatusAsync(appointment.Id, status, "Muayene tamamlandı.")
            : await h.As().GetAppointmentAsync(appointment.Id);
    }
}
