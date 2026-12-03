using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class ReportFilterTests
{
    private static Appointment Record(DateTime start, decimal fee, int serviceId = 1,
        AppointmentStatus status = AppointmentStatus.Completed) => new()
    {
        PetId = 1, VetId = 1, ServiceId = serviceId, StartsAt = start, EndsAt = start.AddMinutes(30),
        DurationMinutes = 30, Fee = fee, Status = status,
        ExamNote = status == AppointmentStatus.Completed ? "Test muayene kaydı" : null,
        CreatedAtUtc = new(2030, 1, 1, 8, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public async Task Date_range_includes_both_local_days_and_intersects_the_selected_service()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        db.Appointments.AddRange(
            Record(new(2030, 1, 8, 23, 59, 0), 100m),
            Record(new(2030, 1, 9, 0, 0, 0), 11.11m),
            Record(new(2030, 1, 10, 23, 59, 0), 22.22m),
            Record(new(2030, 1, 11, 0, 0, 0), 200m),
            Record(new(2030, 1, 9, 12, 0, 0), 300m, serviceId: 2));
        await db.SaveChangesAsync();

        var row = Assert.Single(await h.As("admin", AppRoles.Admin)
            .GetReportAsync(new(2030, 1, 9), new(2030, 1, 10), serviceId: 1));

        Assert.Equal(1, row.ServiceId);
        Assert.Equal(2, row.AppointmentCount);
        Assert.Equal(2, row.CompletedCount);
        Assert.Equal(33.33m, row.Revenue);
    }

    [Fact]
    public async Task Either_date_boundary_can_be_omitted_without_losing_the_service_filter()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        db.Appointments.AddRange(
            Record(new(2030, 1, 8, 10, 0, 0), 10m),
            Record(new(2030, 1, 9, 10, 0, 0), 20m),
            Record(new(2030, 1, 10, 10, 0, 0), 30m),
            Record(new(2030, 1, 9, 10, 0, 0), 100m, serviceId: 2));
        await db.SaveChangesAsync();

        var fromOnly = Assert.Single(await h.As("admin", AppRoles.Admin)
            .GetReportAsync(from: new(2030, 1, 9), serviceId: 1));
        var toOnly = Assert.Single(await h.As("admin", AppRoles.Admin)
            .GetReportAsync(to: new(2030, 1, 9), serviceId: 1));

        Assert.Equal(2, fromOnly.AppointmentCount);
        Assert.Equal(50m, fromOnly.Revenue);
        Assert.Equal(2, toOnly.AppointmentCount);
        Assert.Equal(30m, toOnly.Revenue);
    }

    [Fact]
    public async Task Revenue_uses_only_completed_fee_snapshots_and_preserves_decimal_precision()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        var start = new DateTime(2030, 1, 9, 10, 0, 0);
        db.Appointments.AddRange(Record(start, 0.10m), Record(start.AddHours(1), 0.20m));
        foreach (var status in new[] { AppointmentStatus.Pending, AppointmentStatus.Approved, AppointmentStatus.Rejected, AppointmentStatus.Cancelled })
            db.Appointments.Add(Record(start.AddDays(1), 999m, status: status));
        (await db.Services.SingleAsync(s => s.Id == 1)).Price = 9000m;
        await db.SaveChangesAsync();

        var row = Assert.Single(await h.As("admin", AppRoles.Admin).GetReportAsync(serviceId: 1));

        Assert.Equal(6, row.AppointmentCount);
        Assert.Equal(2, row.CompletedCount);
        Assert.Equal(0.30m, row.Revenue);
    }

    [Fact]
    public async Task Inactive_services_keep_their_history_and_services_without_bookings_return_zero_rows()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        (await db.Services.SingleAsync(s => s.Id == 1)).IsActive = false;
        db.Appointments.Add(Record(new(2030, 1, 9, 10, 0, 0), 150m));
        await db.SaveChangesAsync();

        var inactive = Assert.Single(await h.As("admin", AppRoles.Admin).GetReportAsync(serviceId: 1));
        Assert.Equal(1, inactive.CompletedCount);
        Assert.Equal(150m, inactive.Revenue);
        var empty = Assert.Single(await h.As("admin", AppRoles.Admin).GetReportAsync(serviceId: 2));
        Assert.Equal(0, empty.AppointmentCount);
        Assert.Equal(0, empty.CompletedCount);
        Assert.Equal(0m, empty.Revenue);

        var all = await h.As("admin", AppRoles.Admin).GetReportAsync();
        Assert.Equal(new[] { 1, 2, 3 }, all.Select(row => row.ServiceId).Order().ToArray());
        Assert.Equal(1, all.Sum(row => row.AppointmentCount));
        Assert.Equal(150m, all.Sum(row => row.Revenue));
    }

    [Fact]
    public async Task Owner_and_veterinarian_cannot_access_reports_or_probe_service_identifiers()
    {
        await using var h = await ClinicHarness.CreateAsync();
        foreach (var (id, role) in new[] { ("owner-1", AppRoles.Uye), ("vet-1", AppRoles.Veteriner) })
        {
            Assert.Equal(403, (await Assert.ThrowsAsync<ClinicException>(() => h.As(id, role).GetReportAsync())).StatusCode);
            Assert.Equal(403, (await Assert.ThrowsAsync<ClinicException>(() => h.As(id, role).GetReportAsync(serviceId: 1))).StatusCode);
            Assert.Equal(403, (await Assert.ThrowsAsync<ClinicException>(() => h.As(id, role).GetReportAsync(serviceId: 999))).StatusCode);
        }
    }

    [Fact]
    public async Task Invalid_and_missing_service_identifiers_are_rejected()
    {
        await using var h = await ClinicHarness.CreateAsync();
        foreach (var serviceId in new[] { 0, -1 })
            Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() =>
                h.As("admin", AppRoles.Admin).GetReportAsync(serviceId: serviceId))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() =>
            h.As("admin", AppRoles.Admin).GetReportAsync(serviceId: 999))).StatusCode);
    }

    [Fact]
    public async Task Reversed_dates_are_rejected_with_or_without_a_service_filter()
    {
        await using var h = await ClinicHarness.CreateAsync();
        foreach (var serviceId in new int?[] { null, 1 })
            Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => h.As("admin", AppRoles.Admin)
                .GetReportAsync(new(2030, 1, 10), new(2030, 1, 9), serviceId))).StatusCode);
    }
}
