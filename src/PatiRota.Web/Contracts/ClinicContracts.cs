using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using PatiRota.Web.Models;

namespace PatiRota.Web.Contracts;

public sealed record ServiceDto(int Id, string Name, string Description, int DurationMinutes, decimal Price, bool IsActive);
public sealed record AvailabilityDto(int Id, DayOfWeek DayOfWeek, TimeOnly StartTime, TimeOnly EndTime);
public sealed record VetDto(int Id, string UserId, string FullName, string Specialty, string Biography, bool IsActive,
    List<int> ServiceIds, List<string> ServiceNames, List<AvailabilityDto> Availability);
public sealed record BookingVetOption(int Id, string FullName, List<int> ServiceIds);
public sealed record UserOptionDto(string Id, string FullName, string Email);
public sealed record PetDto(int Id, string OwnerId, string OwnerName, string Name, string Species, string Breed, DateOnly BirthDate, decimal Weight);
public sealed record VaccinationDto(int Id, int PetId, string PetName, string Name, DateOnly GivenOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateOnly? NextDueOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Notes);
public enum VaccinationPeriod { All, Upcoming, Overdue, Unscheduled }
public sealed record AppointmentDto(int Id, int PetId, string PetName, string OwnerName, int ServiceId, string ServiceName,
    int VetId, string VetName, DateTime StartsAt, DateTime EndsAt, int DurationMinutes, decimal Fee, AppointmentStatus Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ExamNote);
public sealed record PetHealthDto(PetDto Pet, List<AppointmentDto> Appointments, List<VaccinationDto> Vaccinations, DateTime GeneratedAt);
public sealed record ClinicDto(string Name, string Address, string Phone, TimeOnly OpeningTime, TimeOnly ClosingTime, List<DayOfWeek> OpenDays);
public sealed record SlotDto(int VetId, string VetName, DateTime StartsAt, DateTime EndsAt);
public sealed record ReportRowDto(int ServiceId, string ServiceName, int AppointmentCount, int CompletedCount, decimal Revenue);
public sealed record DashboardDto(int PetCount, int AppointmentCount, int PendingCount, int UpcomingVaccinationCount,
    List<AppointmentDto> UpcomingAppointments, List<VaccinationDto> UpcomingVaccinations,
    int OverdueVaccinationCount, List<VaccinationDto> OverdueVaccinations);

public sealed class ServiceInput
{
    [Required(ErrorMessage = "Hizmet adı zorunludur."), StringLength(100), Display(Name = "Hizmet adı")]
    public string Name { get; set; } = "";
    [StringLength(1000, ErrorMessage = "Açıklama en fazla {1} karakter olabilir."), Display(Name = "Açıklama")]
    public string? Description { get; set; }
    [Range(5, 480), Display(Name = "Süre (dakika)")]
    public int DurationMinutes { get; set; } = 30;
    [Range(typeof(decimal), "0", "1000000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true), Display(Name = "Ücret (₺)")]
    public decimal Price { get; set; }
    [Display(Name = "Aktif")]
    public bool IsActive { get; set; } = true;
}

public sealed class AvailabilityInput
{
    [EnumDataType(typeof(DayOfWeek)), Display(Name = "Gün")]
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Monday;
    [Display(Name = "Başlangıç")]
    public TimeOnly StartTime { get; set; } = new(9, 0);
    [Display(Name = "Bitiş")]
    public TimeOnly EndTime { get; set; } = new(18, 0);
}

public sealed class VetInput
{
    [Required, Display(Name = "Veteriner kullanıcı hesabı")]
    public string UserId { get; set; } = "";
    [Required, StringLength(150), Display(Name = "Ad soyad")]
    public string FullName { get; set; } = "";
    [Required, StringLength(200), Display(Name = "Uzmanlık alanı")]
    public string Specialty { get; set; } = "";
    [StringLength(2000, ErrorMessage = "Hakkında alanı en fazla {1} karakter olabilir."), Display(Name = "Hakkında")]
    public string? Biography { get; set; }
    [Display(Name = "Aktif")]
    public bool IsActive { get; set; } = true;
    [MinLength(1, ErrorMessage = "En az bir hizmet seçin."), Display(Name = "Hizmetler")]
    public List<int> ServiceIds { get; set; } = [];
    [MinLength(1, ErrorMessage = "En az bir çalışma aralığı girin.")]
    public List<AvailabilityInput> Availability { get; set; } = [];
}

public sealed class PetInput
{
    [Display(Name = "Hayvan sahibi")]
    public string? OwnerId { get; set; }
    [Required, StringLength(100), Display(Name = "Evcil hayvan adı")]
    public string Name { get; set; } = "";
    [Required, StringLength(80), Display(Name = "Tür")]
    public string Species { get; set; } = "Kedi";
    [Required, StringLength(100), Display(Name = "Irk")]
    public string Breed { get; set; } = "";
    [DataType(DataType.Date), Display(Name = "Doğum tarihi")]
    public DateOnly BirthDate { get; set; } = new(2024, 1, 1);
    [Range(typeof(decimal), "0.01", "1500", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true), Display(Name = "Kilo (kg)")]
    public decimal Weight { get; set; } = 1;
}

public sealed class VaccinationInput
{
    [Range(1, int.MaxValue), Display(Name = "Evcil hayvan")]
    public int PetId { get; set; }
    [Required, StringLength(150), Display(Name = "Aşı adı")]
    public string Name { get; set; } = "";
    [DataType(DataType.Date), Display(Name = "Yapıldığı tarih")]
    public DateOnly GivenOn { get; set; }
    [DataType(DataType.Date), Display(Name = "Sonraki doz tarihi")]
    public DateOnly? NextDueOn { get; set; }
    [StringLength(2000), Display(Name = "Not")]
    public string? Notes { get; set; }
}

public sealed class AppointmentInput
{
    [Range(1, int.MaxValue), Display(Name = "Evcil hayvan")]
    public int PetId { get; set; }
    [Range(1, int.MaxValue), Display(Name = "Hizmet")]
    public int ServiceId { get; set; }
    [Range(1, int.MaxValue), Display(Name = "Veteriner hekim")]
    public int VetId { get; set; }
    [DataType(DataType.DateTime), Display(Name = "Randevu tarihi ve saati")]
    public DateTime StartsAt { get; set; }
}

public sealed class ClinicInput
{
    [Required, StringLength(150), Display(Name = "Klinik adı")]
    public string Name { get; set; } = "PatiRota Veteriner Kliniği";
    [Required, StringLength(500), Display(Name = "Adres")]
    public string Address { get; set; } = "";
    [Required, StringLength(30), Phone, Display(Name = "Telefon")]
    public string Phone { get; set; } = "";
    [Display(Name = "Açılış saati")]
    public TimeOnly OpeningTime { get; set; } = new(9, 0);
    [Display(Name = "Kapanış saati")]
    public TimeOnly ClosingTime { get; set; } = new(18, 0);
    [MinLength(1, ErrorMessage = "En az bir çalışma günü seçin."), Display(Name = "Çalışma günleri")]
    public List<DayOfWeek> OpenDays { get; set; } = [];
}

public sealed class ClinicException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
