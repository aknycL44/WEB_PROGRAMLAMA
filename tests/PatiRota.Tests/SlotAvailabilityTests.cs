using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class SlotAvailabilityTests
{
    private static readonly DateOnly Day = new(2030, 1, 8);
    private static AppointmentInput Booking(int petId = 1, int vetId = 1, DateTime? start = null) => new()
    { PetId = petId, VetId = vetId, ServiceId = 1, StartsAt = start ?? ClinicHarness.FutureStart };

    [Fact]
    public async Task Pet_busy_with_another_vet_is_excluded_but_adjacent_times_and_other_pets_remain_available()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var appointment = await h.As().CreateAppointmentAsync(Booking());
        var general = await h.As().GetSlotsAsync(1, Day, vetId: 2);
        Assert.Contains(general, s => s.StartsAt == appointment.StartsAt);
        var personal = await h.As().GetSlotsAsync(1, Day, vetId: 2, petId: 1);
        Assert.DoesNotContain(personal, s => s.StartsAt < appointment.EndsAt && s.EndsAt > appointment.StartsAt);
        Assert.Contains(personal, s => s.EndsAt == appointment.StartsAt);
        Assert.Contains(personal, s => s.StartsAt == appointment.EndsAt);
        Assert.Contains(await h.As().GetSlotsAsync(1, Day, vetId: 2, petId: 3), s => s.StartsAt == appointment.StartsAt);
    }

    [Fact]
    public async Task Editing_recovers_its_current_slot_and_keeps_other_appointments_blocked()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var editing = await h.As().CreateAppointmentAsync(Booking());
        var other = await h.As().CreateAppointmentAsync(Booking(vetId: 2, start: ClinicHarness.FutureStart.AddHours(2)));
        var slots = await h.As().GetSlotsAsync(1, Day, vetId: 1, excludeAppointmentId: editing.Id);
        Assert.Contains(slots, s => s.StartsAt == editing.StartsAt);
        Assert.DoesNotContain(slots, s => s.StartsAt < other.EndsAt && s.EndsAt > other.StartsAt);
        // Preview context does not let the create operation bypass its own overlap checks.
        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As().CreateAppointmentAsync(Booking()))).StatusCode);
        var unchanged = await h.As().UpdateAppointmentAsync(editing.Id, Booking());
        Assert.Equal(editing.StartsAt, unchanged.StartsAt);
    }

    [Fact]
    public async Task Editing_can_switch_to_another_owned_pet_and_uses_that_pets_schedule()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var editing = await h.As().CreateAppointmentAsync(Booking());
        var otherPetBooking = await h.As().CreateAppointmentAsync(Booking(petId: 3, vetId: 2, start: ClinicHarness.FutureStart.AddHours(1)));
        var slots = await h.As().GetSlotsAsync(1, Day, vetId: 1, petId: 3, excludeAppointmentId: editing.Id);
        Assert.Contains(slots, s => s.StartsAt == editing.StartsAt);
        Assert.DoesNotContain(slots, s => s.StartsAt < otherPetBooking.EndsAt && s.EndsAt > otherPetBooking.StartsAt);
    }

    [Fact]
    public async Task Foreign_and_missing_identifiers_are_rejected_even_on_a_closed_day()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var foreign = await h.As("owner-2").CreateAppointmentAsync(Booking(petId: 2));
        foreach (var day in new[] { Day, new DateOnly(2030, 1, 13) })
        {
            Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetSlotsAsync(1, day, petId: 2))).StatusCode);
            Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetSlotsAsync(1, day, excludeAppointmentId: foreign.Id))).StatusCode);
            Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetSlotsAsync(1, day, petId: 999))).StatusCode);
            Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetSlotsAsync(1, day, excludeAppointmentId: 999))).StatusCode);
        }
    }

    [Theory]
    [InlineData(AppointmentStatus.Cancelled)]
    [InlineData(AppointmentStatus.Rejected)]
    [InlineData(AppointmentStatus.Completed)]
    public async Task Terminal_appointment_cannot_be_used_as_an_editing_context(AppointmentStatus status)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var appointment = await h.As().CreateAppointmentAsync(Booking());
        var db = h.Db();
        (await db.Appointments.SingleAsync(a => a.Id == appointment.Id)).Status = status;
        await db.SaveChangesAsync();
        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetSlotsAsync(1, Day, excludeAppointmentId: appointment.Id))).StatusCode);
    }

    [Fact]
    public async Task Past_appointment_cannot_be_used_as_an_editing_context()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var appointment = await h.As().CreateAppointmentAsync(Booking());
        h.Clock.UtcNow = new(2030, 1, 8, 8, 0, 0, TimeSpan.Zero); // 11:00 Istanbul
        Assert.Equal(409, (await Assert.ThrowsAsync<ClinicException>(() => h.As().GetSlotsAsync(1, Day, excludeAppointmentId: appointment.Id))).StatusCode);
    }

    [Fact]
    public async Task Editing_context_uses_rescheduling_permissions_for_vet_and_admin()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var appointment = await h.As().CreateAppointmentAsync(Booking());
        var vet = h.As("vet-1", AppRoles.Veteriner);
        Assert.NotEmpty(await vet.GetSlotsAsync(1, Day, petId: 1));
        Assert.Equal(403, (await Assert.ThrowsAsync<ClinicException>(() => vet.GetSlotsAsync(1, Day, excludeAppointmentId: appointment.Id))).StatusCode);
        var adminSlots = await h.As("admin", AppRoles.Admin).GetSlotsAsync(1, Day, vetId: 1, excludeAppointmentId: appointment.Id);
        Assert.Contains(adminSlots, s => s.StartsAt == appointment.StartsAt);
    }
}
