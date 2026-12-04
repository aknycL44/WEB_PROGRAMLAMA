using System.ComponentModel.DataAnnotations;
using PatiRota.Web.Models;

namespace PatiRota.Web.Contracts;

public sealed class AppointmentSearchInput
{
    [EnumDataType(typeof(AppointmentStatus), ErrorMessage = "Geçerli bir randevu durumu seçin.")]
    public AppointmentStatus? Status { get; set; }
    public DateOnly? Date { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Geçerli bir hayvan kimliği seçin.")]
    public int? PetId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Geçerli bir hizmet kimliği seçin.")]
    public int? ServiceId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Geçerli bir hekim kimliği seçin.")]
    public int? VetId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Sayfa numarası en az 1 olmalıdır.")]
    public int Page { get; set; } = 1;
    [Range(1, 50, ErrorMessage = "Sayfadaki kayıt sayısı 1 ile 50 arasında olmalıdır.")]
    public int PageSize { get; set; } = 10;
}

public sealed record AppointmentPageDto(List<AppointmentDto> Items, int Page, int PageSize, int TotalCount, int TotalPages);
public sealed record FilterOptionDto(int Id, string Name);
public sealed record AppointmentFilterOptionsDto(List<FilterOptionDto> Pets, List<FilterOptionDto> Services, List<FilterOptionDto> Vets);
