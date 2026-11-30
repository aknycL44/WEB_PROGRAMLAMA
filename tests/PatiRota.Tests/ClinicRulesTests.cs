using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class ClinicRulesTests
{
    private static AppointmentInput Booking(int petId = 1, int vetId = 1, int serviceId = 1, DateTime? start = null) =>
        new() { PetId = petId, VetId = vetId, ServiceId = serviceId, StartsAt = start ?? ClinicHarness.FutureStart };

    [Fact]
    public async Task Owner_cannot_read_or_change_another_owners_pet_by_id()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var ownPets = await h.As().GetPetsAsync();
        Assert.Equal(new[] { 1, 3 }, ownPets.Select(x => x.Id).Order().ToArray());
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetPetAsync(2))).StatusCode);
        var mutation = new PetInput { Name = "Değiştirildi", Species = "Kedi", Breed = "Tekir", BirthDate = new(2024, 1, 1), Weight = 4 };
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().SavePetAsync(2, mutation))).StatusCode);
        Assert.Equal("Luna", (await h.Db().Pets.SingleAsync(p => p.Id == 2)).Name);
    }

    [Fact]
    public async Task Owner_cannot_spoof_pet_owner_during_creation()
    {
        await using var h = await ClinicHarness.CreateAsync();
        try
        {
            var result = await h.As().SavePetAsync(null, new PetInput
            {
                OwnerId = "owner-2", Name = "Boncuk", Species = "Kedi", Breed = "Tekir", BirthDate = new(2025, 1, 1), Weight = 4
            });
            Assert.Equal("owner-1", result.OwnerId);
        }
        catch (ClinicException ex)
        {
            Assert.Equal(403, ex.StatusCode);
        }
        Assert.Equal(1, await h.Db().Pets.CountAsync(x => x.OwnerId == "owner-2"));
    }

    [Fact]
    public async Task Vaccination_history_is_scoped_and_owner_cannot_write_clinical_data()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var history = await h.As().GetVaccinationsAsync();
        Assert.Single(history);
        Assert.Equal(1, history[0].PetId);
        Assert.Equal(403, (await Assert.ThrowsAsync<ClinicException>(() => h.As().SaveVaccinationAsync(null,
            new VaccinationInput { PetId = 1, Name = "Kuduz", GivenOn = new(2030, 1, 1) }))).StatusCode);
        Assert.Equal(403, (await Assert.ThrowsAsync<ClinicException>(() => h.As().DeleteVaccinationAsync(1))).StatusCode);
    }

    [Fact]
    public async Task Booking_another_owners_pet_is_rejected_without_creating_a_record()
    {
        await using var h = await ClinicHarness.CreateAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().CreateAppointmentAsync(Booking(petId: 2)))).StatusCode);
        Assert.Empty(await h.Db().Appointments.ToListAsync());
    }

    [Fact]
    public async Task Booking_saves_pending_status_and_immutable_duration_and_price_snapshots()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var booked = await h.As().CreateAppointmentAsync(Booking(serviceId: 2));
        Assert.Equal(AppointmentStatus.Pending, booked.Status);
        Assert.Equal(60, booked.DurationMinutes);
        Assert.Equal(900m, booked.Fee);
        Assert.Equal(booked.StartsAt.AddHours(1), booked.EndsAt);
        await h.As("admin", AppRoles.Admin).SaveServiceAsync(2,
            new ServiceInput { Name = "Bakım", DurationMinutes = 90, Price = 1500 });
        var saved = await h.As().GetAppointmentAsync(booked.Id);
        Assert.Equal(60, saved.DurationMinutes);
        Assert.Equal(900m, saved.Fee);
    }

    [Fact]
    public async Task Entire_service_duration_blocks_overlaps_and_adjacent_booking_is_allowed()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await h.As().CreateAppointmentAsync(Booking(serviceId: 2));
        var overlap = await Assert.ThrowsAsync<ClinicException>(() => h.As().CreateAppointmentAsync(
            Booking(petId: 3, start: ClinicHarness.FutureStart.AddMinutes(45))));
        Assert.Equal(409, overlap.StatusCode);
        var adjacent = await h.As().CreateAppointmentAsync(Booking(petId: 3, start: ClinicHarness.FutureStart.AddHours(1)));
        Assert.Equal(ClinicHarness.FutureStart.AddHours(1), adjacent.StartsAt);
    }

    [Fact]
    public async Task Same_pet_cannot_be_booked_with_two_vets_at_the_same_time()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await h.As().CreateAppointmentAsync(Booking());
        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As().CreateAppointmentAsync(Booking(vetId: 2)))).StatusCode);
    }

    [Fact]
    public async Task Concurrent_identical_bookings_commit_exactly_one_record()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var firstService = h.As();
        var secondService = h.As();
        static async Task<int> Attempt(Func<Task<AppointmentDto>> create)
        {
            try { await create(); return 201; }
            catch (ClinicException ex) { return ex.StatusCode; }
        }
        var results = await Task.WhenAll(
            Task.Run(() => Attempt(() => firstService.CreateAppointmentAsync(Booking()))),
            Task.Run(() => Attempt(() => secondService.CreateAppointmentAsync(Booking()))));
        Assert.Equal(new[] { 201, 409 }, results.Order().ToArray());
        Assert.Equal(1, await h.Db().Appointments.CountAsync());
    }

    [Theory]
    [InlineData(2030, 1, 6, 10, 0)] // past
    [InlineData(2030, 1, 13, 10, 0)] // closed Sunday
    [InlineData(2030, 1, 8, 8, 30)] // before opening
    [InlineData(2030, 1, 8, 17, 45)] // crosses closing time
    public async Task Booking_must_fit_clinic_and_vet_availability(int year, int month, int day, int hour, int minute)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var ex = await Assert.ThrowsAsync<ClinicException>(() => h.As().CreateAppointmentAsync(
            Booking(start: new DateTime(year, month, day, hour, minute, 0))));
        Assert.Contains(ex.StatusCode, new[] { 400, 409 });
        Assert.Empty(await h.Db().Appointments.ToListAsync());
    }

    [Fact]
    public async Task Vet_must_offer_the_selected_service()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var ex = await Assert.ThrowsAsync<ClinicException>(() => h.As().CreateAppointmentAsync(Booking(serviceId: 3)));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task Approval_belongs_to_assigned_vet_and_rescheduling_returns_to_pending()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var booked = await h.As().CreateAppointmentAsync(Booking());
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As("vet-2", AppRoles.Veteriner)
            .ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Approved, null))).StatusCode);
        Assert.Equal(403, (await Assert.ThrowsAsync<ClinicException>(() => h.As()
            .ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Approved, null))).StatusCode);
        await h.As("vet-1", AppRoles.Veteriner).ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Approved, null);
        var moved = await h.As().UpdateAppointmentAsync(booked.Id, Booking(start: ClinicHarness.FutureStart.AddHours(1)));
        Assert.Equal(AppointmentStatus.Pending, moved.Status);
    }

    [Fact]
    public async Task Completion_requires_approval_elapsed_time_and_an_exam_note()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var booked = await h.As().CreateAppointmentAsync(Booking());
        var vet = h.As("vet-1", AppRoles.Veteriner);
        await Assert.ThrowsAsync<ClinicException>(() => vet.ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Completed, "Muayene normal."));
        await vet.ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Approved, null);
        await Assert.ThrowsAsync<ClinicException>(() => vet.ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Completed, "Muayene normal."));
        h.Clock.UtcNow = new(2030, 1, 8, 7, 15, 0, TimeSpan.Zero); // 10:15 Istanbul: service has not ended.
        await Assert.ThrowsAsync<ClinicException>(() => vet.ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Completed, "Muayene normal."));
        h.Clock.UtcNow = new(2030, 1, 8, 10, 0, 0, TimeSpan.Zero); // 13:00 Istanbul, after appointment
        await Assert.ThrowsAsync<ClinicException>(() => vet.ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Completed, "  "));
        await vet.ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Completed, "Genel muayene tamamlandı.");
        var completed = await h.As().GetAppointmentAsync(booked.Id);
        Assert.Equal(AppointmentStatus.Completed, completed.Status);
        Assert.Equal("Genel muayene tamamlandı.", completed.ExamNote);
        await Assert.ThrowsAsync<ClinicException>(() => h.As().UpdateAppointmentAsync(booked.Id, Booking(start: ClinicHarness.FutureStart.AddDays(1))));
    }

    [Fact]
    public async Task Cancelling_frees_slot_and_revenue_counts_only_completed_appointments()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var booked = await h.As().CreateAppointmentAsync(Booking());
        await h.As().ChangeAppointmentStatusAsync(booked.Id, AppointmentStatus.Cancelled, null);
        var replacement = await h.As().CreateAppointmentAsync(Booking());
        Assert.Equal(AppointmentStatus.Pending, replacement.Status);
        var report = await h.As("admin", AppRoles.Admin).GetReportAsync(null, null);
        Assert.Equal(0m, report.Sum(x => x.Revenue));
    }

    [Fact]
    public async Task Dependent_medical_history_prevents_destructive_pet_delete()
    {
        await using var h = await ClinicHarness.CreateAsync();
        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As().DeletePetAsync(1))).StatusCode);
        Assert.NotNull(await h.Db().Pets.FindAsync(1));
        Assert.NotNull(await h.Db().Vaccinations.FindAsync(1));
    }

    [Fact]
    public async Task Owner_can_create_update_read_and_delete_a_pet_without_clinical_history()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var input = new PetInput { Name = "Boncuk", Species = "Kedi", Breed = "Tekir", BirthDate = new(2028, 1, 1), Weight = 3.5m };
        var created = await h.As().SavePetAsync(null, input);
        Assert.Equal("owner-1", created.OwnerId);
        input.Weight = 4.25m;
        await h.As().SavePetAsync(created.Id, input);
        Assert.Equal(4.25m, (await h.As().GetPetAsync(created.Id)).Weight);
        await h.As().DeletePetAsync(created.Id);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetPetAsync(created.Id))).StatusCode);
    }

    [Fact]
    public async Task Vet_crud_preserves_offered_services_and_replaces_weekly_availability()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await h.As("admin", AppRoles.Admin).DeleteVetAsync(2);
        var input = new VetInput
        {
            UserId = "vet-2", FullName = "Dr. Emre", Specialty = "Cerrahi", ServiceIds = [1, 2],
            Availability = [new() { DayOfWeek = DayOfWeek.Tuesday, StartTime = new(9, 0), EndTime = new(17, 0) }]
        };
        var created = await h.As("admin", AppRoles.Admin).SaveVetAsync(null, input);
        Assert.Equal(2, created.ServiceNames.Count);
        input.ServiceIds = [2, 3];
        input.Availability = [new() { DayOfWeek = DayOfWeek.Wednesday, StartTime = new(10, 0), EndTime = new(16, 0) }];
        var updated = await h.As("admin", AppRoles.Admin).SaveVetAsync(created.Id, input);
        Assert.Equal(new[] { 2, 3 }, updated.ServiceIds.Order().ToArray());
        Assert.Equal(DayOfWeek.Wednesday, Assert.Single(updated.Availability).DayOfWeek);
        var reloaded = Assert.Single(await h.As().GetVetsAsync(), x => x.Id == created.Id);
        Assert.Equal(new[] { 2, 3 }, reloaded.ServiceIds.Order().ToArray());
        await h.As("admin", AppRoles.Admin).DeleteVetAsync(created.Id);
        Assert.DoesNotContain(await h.As().GetVetsAsync(), x => x.Id == created.Id);
    }

    [Fact]
    public async Task Vaccination_crud_and_vet_access_require_a_relevant_approved_appointment()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var appt = await h.As().CreateAppointmentAsync(Booking());
        var treatment = new VaccinationInput { PetId = 1, Name = "Kuduz", GivenOn = new(2030, 1, 1), NextDueOn = new(2031, 1, 1) };
        Assert.Equal(403, (await Assert.ThrowsAsync<ClinicException>(() => h.As("vet-1", AppRoles.Veteriner).SaveVaccinationAsync(null, treatment))).StatusCode);
        await h.As("vet-1", AppRoles.Veteriner).ChangeAppointmentStatusAsync(appt.Id, AppointmentStatus.Approved);
        var created = await h.As("vet-1", AppRoles.Veteriner).SaveVaccinationAsync(null, treatment);
        treatment.Notes = "Bir sonraki doz takvime eklendi.";
        var updated = await h.As("admin", AppRoles.Admin).SaveVaccinationAsync(created.Id, treatment);
        Assert.Equal(treatment.Notes, updated.Notes);
        Assert.Empty(await h.As("vet-2", AppRoles.Veteriner).GetVaccinationsAsync());
        Assert.DoesNotContain(await h.As("vet-1", AppRoles.Veteriner).GetVaccinationsAsync(), x => x.PetId == 2);
        await h.As("vet-1", AppRoles.Veteriner).DeleteVaccinationAsync(created.Id);
        Assert.DoesNotContain(await h.As().GetVaccinationsAsync(), x => x.Id == created.Id);
    }

    [Fact]
    public async Task Appointment_id_cannot_bypass_another_owners_read_update_or_delete_scope()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var privateAppointment = await h.As("owner-2").CreateAppointmentAsync(Booking(petId: 2));
        Assert.Empty(await h.As().GetAppointmentsAsync());
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetAppointmentAsync(privateAppointment.Id))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().UpdateAppointmentAsync(privateAppointment.Id, Booking(start: ClinicHarness.FutureStart.AddHours(1))))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().DeleteAppointmentAsync(privateAppointment.Id))).StatusCode);
        Assert.NotNull(await h.Db().Appointments.FindAsync(privateAppointment.Id));
    }

    [Fact]
    public async Task Slot_discovery_uses_the_entire_service_duration_and_the_selected_vet()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await h.As().CreateAppointmentAsync(Booking(serviceId: 2)); // 10:00–11:00
        var slots = await h.As().GetSlotsAsync(1, new(2030, 1, 8), 1);
        Assert.NotEmpty(slots);
        Assert.All(slots, s => Assert.Equal(1, s.VetId));
        Assert.DoesNotContain(slots, s => s.StartsAt < ClinicHarness.FutureStart.AddHours(1) && s.EndsAt > ClinicHarness.FutureStart);
        Assert.Contains(slots, s => s.StartsAt == ClinicHarness.FutureStart.AddHours(1));
        Assert.Empty(await h.As().GetSlotsAsync(1, new(2030, 1, 13), 1));
    }

    [Fact]
    public async Task Invalid_nested_inputs_and_subminute_hours_are_validation_errors()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var admin = h.As("admin", AppRoles.Admin);
        var nullInput = await Assert.ThrowsAsync<ClinicException>(() => admin.SaveServiceAsync(null, null!));
        Assert.Equal(400, nullInput.StatusCode);
        var vet = new VetInput { UserId = "vet-2", FullName = "Dr. Emre", Specialty = "Cerrahi", ServiceIds = [1], Availability = [null!] };
        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => admin.SaveVetAsync(2, vet))).StatusCode);
        vet.Availability = [new() { DayOfWeek = DayOfWeek.Tuesday, StartTime = new(9, 0, 30), EndTime = new(17, 0) }];
        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => admin.SaveVetAsync(2, vet))).StatusCode);
        var clinic = new ClinicInput { Name = "Test kliniği", Address = "Sakarya", Phone = "02640000000", OpeningTime = new(9, 0, 30), OpenDays = [DayOfWeek.Tuesday] };
        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => admin.SaveClinicAsync(clinic))).StatusCode);
        clinic.OpeningTime = new(9, 0);
        clinic.OpenDays = [];
        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => admin.SaveClinicAsync(clinic))).StatusCode);
    }

    [Fact]
    public async Task Edge_dates_unknown_status_and_subminute_booking_do_not_bypass_validation()
    {
        await using var h = await ClinicHarness.CreateAsync();
        Assert.Empty(await h.As().GetAppointmentsAsync(date: DateOnly.MaxValue));
        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetAppointmentsAsync((AppointmentStatus)99))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => h.As().CreateAppointmentAsync(Booking(start: ClinicHarness.FutureStart.AddTicks(1))))).StatusCode);
        Assert.Empty(await h.Db().Appointments.ToListAsync());
    }
}
