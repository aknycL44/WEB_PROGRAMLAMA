using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Models;

namespace PatiRota.Web.Data;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Clinic> Clinics => Set<Clinic>();
    public DbSet<ClinicServiceEntity> Services => Set<ClinicServiceEntity>();
    public DbSet<Veterinarian> Veterinarians => Set<Veterinarian>();
    public DbSet<VetService> VetServices => Set<VetService>();
    public DbSet<VetAvailability> VetAvailabilities => Set<VetAvailability>();
    public DbSet<Pet> Pets => Set<Pet>();
    public DbSet<Vaccination> Vaccinations => Set<Vaccination>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<AppointmentHistoryEntry> AppointmentHistoryEntries => Set<AppointmentHistoryEntry>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<ApplicationUser>().Property(x => x.FullName).HasMaxLength(150);
        b.Entity<Clinic>().ToTable("Clinics", t => t.HasCheckConstraint("CK_Clinic_Singleton", "Id = 1"));
        b.Entity<Clinic>().Property(x => x.Name).HasMaxLength(150);
        b.Entity<Clinic>().Property(x => x.Address).HasMaxLength(500);
        b.Entity<Clinic>().Property(x => x.Phone).HasMaxLength(30);
        b.Entity<ClinicServiceEntity>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<ClinicServiceEntity>().Property(x => x.Description).HasMaxLength(1000);
        b.Entity<ClinicServiceEntity>().Property(x => x.Price).HasPrecision(12, 2);
        b.Entity<Veterinarian>().HasIndex(x => x.UserId).IsUnique();
        b.Entity<Veterinarian>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Veterinarian>().Property(x => x.FullName).HasMaxLength(150);
        b.Entity<Veterinarian>().Property(x => x.Specialty).HasMaxLength(200);
        b.Entity<Veterinarian>().Property(x => x.Biography).HasMaxLength(2000);
        b.Entity<VetService>().HasKey(x => new { x.VetId, x.ServiceId });
        b.Entity<VetService>().HasOne(x => x.Vet).WithMany(x => x.VetServices).HasForeignKey(x => x.VetId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<VetService>().HasOne(x => x.Service).WithMany(x => x.VetServices).HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<VetAvailability>().HasOne(x => x.Vet).WithMany(x => x.Availability).HasForeignKey(x => x.VetId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<VetAvailability>().HasIndex(x => new { x.VetId, x.DayOfWeek });
        b.Entity<Pet>().HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Pet>().Property(x => x.Name).HasMaxLength(100);
        b.Entity<Pet>().Property(x => x.Species).HasMaxLength(80);
        b.Entity<Pet>().Property(x => x.Breed).HasMaxLength(100);
        b.Entity<Pet>().Property(x => x.Weight).HasPrecision(8, 2);
        b.Entity<Pet>().HasIndex(x => x.OwnerId);
        b.Entity<Vaccination>().HasOne(x => x.Pet).WithMany(x => x.Vaccinations).HasForeignKey(x => x.PetId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Vaccination>().Property(x => x.Name).HasMaxLength(150);
        b.Entity<Vaccination>().Property(x => x.Notes).HasMaxLength(2000);
        b.Entity<Vaccination>().HasIndex(x => new { x.PetId, x.NextDueOn });
        b.Entity<Appointment>().HasOne(x => x.Pet).WithMany(x => x.Appointments).HasForeignKey(x => x.PetId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appointment>().HasOne(x => x.Service).WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appointment>().HasOne(x => x.Vet).WithMany().HasForeignKey(x => x.VetId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appointment>().Property(x => x.Fee).HasPrecision(12, 2);
        b.Entity<Appointment>().Property(x => x.ExamNote).HasMaxLength(5000);
        b.Entity<Appointment>().HasIndex(x => new { x.VetId, x.StartsAt, x.EndsAt });
        b.Entity<Appointment>().HasIndex(x => new { x.PetId, x.StartsAt, x.EndsAt });
        b.Entity<AppointmentHistoryEntry>().HasOne(x => x.Appointment).WithMany()
            .HasForeignKey(x => x.AppointmentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AppointmentHistoryEntry>().HasIndex(x => new { x.AppointmentId, x.OccurredAtUtc, x.Id });
        b.Entity<AppointmentHistoryEntry>().Property(x => x.ActorName).HasMaxLength(150);
        b.Entity<AppointmentHistoryEntry>().Property(x => x.ActorRole).HasMaxLength(20);
        b.Entity<AppointmentHistoryEntry>().Property(x => x.OwnerId).HasMaxLength(450);
        b.Entity<AppointmentHistoryEntry>().Property(x => x.VetUserId).HasMaxLength(450);
        b.Entity<AppointmentHistoryEntry>().Property(x => x.PetName).HasMaxLength(100);
        b.Entity<AppointmentHistoryEntry>().Property(x => x.ServiceName).HasMaxLength(100);
        b.Entity<AppointmentHistoryEntry>().Property(x => x.VetName).HasMaxLength(150);
    }
}
