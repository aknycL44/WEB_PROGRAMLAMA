using Microsoft.AspNetCore.Identity;

namespace PatiRota.Web.Models;

public static class AppRoles
{
    public const string Admin = "Admin";
    public const string Veteriner = "Veteriner";
    public const string Uye = "Uye";
}

public sealed class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = "";
}

public sealed class Clinic
{
    public int Id { get; set; } = 1;
    public string Name { get; set; } = "PatiRota Veteriner Kliniği";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public TimeOnly OpeningTime { get; set; } = new(9, 0);
    public TimeOnly ClosingTime { get; set; } = new(18, 0);
    // Sunday is bit 0, Saturday bit 6. A single clinic is supported.
    public int OpenDaysMask { get; set; } = 126;
}

public sealed class ClinicServiceEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int DurationMinutes { get; set; } = 30;
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
    public List<VetService> VetServices { get; set; } = [];
}

public sealed class Veterinarian
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public ApplicationUser User { get; set; } = null!;
    public string FullName { get; set; } = "";
    public string Specialty { get; set; } = "";
    public string Biography { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public List<VetService> VetServices { get; set; } = [];
    public List<VetAvailability> Availability { get; set; } = [];
}

public sealed class VetService
{
    public int VetId { get; set; }
    public Veterinarian Vet { get; set; } = null!;
    public int ServiceId { get; set; }
    public ClinicServiceEntity Service { get; set; } = null!;
}

public sealed class VetAvailability
{
    public int Id { get; set; }
    public int VetId { get; set; }
    public Veterinarian Vet { get; set; } = null!;
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
}

public sealed class Pet
{
    public int Id { get; set; }
    public string OwnerId { get; set; } = "";
    public ApplicationUser Owner { get; set; } = null!;
    public string Name { get; set; } = "";
    public string Species { get; set; } = "";
    public string Breed { get; set; } = "";
    public DateOnly BirthDate { get; set; }
    public decimal Weight { get; set; }
    public List<Appointment> Appointments { get; set; } = [];
    public List<Vaccination> Vaccinations { get; set; } = [];
}

public sealed class Vaccination
{
    public int Id { get; set; }
    public int PetId { get; set; }
    public Pet Pet { get; set; } = null!;
    public string Name { get; set; } = "";
    public DateOnly GivenOn { get; set; }
    public DateOnly? NextDueOn { get; set; }
    public string? Notes { get; set; }
}

public enum AppointmentStatus { Pending, Approved, Rejected, Completed, Cancelled }

public sealed class Appointment
{
    public int Id { get; set; }
    public int PetId { get; set; }
    public Pet Pet { get; set; } = null!;
    public int ServiceId { get; set; }
    public ClinicServiceEntity Service { get; set; } = null!;
    public int VetId { get; set; }
    public Veterinarian Vet { get; set; } = null!;
    // Clinic local time (Europe/Istanbul); service snapshots survive price/duration edits.
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public int DurationMinutes { get; set; }
    public decimal Fee { get; set; }
    public AppointmentStatus Status { get; set; } = AppointmentStatus.Pending;
    public string? ExamNote { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
