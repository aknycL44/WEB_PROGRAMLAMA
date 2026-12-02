using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class VaccinationCalendarTests
{
    private static readonly DateOnly Today = new(2030, 1, 7);

    private static Vaccination Record(int id, int petId, DateOnly? nextDueOn) => new()
    {
        Id = id, PetId = petId, Name = $"Aşı {id}", GivenOn = new(2029, 1, 1), NextDueOn = nextDueOn
    };

    private static async Task ReplaceRecords(ClinicHarness h, params Vaccination[] records)
    {
        var db = h.Db();
        await db.Vaccinations.ExecuteDeleteAsync();
        db.Vaccinations.AddRange(records);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Periods_separate_past_today_thirty_day_boundary_later_and_unscheduled_records()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await ReplaceRecords(h,
            Record(10, 1, Today.AddDays(-1)), Record(11, 1, Today),
            Record(12, 1, Today.AddDays(30)), Record(13, 1, Today.AddDays(31)),
            Record(14, 1, null), Record(15, 1, Today));

        var upcoming = await h.As().GetVaccinationsAsync(period: VaccinationPeriod.Upcoming);
        Assert.Equal(new[] { 11, 15, 12 }, upcoming.Select(v => v.Id).ToArray());
        Assert.Equal(10, Assert.Single(await h.As().GetVaccinationsAsync(period: VaccinationPeriod.Overdue)).Id);
        Assert.Equal(14, Assert.Single(await h.As().GetVaccinationsAsync(period: VaccinationPeriod.Unscheduled)).Id);
        Assert.Equal(6, (await h.As().GetVaccinationsAsync()).Count);
    }

    [Fact]
    public async Task Pet_identity_and_name_filters_intersect_with_period_without_exposing_foreign_records()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await ReplaceRecords(h,
            Record(10, 1, Today), Record(11, 3, Today), Record(12, 2, Today),
            Record(13, 1, Today.AddDays(-1)));

        var filtered = await h.As().GetVaccinationsAsync(petId: 1, petName: " Pamuk ", period: VaccinationPeriod.Upcoming);
        Assert.Equal(10, Assert.Single(filtered).Id);
        Assert.Empty(await h.As().GetVaccinationsAsync(petId: 1, petName: "Milo", period: VaccinationPeriod.Upcoming));
        Assert.Empty(await h.As().GetVaccinationsAsync(petName: "Luna", period: VaccinationPeriod.Upcoming));
        // An empty period must not bypass the ownership check for an explicitly supplied ID.
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() =>
            h.As().GetVaccinationsAsync(petId: 2, period: VaccinationPeriod.Unscheduled))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() =>
            h.As().GetVaccinationsAsync(petId: 999, period: VaccinationPeriod.Upcoming))).StatusCode);
    }

    [Theory]
    [InlineData(VaccinationPeriod.All)]
    [InlineData(VaccinationPeriod.Upcoming)]
    [InlineData(VaccinationPeriod.Overdue)]
    [InlineData(VaccinationPeriod.Unscheduled)]
    public async Task Every_period_preserves_owner_veterinarian_and_admin_visibility(VaccinationPeriod period)
    {
        await using var h = await ClinicHarness.CreateAsync();
        var records = new List<Vaccination>();
        foreach (var petId in new[] { 1, 2, 3 })
        {
            records.Add(Record(petId * 10, petId, Today));
            records.Add(Record(petId * 10 + 1, petId, Today.AddDays(-1)));
            records.Add(Record(petId * 10 + 2, petId, null));
        }
        await ReplaceRecords(h, records.ToArray());
        await h.As().CreateAppointmentAsync(new AppointmentInput
        { PetId = 1, VetId = 1, ServiceId = 1, StartsAt = ClinicHarness.FutureStart });

        var owner = await h.As().GetVaccinationsAsync(period: period);
        Assert.Equal(new[] { 1, 3 }, owner.Select(v => v.PetId).Distinct().Order().ToArray());
        var vet = await h.As("vet-1", AppRoles.Veteriner).GetVaccinationsAsync(period: period);
        Assert.NotEmpty(vet);
        Assert.All(vet, v => Assert.Equal(1, v.PetId));
        Assert.Empty(await h.As("vet-2", AppRoles.Veteriner).GetVaccinationsAsync(period: period));
        var admin = await h.As("admin", AppRoles.Admin).GetVaccinationsAsync(period: period);
        Assert.Equal(new[] { 1, 2, 3 }, admin.Select(v => v.PetId).Distinct().Order().ToArray());
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() =>
            h.As("vet-1", AppRoles.Veteriner).GetVaccinationsAsync(petId: 2, period: period))).StatusCode);
    }

    [Fact]
    public async Task Istanbul_midnight_moves_todays_record_to_overdue_without_changing_the_UTC_day()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await ReplaceRecords(h, Record(10, 1, Today));
        h.Clock.UtcNow = new(2030, 1, 7, 20, 59, 59, TimeSpan.Zero);
        Assert.Single(await h.As().GetVaccinationsAsync(period: VaccinationPeriod.Upcoming));
        Assert.Empty(await h.As().GetVaccinationsAsync(period: VaccinationPeriod.Overdue));

        h.Clock.UtcNow = new(2030, 1, 7, 21, 0, 0, TimeSpan.Zero);
        Assert.Empty(await h.As().GetVaccinationsAsync(period: VaccinationPeriod.Upcoming));
        Assert.Single(await h.As().GetVaccinationsAsync(period: VaccinationPeriod.Overdue));
        var dashboard = await h.As().GetDashboardAsync();
        Assert.Equal(0, dashboard.UpcomingVaccinationCount);
        Assert.Equal(1, dashboard.OverdueVaccinationCount);
    }

    [Fact]
    public async Task Dashboard_counts_all_scoped_reminders_but_limits_each_separate_list_to_five()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var records = Enumerable.Range(0, 7).Select(i => Record(10 + i, 1, Today.AddDays(i)))
            .Concat(Enumerable.Range(0, 6).Select(i => Record(30 + i, 3, Today.AddDays(-6 + i))))
            .Concat(new[] { Record(50, 2, Today), Record(51, 2, Today.AddDays(-1)), Record(52, 1, null), Record(53, 1, Today.AddDays(31)) })
            .ToArray();
        await ReplaceRecords(h, records);

        var dashboard = await h.As().GetDashboardAsync();
        Assert.Equal(7, dashboard.UpcomingVaccinationCount);
        Assert.Equal(6, dashboard.OverdueVaccinationCount);
        Assert.Equal(new[] { 10, 11, 12, 13, 14 }, dashboard.UpcomingVaccinations.Select(v => v.Id).ToArray());
        Assert.Equal(new[] { 30, 31, 32, 33, 34 }, dashboard.OverdueVaccinations.Select(v => v.Id).ToArray());

        var adminDashboard = await h.As("admin", AppRoles.Admin).GetDashboardAsync();
        Assert.Equal(8, adminDashboard.UpcomingVaccinationCount);
        Assert.Equal(7, adminDashboard.OverdueVaccinationCount);
        var unrelatedVetDashboard = await h.As("vet-2", AppRoles.Veteriner).GetDashboardAsync();
        Assert.Equal(0, unrelatedVetDashboard.UpcomingVaccinationCount);
        Assert.Equal(0, unrelatedVetDashboard.OverdueVaccinationCount);
        Assert.Empty(unrelatedVetDashboard.UpcomingVaccinations);
        Assert.Empty(unrelatedVetDashboard.OverdueVaccinations);
    }

    [Fact]
    public async Task Undefined_period_is_rejected_instead_of_returning_unfiltered_history()
    {
        await using var h = await ClinicHarness.CreateAsync();
        Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() =>
            h.As().GetVaccinationsAsync(period: (VaccinationPeriod)999))).StatusCode);
    }
}
