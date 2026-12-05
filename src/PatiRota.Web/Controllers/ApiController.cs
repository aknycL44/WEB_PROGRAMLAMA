using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PatiRota.Web.Contracts;
using PatiRota.Web.Infrastructure;
using PatiRota.Web.Models;
using PatiRota.Web.Services;

namespace PatiRota.Web.Controllers;

[ApiController, Authorize, Route("api"), ServiceFilter(typeof(ApiAntiforgeryFilter))]
public sealed class ApiController(ClinicService service) : ControllerBase
{
    [HttpGet("services")]
    public async Task<IActionResult> Services() => Ok(await service.GetServicesAsync());
    [HttpPost("services"), Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> CreateService(ServiceInput input) { var item = await service.SaveServiceAsync(null, input); return Created($"/api/services/{item.Id}", item); }
    [HttpGet("services/{id:int}")]
    public async Task<IActionResult> Service(int id) => (await service.GetServicesAsync()).FirstOrDefault(x => x.Id == id) is { } item ? Ok(item) : NotFound();
    [HttpPut("services/{id:int}"), Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> UpdateService(int id, ServiceInput input) => Ok(await service.SaveServiceAsync(id, input));
    [HttpDelete("services/{id:int}"), Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> DeleteService(int id) { await service.DeleteServiceAsync(id); return NoContent(); }

    [HttpGet("vets")]
    public async Task<IActionResult> Vets(int? serviceId) => Ok(await service.GetVetsAsync(serviceId));
    [HttpGet("vets/{id:int}")]
    public async Task<IActionResult> Vet(int id) => (await service.GetVetsAsync()).FirstOrDefault(x => x.Id == id) is { } item ? Ok(item) : NotFound();
    [HttpPost("vets"), Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> CreateVet(VetInput input) { var item = await service.SaveVetAsync(null, input); return Created($"/api/vets/{item.Id}", item); }
    [HttpPut("vets/{id:int}"), Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> UpdateVet(int id, VetInput input) => Ok(await service.SaveVetAsync(id, input));
    [HttpDelete("vets/{id:int}"), Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> DeleteVet(int id) { await service.DeleteVetAsync(id); return NoContent(); }

    [HttpGet("pets")]
    public async Task<IActionResult> Pets() => Ok(await service.GetPetsAsync());
    [HttpGet("pets/{id:int}")]
    public async Task<IActionResult> Pet(int id) => Ok(await service.GetPetAsync(id));
    [HttpGet("pets/{id:int}/health"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> PetHealth(int id) => Ok(await service.GetPetHealthAsync(id));
    [HttpPost("pets")]
    public async Task<IActionResult> CreatePet(PetInput input) { var item = await service.SavePetAsync(null, input); return Created($"/api/pets/{item.Id}", item); }
    [HttpPut("pets/{id:int}")]
    public async Task<IActionResult> UpdatePet(int id, PetInput input) => Ok(await service.SavePetAsync(id, input));
    [HttpDelete("pets/{id:int}")]
    public async Task<IActionResult> DeletePet(int id) { await service.DeletePetAsync(id); return NoContent(); }

    [HttpGet("vaccinations")]
    public async Task<IActionResult> Vaccinations(int? petId, string? petName,
        [EnumDataType(typeof(VaccinationPeriod))] VaccinationPeriod period = VaccinationPeriod.All)
        => Ok(await service.GetVaccinationsAsync(petId, petName, period));
    [HttpGet("vaccinations/{id:int}")]
    public async Task<IActionResult> Vaccination(int id) => (await service.GetVaccinationsAsync()).FirstOrDefault(x => x.Id == id) is { } item ? Ok(item) : NotFound();
    [HttpPost("vaccinations"), Authorize(Roles = "Admin,Veteriner")]
    public async Task<IActionResult> CreateVaccination(VaccinationInput input) { var item = await service.SaveVaccinationAsync(null, input); return Created($"/api/vaccinations/{item.Id}", item); }
    [HttpPut("vaccinations/{id:int}"), Authorize(Roles = "Admin,Veteriner")]
    public async Task<IActionResult> UpdateVaccination(int id, VaccinationInput input) => Ok(await service.SaveVaccinationAsync(id, input));
    [HttpDelete("vaccinations/{id:int}"), Authorize(Roles = "Admin,Veteriner")]
    public async Task<IActionResult> DeleteVaccination(int id) { await service.DeleteVaccinationAsync(id); return NoContent(); }

    [HttpGet("appointments")]
    public async Task<IActionResult> Appointments(AppointmentStatus? status, DateOnly? date) => Ok(await service.GetAppointmentsAsync(status, date));
    [HttpGet("appointments/search"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> SearchAppointments([FromQuery] AppointmentSearchInput input)
        => Ok(await service.SearchAppointmentsAsync(input));
    [HttpGet("appointments/{id:int}")]
    public async Task<IActionResult> Appointment(int id) => Ok(await service.GetAppointmentAsync(id));
    [HttpGet("appointments/{id:int}/history"), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> AppointmentHistory(int id) => Ok(await service.GetAppointmentHistoryAsync(id));
    [HttpPost("appointments")]
    public async Task<IActionResult> CreateAppointment(AppointmentInput input) { var item = await service.CreateAppointmentAsync(input); return Created($"/api/appointments/{item.Id}", item); }
    [HttpPut("appointments/{id:int}")]
    public async Task<IActionResult> UpdateAppointment(int id, AppointmentInput input) => Ok(await service.UpdateAppointmentAsync(id, input));
    [HttpPatch("appointments/{id:int}/status")]
    public async Task<IActionResult> ChangeStatus(int id, StatusInput input) => Ok(await service.ChangeAppointmentStatusAsync(id, input.Status, input.Note));
    [HttpDelete("appointments/{id:int}")]
    public async Task<IActionResult> DeleteAppointment(int id) { await service.DeleteAppointmentAsync(id); return NoContent(); }

    [HttpGet("slots")]
    public async Task<IActionResult> Slots([FromQuery, Range(1, int.MaxValue)] int serviceId, [FromQuery] DateOnly date,
        int? vetId, [Range(1, int.MaxValue)] int? petId, [Range(1, int.MaxValue)] int? excludeAppointmentId)
        => Ok(await service.GetSlotsAsync(serviceId, date, vetId, petId, excludeAppointmentId));
    [HttpGet("reports"), Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> Reports(DateOnly? from, DateOnly? to, [Range(1, int.MaxValue)] int? serviceId)
        => Ok(await service.GetReportAsync(from, to, serviceId));
    [HttpGet("reports/export"), Authorize(Roles = AppRoles.Admin)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ExportReport(DateOnly? from, DateOnly? to, [Range(1, int.MaxValue)] int? serviceId)
        => File(ReportCsvExporter.Export(await service.GetReportAsync(from, to, serviceId)), "text/csv; charset=utf-8", "patirota-hizmet-raporu.csv");
    [HttpGet("clinic")]
    public async Task<IActionResult> Clinic() => Ok(await service.GetClinicAsync());
    [HttpPut("clinic"), Authorize(Roles = AppRoles.Admin)]
    public async Task<IActionResult> UpdateClinic(ClinicInput input) => Ok(await service.SaveClinicAsync(input));
}

public sealed class StatusInput
{
    [EnumDataType(typeof(AppointmentStatus))]
    public AppointmentStatus Status { get; set; }
    [StringLength(5000)]
    public string? Note { get; set; }
}
