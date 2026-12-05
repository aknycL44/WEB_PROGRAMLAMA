using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PatiRota.Web.Data;
using PatiRota.Web.Models;
using Xunit;

namespace PatiRota.Tests;

public sealed class AppointmentHistoryMigrationTests
{
    [Fact]
    public async Task Upgrading_an_existing_database_preserves_the_visit_without_inventing_history()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options;
        await using var db = new ApplicationDbContext(options);
        const string initialMigration = "20261129090910_InitialCreate";
        await db.GetService<IMigrator>().MigrateAsync(initialMigration);
        Assert.Equal(initialMigration, Assert.Single(await db.Database.GetAppliedMigrationsAsync()));

        var owner = new ApplicationUser { Id = "legacy-owner", UserName = "legacy-owner", FullName = "Eski kayıt sahibi" };
        var vetUser = new ApplicationUser { Id = "legacy-vet", UserName = "legacy-vet", FullName = "Eski kayıt hekimi" };
        var pet = new Pet
        {
            Owner = owner, Name = "Pamuk", Species = "Kedi", Breed = "Tekir", BirthDate = new(2024, 1, 1), Weight = 4.25m
        };
        var service = new ClinicServiceEntity { Name = "Eski muayene", DurationMinutes = 45, Price = 975.50m };
        var vet = new Veterinarian { User = vetUser, FullName = "Eski kayıt hekimi", Specialty = "Küçük hayvan" };
        var startsAt = new DateTime(2026, 11, 25, 10, 0, 0);
        var createdAt = new DateTime(2026, 11, 24, 8, 15, 0, DateTimeKind.Utc);
        const string note = "Önceki muayene notu: kontrol önerildi.";
        var appointment = new Appointment
        {
            Pet = pet, Service = service, Vet = vet,
            StartsAt = startsAt, EndsAt = startsAt.AddMinutes(45), DurationMinutes = 45, Fee = 975.50m,
            Status = AppointmentStatus.Completed, ExamNote = note, CreatedAtUtc = createdAt
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        var appointmentId = appointment.Id;
        var petId = pet.Id;
        var serviceId = service.Id;
        var vetId = vet.Id;
        db.ChangeTracker.Clear();

        await db.Database.MigrateAsync();

        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        var saved = await db.Appointments.AsNoTracking().Include(a => a.Pet).ThenInclude(p => p.Owner)
            .Include(a => a.Service).Include(a => a.Vet).ThenInclude(v => v.User).SingleAsync();
        Assert.Equal(appointmentId, saved.Id);
        Assert.Equal(petId, saved.PetId);
        Assert.Equal(serviceId, saved.ServiceId);
        Assert.Equal(vetId, saved.VetId);
        Assert.Equal(startsAt, saved.StartsAt);
        Assert.Equal(startsAt.AddMinutes(45), saved.EndsAt);
        Assert.Equal(45, saved.DurationMinutes);
        Assert.Equal(975.50m, saved.Fee);
        Assert.Equal(AppointmentStatus.Completed, saved.Status);
        Assert.Equal(note, saved.ExamNote);
        Assert.Equal(createdAt, saved.CreatedAtUtc);
        Assert.Equal("Pamuk", saved.Pet.Name);
        Assert.Equal(owner.Id, saved.Pet.Owner.Id);
        Assert.Equal("Eski muayene", saved.Service.Name);
        Assert.Equal(vetUser.Id, saved.Vet.User.Id);
        Assert.Empty(await db.AppointmentHistoryEntries.AsNoTracking().ToListAsync());
    }
}
