using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class AppointmentSearchTests
{
    private static readonly DateOnly Day = new(2030, 1, 8);
    private static Appointment Visit(int id, int petId = 1, int vetId = 1, int serviceId = 1,
        AppointmentStatus status = AppointmentStatus.Pending, DateTime? start = null) => new()
    {
        Id = id, PetId = petId, VetId = vetId, ServiceId = serviceId,
        StartsAt = start ?? ClinicHarness.FutureStart,
        EndsAt = (start ?? ClinicHarness.FutureStart).AddMinutes(30),
        DurationMinutes = 30, Fee = 500, Status = status,
        ExamNote = status == AppointmentStatus.Completed ? $"Muayene {id}" : null,
        CreatedAtUtc = new(2030, 1, 1, 5, 0, 0, DateTimeKind.Utc)
    };

    private static async Task Add(ClinicHarness h, params Appointment[] appointments)
    {
        var db = h.Db();
        db.Appointments.AddRange(appointments);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Pages_have_a_stable_id_tiebreaker_without_duplicates_or_foreign_rows()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await Add(h, Enumerable.Range(101, 7).Select(id => Visit(id))
            .Append(Visit(999, petId: 2, start: ClinicHarness.FutureStart.AddDays(1))).ToArray());
        var collected = new List<int>();
        foreach (var pageNumber in new[] { 1, 2, 3 })
        {
            var page = await h.As().SearchAppointmentsAsync(new AppointmentSearchInput { Page = pageNumber, PageSize = 3 });
            Assert.Equal(pageNumber, page.Page);
            Assert.Equal(3, page.PageSize);
            Assert.Equal(7, page.TotalCount);
            Assert.Equal(3, page.TotalPages);
            Assert.Equal(pageNumber == 3 ? 1 : 3, page.Items.Count);
            collected.AddRange(page.Items.Select(a => a.Id));
        }
        Assert.Equal(new[] { 107, 106, 105, 104, 103, 102, 101 }, collected.ToArray());
        Assert.Equal(7, collected.Distinct().Count());
    }

    [Fact]
    public async Task All_filters_intersect_and_both_ends_of_the_local_day_are_included()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var midnight = Day.ToDateTime(TimeOnly.MinValue);
        await Add(h,
            Visit(10, status: AppointmentStatus.Approved, start: midnight),
            Visit(11, status: AppointmentStatus.Approved, start: midnight.AddHours(23).AddMinutes(59)),
            Visit(12, status: AppointmentStatus.Approved, start: midnight.AddMinutes(-1)),
            Visit(13, status: AppointmentStatus.Approved, start: midnight.AddDays(1)),
            Visit(14, serviceId: 2, status: AppointmentStatus.Approved),
            Visit(15, vetId: 2, status: AppointmentStatus.Approved),
            Visit(16, petId: 3, status: AppointmentStatus.Approved),
            Visit(17, status: AppointmentStatus.Pending));

        var page = await h.As().SearchAppointmentsAsync(new AppointmentSearchInput
        { Status = AppointmentStatus.Approved, Date = Day, PetId = 1, ServiceId = 1, VetId = 1 });
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(new[] { 11, 10 }, page.Items.Select(a => a.Id).ToArray());
        // DateOnly.MaxValue must not require adding another day to compute the upper bound.
        Assert.Empty((await h.As().SearchAppointmentsAsync(new AppointmentSearchInput { Date = DateOnly.MaxValue })).Items);
    }

    [Fact]
    public async Task Totals_are_computed_after_owner_and_veterinarian_authorization()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await Add(h, Visit(10), Visit(11, petId: 3, vetId: 2), Visit(12, petId: 2),
            Visit(13, petId: 2, vetId: 2), Visit(14, vetId: 2));

        var owner = await h.As().SearchAppointmentsAsync(new AppointmentSearchInput { PageSize = 1 });
        var vet = await h.As("vet-1", AppRoles.Veteriner).SearchAppointmentsAsync(new AppointmentSearchInput { PageSize = 1 });
        var admin = await h.As("admin", AppRoles.Admin).SearchAppointmentsAsync(new AppointmentSearchInput { PageSize = 1 });
        Assert.Equal(3, owner.TotalCount);
        Assert.Equal(3, owner.TotalPages);
        Assert.Single(owner.Items);
        Assert.NotEqual(2, owner.Items[0].PetId);
        Assert.Equal(2, vet.TotalCount);
        Assert.Equal(2, vet.TotalPages);
        Assert.Equal(1, Assert.Single(vet.Items).VetId);
        Assert.Equal(5, admin.TotalCount);
        Assert.Equal(5, admin.TotalPages);
        Assert.Equal(2, (await h.As().SearchAppointmentsAsync(new AppointmentSearchInput { VetId = 2 })).TotalCount);
        Assert.Equal(0, (await h.As("vet-1", AppRoles.Veteriner)
            .SearchAppointmentsAsync(new AppointmentSearchInput { VetId = 2 })).TotalCount);
    }

    [Theory]
    [InlineData(AppointmentStatus.Cancelled)]
    [InlineData(AppointmentStatus.Rejected)]
    public async Task Vet_can_filter_own_terminal_visit_without_gaining_access_to_health_records(AppointmentStatus status)
    {
        await using var h = await ClinicHarness.CreateAsync();
        await Add(h, Visit(10, status: status), Visit(11, vetId: 2, status: AppointmentStatus.Completed));
        var vet = h.As("vet-1", AppRoles.Veteriner);

        var page = await vet.SearchAppointmentsAsync(new AppointmentSearchInput { PetId = 1, Status = status });
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(10, Assert.Single(page.Items).Id);
        Assert.Equal(1, Assert.Single((await vet.GetAppointmentFiltersAsync()).Pets).Id);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => vet.GetPetHealthAsync(1))).StatusCode);
    }

    [Fact]
    public async Task Filter_options_preserve_inactive_history_and_only_visible_distinct_metadata()
    {
        await using var h = await ClinicHarness.CreateAsync();
        var db = h.Db();
        (await db.Services.SingleAsync(s => s.Id == 1)).IsActive = false;
        (await db.Veterinarians.SingleAsync(v => v.Id == 1)).IsActive = false;
        await db.SaveChangesAsync();
        await Add(h, Visit(10, status: AppointmentStatus.Cancelled), Visit(11, status: AppointmentStatus.Completed),
            Visit(12, petId: 3, vetId: 2, serviceId: 2), Visit(13, petId: 2, vetId: 2, serviceId: 3));

        var options = await h.As().GetAppointmentFiltersAsync();
        Assert.Equal(new[] { 3, 1 }, options.Pets.Select(p => p.Id).ToArray());
        Assert.Equal(new[] { 2, 1 }, options.Services.Select(s => s.Id).ToArray());
        Assert.Equal(new[] { 2, 1 }, options.Vets.Select(v => v.Id).ToArray());
        Assert.DoesNotContain(options.Pets, p => p.Name == "Luna");
        Assert.DoesNotContain(options.Services, s => s.Name == "Cerrahi");
        var inactive = await h.As().SearchAppointmentsAsync(new AppointmentSearchInput { ServiceId = 1, VetId = 1 });
        Assert.Equal(2, inactive.TotalCount);

        var vetOptions = await h.As("vet-1", AppRoles.Veteriner).GetAppointmentFiltersAsync();
        Assert.Equal(1, Assert.Single(vetOptions.Pets).Id);
        Assert.Equal(1, Assert.Single(vetOptions.Services).Id);
        Assert.Equal(1, Assert.Single(vetOptions.Vets).Id);
        Assert.Equal(3, (await h.As("admin", AppRoles.Admin).GetAppointmentFiltersAsync()).Pets.Count);
    }

    [Fact]
    public async Task Invalid_page_sizes_identifiers_and_status_are_rejected()
    {
        await using var h = await ClinicHarness.CreateAsync();
        foreach (var input in new[]
        {
            new AppointmentSearchInput { Page = 0 }, new AppointmentSearchInput { Page = -1 },
            new AppointmentSearchInput { PageSize = 0 }, new AppointmentSearchInput { PageSize = 51 },
            new AppointmentSearchInput { PetId = 0 }, new AppointmentSearchInput { PetId = -1 },
            new AppointmentSearchInput { ServiceId = 0 }, new AppointmentSearchInput { ServiceId = -1 },
            new AppointmentSearchInput { VetId = 0 }, new AppointmentSearchInput { VetId = -1 },
            new AppointmentSearchInput { Status = (AppointmentStatus)999 }
        })
            Assert.Equal(400, (await Assert.ThrowsAsync<ClinicException>(() => h.As().SearchAppointmentsAsync(input))).StatusCode);
    }

    [Fact]
    public async Task Oversized_page_is_clamped_without_overflow_and_empty_filters_have_no_phantom_page()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await Add(h, Visit(10), Visit(11), Visit(12));
        var last = await h.As().SearchAppointmentsAsync(new AppointmentSearchInput { Page = int.MaxValue, PageSize = 2 });
        Assert.Equal(2, last.Page);
        Assert.Equal(2, last.TotalPages);
        Assert.Equal(3, last.TotalCount);
        Assert.Equal(10, Assert.Single(last.Items).Id);
        foreach (var input in new[]
        {
            new AppointmentSearchInput { Page = int.MaxValue, ServiceId = 999 },
            new AppointmentSearchInput { Page = int.MaxValue, VetId = 999 },
            new AppointmentSearchInput { Page = int.MaxValue, PetId = 3 }
        })
        {
            var empty = await h.As().SearchAppointmentsAsync(input);
            Assert.Equal(1, empty.Page);
            Assert.Equal(0, empty.TotalPages);
            Assert.Equal(0, empty.TotalCount);
            Assert.Empty(empty.Items);
        }
    }

    [Fact]
    public async Task Foreign_and_missing_pet_filters_are_not_found_even_if_other_filters_are_empty()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await Add(h, Visit(10), Visit(11, petId: 2, vetId: 2));
        foreach (var petId in new[] { 2, 999 })
            Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As()
                .SearchAppointmentsAsync(new AppointmentSearchInput { PetId = petId, ServiceId = 999 }))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<ClinicException>(() => h.As("vet-1", AppRoles.Veteriner)
            .SearchAppointmentsAsync(new AppointmentSearchInput { PetId = 2 }))).StatusCode);
        Assert.Equal(1, (await h.As("admin", AppRoles.Admin)
            .SearchAppointmentsAsync(new AppointmentSearchInput { PetId = 2 })).TotalCount);
    }

    [Fact]
    public async Task Legacy_list_and_paged_search_return_the_same_authorized_date_and_status_results()
    {
        await using var h = await ClinicHarness.CreateAsync();
        await Add(h,
            Visit(10, status: AppointmentStatus.Completed),
            Visit(11, petId: 3, vetId: 2, status: AppointmentStatus.Completed, start: ClinicHarness.FutureStart.AddHours(1)),
            Visit(12, petId: 2, status: AppointmentStatus.Completed),
            Visit(13, status: AppointmentStatus.Pending),
            Visit(14, status: AppointmentStatus.Completed, start: ClinicHarness.FutureStart.AddDays(1)));
        var legacy = await h.As().GetAppointmentsAsync(AppointmentStatus.Completed, Day);
        var page = await h.As().SearchAppointmentsAsync(new AppointmentSearchInput
        { Status = AppointmentStatus.Completed, Date = Day, PageSize = 50 });
        Assert.Equal(new[] { 11, 10 }, legacy.Select(a => a.Id).ToArray());
        Assert.Equal(legacy, page.Items);
        Assert.Equal(legacy.Count, page.TotalCount);
    }
}
