using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PatiRota.Web.Data;
using PatiRota.Web.Models;
using PatiRota.Web.Services;

namespace PatiRota.Tests;

internal sealed class TestClock : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = new(2030, 1, 7, 5, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => UtcNow;
}

internal sealed class TestHttpContextAccessor : IHttpContextAccessor
{
    public HttpContext? HttpContext { get; set; }
}

// A real SQLite file is required: InMemory cannot exercise the transaction/overlap guarantee.
internal sealed class ClinicHarness : IAsyncDisposable
{
    private readonly string databasePath = Path.Combine(Path.GetTempPath(), $"patirota-test-{Guid.NewGuid():N}.db");
    private readonly List<ApplicationDbContext> contexts = [];
    public TestClock Clock { get; } = new();
    public static DateTime FutureStart => new(2030, 1, 8, 10, 0, 0);

    public ApplicationDbContext Db()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            // Catch accidental service × availability joins in directory, edit and booking queries.
            .ConfigureWarnings(w => w.Throw(RelationalEventId.MultipleCollectionIncludeWarning))
            .UseSqlite($"Data Source={databasePath};Default Timeout=5;Pooling=False").Options;
        var context = new ApplicationDbContext(options);
        contexts.Add(context);
        return context;
    }

    public ClinicService As(string userId = "owner-1", string role = AppRoles.Uye)
    {
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim(ClaimTypes.Name, userId),
            new Claim(ClaimTypes.Role, role)
        ], "Test");
        var accessor = new TestHttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        // Each call has its own scoped DbContext, exactly as separate HTTP requests do.
        return new ClinicService(Db(), accessor, new ClinicClock(Clock));
    }

    public static async Task<ClinicHarness> CreateAsync()
    {
        var harness = new ClinicHarness();
        var db = harness.Db();
        await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(
            new ApplicationUser { Id = "owner-1", UserName = "deniz", FullName = "Deniz", Email = "deniz@test.local" },
            new ApplicationUser { Id = "owner-2", UserName = "ece", FullName = "Ece", Email = "ece@test.local" },
            new ApplicationUser { Id = "vet-1", UserName = "selin", FullName = "Selin", Email = "selin@test.local" },
            new ApplicationUser { Id = "vet-2", UserName = "emre", FullName = "Emre", Email = "emre@test.local" },
            new ApplicationUser { Id = "admin", UserName = "admin", FullName = "Admin", Email = "admin@test.local" });
        db.Roles.AddRange(new IdentityRole { Id = "owner-role", Name = AppRoles.Uye },
            new IdentityRole { Id = "vet-role", Name = AppRoles.Veteriner },
            new IdentityRole { Id = "admin-role", Name = AppRoles.Admin });
        db.UserRoles.AddRange(new IdentityUserRole<string> { UserId = "owner-1", RoleId = "owner-role" },
            new IdentityUserRole<string> { UserId = "owner-2", RoleId = "owner-role" },
            new IdentityUserRole<string> { UserId = "vet-1", RoleId = "vet-role" },
            new IdentityUserRole<string> { UserId = "vet-2", RoleId = "vet-role" },
            new IdentityUserRole<string> { UserId = "admin", RoleId = "admin-role" });
        db.Clinics.Add(new Clinic { Id = 1, Name = "Test kliniği", Address = "Sakarya", Phone = "02640000000", OpenDaysMask = 126 });
        db.Services.AddRange(
            new ClinicServiceEntity { Id = 1, Name = "Muayene", DurationMinutes = 30, Price = 500 },
            new ClinicServiceEntity { Id = 2, Name = "Bakım", DurationMinutes = 60, Price = 900 },
            new ClinicServiceEntity { Id = 3, Name = "Cerrahi", DurationMinutes = 120, Price = 2500 });
        foreach (var id in new[] { 1, 2 })
        {
            db.Veterinarians.Add(new Veterinarian
            {
                Id = id, UserId = $"vet-{id}", FullName = id == 1 ? "Selin" : "Emre", Specialty = "Küçük hayvan",
                VetServices = [new VetService { ServiceId = 1 }, new VetService { ServiceId = 2 }],
                Availability = Enumerable.Range(1, 6).Select(day => new VetAvailability
                {
                    DayOfWeek = (DayOfWeek)day, StartTime = new(9, 0), EndTime = new(18, 0)
                }).ToList()
            });
        }
        db.Pets.AddRange(
            new Pet { Id = 1, OwnerId = "owner-1", Name = "Pamuk", Species = "Kedi", Breed = "Tekir", BirthDate = new(2024, 1, 1), Weight = 4 },
            new Pet { Id = 2, OwnerId = "owner-2", Name = "Luna", Species = "Kedi", Breed = "Tekir", BirthDate = new(2024, 1, 1), Weight = 3 },
            new Pet { Id = 3, OwnerId = "owner-1", Name = "Milo", Species = "Köpek", Breed = "Melez", BirthDate = new(2024, 1, 1), Weight = 8 });
        db.Vaccinations.AddRange(
            new Vaccination { Id = 1, PetId = 1, Name = "Karma", GivenOn = new(2029, 1, 1), NextDueOn = new(2030, 1, 10) },
            new Vaccination { Id = 2, PetId = 2, Name = "Karma", GivenOn = new(2029, 1, 1), NextDueOn = new(2030, 1, 11) });
        await db.SaveChangesAsync();
        return harness;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var context in contexts) await context.DisposeAsync();
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            if (File.Exists(databasePath + suffix)) File.Delete(databasePath + suffix);
    }
}
