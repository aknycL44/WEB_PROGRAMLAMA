using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class VetDirectoryTests
{
    private static async Task DeactivateVetAndService(ClinicHarness h)
    {
        var db = h.Db();
        (await db.Veterinarians.SingleAsync(v => v.Id == 2)).IsActive = false;
        (await db.Services.SingleAsync(s => s.Id == 1)).IsActive = false;
        await db.SaveChangesAsync();
    }

    private static void AssertSameProfile(VetDto listed, VetDto detail)
    {
        Assert.Equal((listed.Id, listed.UserId, listed.FullName, listed.Specialty, listed.Biography, listed.IsActive),
            (detail.Id, detail.UserId, detail.FullName, detail.Specialty, detail.Biography, detail.IsActive));
        Assert.Equal(listed.ServiceIds, detail.ServiceIds);
        Assert.Equal(listed.ServiceNames, detail.ServiceNames);
        Assert.Equal(listed.Availability, detail.Availability);
    }

    [Theory]
    [InlineData("owner-1", AppRoles.Uye)]
    [InlineData("vet-2", AppRoles.Veteriner)]
    public async Task Inactive_profiles_and_services_are_hidden_from_non_admins_even_when_filtering(string userId, string role)
    {
        await using var h = await ClinicHarness.CreateAsync();
        await DeactivateVetAndService(h);
        var service = h.As(userId, role);

        var visible = Assert.Single(await service.GetVetsAsync());
        Assert.Equal(1, visible.Id);
        Assert.Equal(2, Assert.Single(visible.ServiceIds));
        Assert.Equal("Bakım", Assert.Single(visible.ServiceNames));
        Assert.Equal(6, visible.Availability.Count);
        AssertSameProfile(visible, await service.GetVetAsync(1));
        AssertSameProfile(visible, Assert.Single(await service.GetVetsAsync(2)));
        Assert.Empty(await service.GetVetsAsync(1));
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => service.GetVetAsync(2))).StatusCode);
    }

    [Fact]
    public async Task Admin_can_filter_by_an_inactive_service_and_open_an_inactive_profile()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await DeactivateVetAndService(h);
        var admin = h.As("admin", AppRoles.Admin);

        var results = await admin.GetVetsAsync(1);
        Assert.Equal(new[] { 2, 1 }, results.Select(v => v.Id).ToArray());
        Assert.False(results[0].IsActive);
        Assert.All(results, v => Assert.Contains((1, "Muayene"), v.ServiceIds.Zip(v.ServiceNames)));
        AssertSameProfile(results[0], await admin.GetVetAsync(2));
    }

    [Fact]
    public async Task Service_filter_keeps_every_offering_and_shift_once_for_identically_named_vets()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var admin = h.As("admin", AppRoles.Admin);
        var shifts = Enumerable.Range(1, 6).SelectMany(day => new[]
        {
            new AvailabilityInput { DayOfWeek = (DayOfWeek)day, StartTime = new(9, 0), EndTime = new(12, 0) },
            new AvailabilityInput { DayOfWeek = (DayOfWeek)day, StartTime = new(13, 0), EndTime = new(18, 0) }
        }).ToList();
        await admin.SaveVetAsync(1, new VetInput
        {
            UserId = "vet-1", FullName = "Emre", Specialty = "Cerrahi", Biography = "Test profili",
            ServiceIds = [3, 1, 2], Availability = shifts
        });

        var owner = h.As();
        var all = await owner.GetVetsAsync();
        Assert.Equal(new[] { 1, 2 }, all.Select(v => v.Id).ToArray());
        var match = Assert.Single(await owner.GetVetsAsync(3));
        AssertSameProfile(all[0], match);
        AssertSameProfile(match, await owner.GetVetAsync(1));
        Assert.Equal(3, match.ServiceIds.Count);
        Assert.Equal(3, match.ServiceNames.Count);
        Assert.Equal(new[] { (1, "Muayene"), (2, "Bakım"), (3, "Cerrahi") },
            match.ServiceIds.Zip(match.ServiceNames).OrderBy(pair => pair.First).ToArray());
        Assert.Equal(shifts.Select(s => (s.DayOfWeek, s.StartTime, s.EndTime)),
            match.Availability.Select(s => (s.DayOfWeek, s.StartTime, s.EndTime)));
        Assert.Equal(12, match.Availability.Select(s => s.Id).Distinct().Count());
        Assert.Equal(6, all[1].Availability.Count);
        Assert.DoesNotContain(3, all[1].ServiceIds);
    }

    [Fact]
    public async Task An_active_profile_can_have_no_currently_bookable_services()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        await db.Services.ExecuteUpdateAsync(s => s.SetProperty(service => service.IsActive, false));
        var owner = h.As();

        var profile = await owner.GetVetAsync(1);
        Assert.Empty(profile.ServiceIds);
        Assert.Empty(profile.ServiceNames);
        Assert.Equal(6, profile.Availability.Count);
        AssertSameProfile(profile, Assert.Single(await owner.GetVetsAsync(), v => v.Id == 1));
        Assert.Empty(await owner.GetBookingVetsAsync());
    }

    [Fact]
    public async Task Booking_options_exclude_inactive_vets_and_services_even_for_admins()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await DeactivateVetAndService(h);
        var admin = h.As("admin", AppRoles.Admin);

        Assert.Equal(2, (await admin.GetVetsAsync()).Count);
        foreach (var user in new[] { admin, h.As() })
        {
            var option = Assert.Single(await user.GetBookingVetsAsync());
            Assert.Equal(1, option.Id);
            Assert.Equal(2, Assert.Single(option.ServiceIds));
        }
    }

    [Fact]
    public async Task Invalid_filters_are_distinct_from_unknown_services_and_missing_profiles()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var owner = h.As();

        foreach (var id in new[] { -1, 0 })
            Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => owner.GetVetsAsync(id))).StatusCode);
        Assert.Empty(await owner.GetVetsAsync(3)); // A real service with no assigned vet.
        Assert.Empty(await owner.GetVetsAsync(int.MaxValue));
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => owner.GetVetAsync(int.MaxValue))).StatusCode);
    }
}
