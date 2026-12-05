using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class AppointmentHistoryTests
{
    private static AppointmentInput Booking(int petId = 1, int vetId = 1, int serviceId = 1, DateTime? start = null) =>
        new() { PetId = petId, VetId = vetId, ServiceId = serviceId, StartsAt = start ?? ClinicHarness.FutureStart };

    [Fact]
    public async Task Creation_records_database_actor_and_visit_snapshots_at_the_actual_utc_instant()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var created = await h.As().CreateAppointmentAsync(Booking());
        var initial = Assert.Single(await h.As().GetAppointmentHistoryAsync(created.Id));
        Assert.Equal(AppointmentHistoryAction.Created, initial.Action);
        Assert.Equal("Deniz", initial.ActorName); // The identity name is owner-1, not the display name.
        Assert.Equal(AppRoles.Uye, initial.ActorRole);
        Assert.Null(initial.PreviousStatus);
        Assert.Equal(AppointmentStatus.Pending, initial.Status);
        Assert.Equal(h.Clock.UtcNow, initial.OccurredAt.ToUniversalTime());
        Assert.Equal(TimeSpan.FromHours(3), initial.OccurredAt.Offset);
        Assert.Equal(new DateTime(2030, 1, 7, 8, 0, 0), initial.OccurredAt.DateTime);
        Assert.Equal("Pamuk", initial.PetName);
        Assert.Equal("Muayene", initial.ServiceName);
        Assert.Equal("Selin", initial.VetName);
        Assert.Equal(created.StartsAt, initial.StartsAt);
        Assert.Equal(created.EndsAt, initial.EndsAt);

        var db = h.Db();
        var saved = await db.AppointmentHistoryEntries.SingleAsync();
        Assert.Equal(h.Clock.UtcNow.UtcDateTime, saved.OccurredAtUtc);
        Assert.Equal("owner-1", saved.OwnerId);
        Assert.Equal("vet-1", saved.VetUserId);
        (await db.Users.SingleAsync(u => u.Id == "owner-1")).FullName = "Yeni sahip adı";
        (await db.Pets.SingleAsync(p => p.Id == 1)).Name = "Yeni hasta adı";
        (await db.Services.SingleAsync(s => s.Id == 1)).Name = "Yeni hizmet adı";
        (await db.Veterinarians.SingleAsync(v => v.Id == 1)).FullName = "Yeni hekim adı";
        await db.SaveChangesAsync();

        Assert.Equal(initial, Assert.Single(await h.As().GetAppointmentHistoryAsync(created.Id)));
        Assert.Equal(1, await h.Db().AppointmentHistoryEntries.CountAsync());
    }

    [Fact]
    public async Task Rescheduling_and_completion_preserve_the_order_and_post_operation_visit_snapshot()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var created = await h.As().CreateAppointmentAsync(Booking());
        await h.As("vet-1", AppRoles.Veteriner).ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Approved);
        var moved = await h.As().UpdateAppointmentAsync(created.Id,
            Booking(petId: 3, vetId: 2, serviceId: 2, start: ClinicHarness.FutureStart.AddHours(1)));
        await h.As("vet-2", AppRoles.Veteriner).ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Approved);
        h.Clock.UtcNow = new(2030, 1, 8, 10, 0, 0, TimeSpan.Zero);
        await h.As("vet-2", AppRoles.Veteriner)
            .ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Completed, "Muayene notu sağlık kaydında kalır.");

        var history = await h.As().GetAppointmentHistoryAsync(created.Id);
        Assert.Equal(5, history.Count);
        Assert.Equal(history.Select(e => e.Id).OrderDescending(), history.Select(e => e.Id));
        Assert.Equal(new[] { AppointmentHistoryAction.StatusChanged, AppointmentHistoryAction.StatusChanged,
            AppointmentHistoryAction.Rescheduled, AppointmentHistoryAction.StatusChanged, AppointmentHistoryAction.Created },
            history.Select(e => e.Action).ToArray());
        Assert.Equal(new[] { AppointmentStatus.Completed, AppointmentStatus.Approved, AppointmentStatus.Pending,
            AppointmentStatus.Approved, AppointmentStatus.Pending }, history.Select(e => e.Status).ToArray());
        Assert.Equal(new AppointmentStatus?[] { AppointmentStatus.Approved, AppointmentStatus.Pending,
            AppointmentStatus.Approved, AppointmentStatus.Pending, null }, history.Select(e => e.PreviousStatus).ToArray());
        Assert.Equal(new[] { "Emre", "Emre", "Deniz", "Selin", "Deniz" }, history.Select(e => e.ActorName).ToArray());
        Assert.Equal(AppRoles.Veteriner, history[0].ActorRole);
        Assert.Equal(h.Clock.UtcNow, history[0].OccurredAt.ToUniversalTime());
        Assert.All(history.Take(3), entry =>
        {
            Assert.Equal("Milo", entry.PetName);
            Assert.Equal("Bakım", entry.ServiceName);
            Assert.Equal("Emre", entry.VetName);
            Assert.Equal(moved.StartsAt, entry.StartsAt);
            Assert.Equal(moved.EndsAt, entry.EndsAt);
        });
        Assert.All(history.Skip(3), entry => Assert.Equal(created.StartsAt, entry.StartsAt));
        Assert.Equal(3, (await h.As("vet-2", AppRoles.Veteriner).GetAppointmentHistoryAsync(created.Id)).Count);
        Assert.Equal(5, (await h.As("admin", AppRoles.Admin).GetAppointmentHistoryAsync(created.Id)).Count);
    }

    [Theory]
    [InlineData(AppointmentStatus.Pending, AppointmentStatus.Rejected, "vet-1", AppRoles.Veteriner, "Selin")]
    [InlineData(AppointmentStatus.Pending, AppointmentStatus.Cancelled, "owner-1", AppRoles.Uye, "Deniz")]
    [InlineData(AppointmentStatus.Approved, AppointmentStatus.Cancelled, "admin", AppRoles.Admin, "Admin")]
    public async Task Rejection_and_cancellation_record_the_transition_and_acting_role(
        AppointmentStatus before, AppointmentStatus after, string actorId, string role, string actorName)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var created = await h.As().CreateAppointmentAsync(Booking());
        if (before == AppointmentStatus.Approved)
            await h.As("vet-1", AppRoles.Veteriner).ChangeAppointmentStatusAsync(created.Id, before);
        h.Clock.UtcNow = h.Clock.UtcNow.AddMinutes(5);
        await h.As(actorId, role).ChangeAppointmentStatusAsync(created.Id, after);

        var history = await h.As().GetAppointmentHistoryAsync(created.Id);
        Assert.Equal(before == AppointmentStatus.Approved ? 3 : 2, history.Count);
        var entry = history[0];
        Assert.Equal(AppointmentHistoryAction.StatusChanged, entry.Action);
        Assert.Equal(before, entry.PreviousStatus);
        Assert.Equal(after, entry.Status);
        Assert.Equal(actorName, entry.ActorName);
        Assert.Equal(role, entry.ActorRole);
        Assert.Equal(h.Clock.UtcNow, entry.OccurredAt.ToUniversalTime());
        Assert.Equal(history, await h.As("vet-1", AppRoles.Veteriner).GetAppointmentHistoryAsync(created.Id));
    }

    [Fact]
    public async Task Rejected_requests_do_not_add_history_or_modify_the_previous_visit()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var created = await h.As().CreateAppointmentAsync(Booking());
        await h.As().CreateAppointmentAsync(Booking(petId: 3, start: ClinicHarness.FutureStart.AddHours(1)));
        var initial = await h.As().GetAppointmentHistoryAsync(created.Id);

        Assert.Equal(403, (await Assert.ThrowsAsync<ClinicException>(() => h.As()
            .ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Approved))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As("owner-2")
            .UpdateAppointmentAsync(created.Id, Booking(petId: 2)))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As("vet-2", AppRoles.Veteriner)
            .ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Rejected))).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As()
            .CreateAppointmentAsync(Booking()))).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As()
            .UpdateAppointmentAsync(created.Id, Booking(start: ClinicHarness.FutureStart.AddHours(1))))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => h.As()
            .ChangeAppointmentStatusAsync(created.Id, (AppointmentStatus)999))).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As("vet-1", AppRoles.Veteriner)
            .ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Completed, "Erken tamamlama"))).StatusCode);

        Assert.Equal(initial, await h.As().GetAppointmentHistoryAsync(created.Id));
        Assert.Equal(created, await h.As().GetAppointmentAsync(created.Id));
        Assert.Equal(2, await h.Db().AppointmentHistoryEntries.CountAsync());
    }

    [Fact]
    public async Task History_write_failure_rolls_back_the_appointment_status_in_the_same_transaction()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var created = await h.As().CreateAppointmentAsync(Booking());
        await h.Db().Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_test_history BEFORE INSERT ON AppointmentHistoryEntries
            BEGIN SELECT RAISE(ABORT, 'History write rejected by test'); END;
            """);

        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As("vet-1", AppRoles.Veteriner)
            .ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Approved))).StatusCode);
        Assert.Equal(AppointmentStatus.Pending, (await h.As().GetAppointmentAsync(created.Id)).Status);
        Assert.Equal(AppointmentHistoryAction.Created,
            Assert.Single(await h.As().GetAppointmentHistoryAsync(created.Id)).Action);
    }

    [Fact]
    public async Task Reassignment_does_not_disclose_previous_owner_or_vet_history_to_the_new_participants()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var created = await h.As().CreateAppointmentAsync(Booking());
        await h.As("vet-1", AppRoles.Veteriner).ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Approved);
        await h.As("admin", AppRoles.Admin).UpdateAppointmentAsync(created.Id,
            Booking(petId: 2, vetId: 2, serviceId: 2, start: ClinicHarness.FutureStart.AddHours(1)));

        var transferred = Assert.Single(await h.As("owner-2").GetAppointmentHistoryAsync(created.Id));
        Assert.Equal(AppointmentHistoryAction.Rescheduled, transferred.Action);
        Assert.Equal("Admin", transferred.ActorName);
        Assert.Equal(AppRoles.Admin, transferred.ActorRole);
        Assert.Equal("Luna", transferred.PetName);
        Assert.Equal("Emre", transferred.VetName);
        Assert.Equal("Bakım", transferred.ServiceName);
        Assert.Equal(transferred, Assert.Single(await h.As("vet-2", AppRoles.Veteriner).GetAppointmentHistoryAsync(created.Id)));
        Assert.Equal(3, (await h.As("admin", AppRoles.Admin).GetAppointmentHistoryAsync(created.Id)).Count);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetAppointmentHistoryAsync(created.Id))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As("vet-1", AppRoles.Veteriner)
            .GetAppointmentHistoryAsync(created.Id))).StatusCode);

        await h.As("admin", AppRoles.Admin).UpdateAppointmentAsync(created.Id, Booking());
        var returned = await h.As().GetAppointmentHistoryAsync(created.Id);
        Assert.Equal(3, returned.Count);
        Assert.DoesNotContain(returned, e => e.PetName == "Luna" || e.VetName == "Emre");
        Assert.Equal(4, (await h.As("admin", AppRoles.Admin).GetAppointmentHistoryAsync(created.Id)).Count);
    }

    [Fact]
    public async Task History_requires_current_access_even_when_the_caller_has_an_older_event()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var created = await h.As().CreateAppointmentAsync(Booking());
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As("owner-2")
            .GetAppointmentHistoryAsync(created.Id))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As()
            .GetAppointmentHistoryAsync(int.MaxValue))).StatusCode);
        await h.As().UpdateAppointmentAsync(created.Id, Booking(vetId: 2));

        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As("vet-1", AppRoles.Veteriner)
            .GetAppointmentHistoryAsync(created.Id))).StatusCode);
        Assert.Single(await h.As("vet-2", AppRoles.Veteriner).GetAppointmentHistoryAsync(created.Id));
        Assert.Equal(2, (await h.As().GetAppointmentHistoryAsync(created.Id)).Count);
    }

    [Fact]
    public async Task Legacy_appointments_start_with_empty_history_and_only_later_real_changes_are_recorded()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        var legacy = new Appointment
        {
            PetId = 1, VetId = 1, ServiceId = 1, StartsAt = ClinicHarness.FutureStart,
            EndsAt = ClinicHarness.FutureStart.AddMinutes(30), DurationMinutes = 30, Fee = 500,
            Status = AppointmentStatus.Pending, CreatedAtUtc = new(2029, 12, 1, 7, 0, 0, DateTimeKind.Utc)
        };
        db.Appointments.Add(legacy);
        await db.SaveChangesAsync();
        Assert.Empty(await h.As().GetAppointmentHistoryAsync(legacy.Id));
        Assert.Empty(await h.As("vet-1", AppRoles.Veteriner).GetAppointmentHistoryAsync(legacy.Id));
        Assert.Empty(await h.As("admin", AppRoles.Admin).GetAppointmentHistoryAsync(legacy.Id));
        Assert.Equal(0, await h.Db().AppointmentHistoryEntries.CountAsync());

        await h.As().ChangeAppointmentStatusAsync(legacy.Id, AppointmentStatus.Cancelled);
        var entry = Assert.Single(await h.As().GetAppointmentHistoryAsync(legacy.Id));
        Assert.Equal(AppointmentHistoryAction.StatusChanged, entry.Action);
        Assert.Equal(h.Clock.UtcNow, entry.OccurredAt.ToUniversalTime());
        Assert.Equal(AppointmentStatus.Pending, entry.PreviousStatus);
    }

    [Fact]
    public async Task Allowed_appointment_deletion_removes_its_history_while_rejected_deletion_preserves_it()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var created = await h.As().CreateAppointmentAsync(Booking());
        await h.As("vet-1", AppRoles.Veteriner).ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Approved);
        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As().DeleteAppointmentAsync(created.Id))).StatusCode);
        Assert.Equal(2, await h.Db().AppointmentHistoryEntries.CountAsync());

        await h.As().ChangeAppointmentStatusAsync(created.Id, AppointmentStatus.Cancelled);
        Assert.Equal(3, await h.Db().AppointmentHistoryEntries.CountAsync());
        await h.As().DeleteAppointmentAsync(created.Id);
        Assert.Equal(0, await h.Db().AppointmentHistoryEntries.CountAsync());
        Assert.Equal(0, await h.Db().Appointments.CountAsync());
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As()
            .GetAppointmentHistoryAsync(created.Id))).StatusCode);
    }

    [Fact]
    public async Task Concurrent_booking_attempts_create_history_only_for_the_committed_appointment()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var first = h.As();
        var second = h.As();
        static async Task<int> Attempt(Func<Task<AppointmentDto>> create)
        {
            try { await create(); return 201; }
            catch (ClinicException ex) { return ex.StatusCode; }
        }
        var results = await Task.WhenAll(
            Task.Run(() => Attempt(() => first.CreateAppointmentAsync(Booking()))),
            Task.Run(() => Attempt(() => second.CreateAppointmentAsync(Booking()))));

        Assert.Equal(new[] { 201, 409 }, results.Order().ToArray());
        var appointment = await h.Db().Appointments.SingleAsync();
        var entry = await h.Db().AppointmentHistoryEntries.SingleAsync();
        Assert.Equal(appointment.Id, entry.AppointmentId);
        Assert.Equal(AppointmentHistoryAction.Created, entry.Action);
    }
}
