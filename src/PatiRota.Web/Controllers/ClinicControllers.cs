using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PatiRota.Web.Contracts;
using PatiRota.Web.Models;
using PatiRota.Web.Services;

namespace PatiRota.Web.Controllers;

public static class Ui
{
    public static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
    public static DateOnly Today => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(3)).DateTime);
    public static string Date(DateOnly date) => date.ToString("dd MMM yyyy", Turkish);
    public static string Date(DateTime date) => date.ToString("dd MMM yyyy", Turkish);
    public static string Money(decimal amount) => amount.ToString("N2", Turkish) + " ₺";
    public static string Day(DayOfWeek day) => Turkish.DateTimeFormat.GetDayName(day);
    public static string Status(AppointmentStatus status) => status switch
    {
        AppointmentStatus.Pending => "Bekliyor", AppointmentStatus.Approved => "Onaylandı",
        AppointmentStatus.Rejected => "Reddedildi", AppointmentStatus.Completed => "Tamamlandı",
        AppointmentStatus.Cancelled => "İptal edildi", _ => "Bilinmiyor"
    };
    public static string Age(DateOnly birth)
    {
        var years = Today.Year - birth.Year;
        if (birth > Today.AddYears(-years)) years--;
        return years > 0 ? $"{years} yaş" : "1 yaşından küçük";
    }
    public static string Initials(string name) => string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => x[0])).ToUpper(Turkish);
}

[Authorize]
[AutoValidateAntiforgeryToken]
public abstract class ClinicMvcController : Controller
{
    protected async Task<bool> Save(Func<Task> action, string success)
    {
        if (!ModelState.IsValid) return false;
        try { await action(); TempData["Success"] = success; return true; }
        catch (ClinicException ex) { ModelState.AddModelError("", ex.Message); return false; }
    }
    protected async Task<IActionResult> DeleteRecord(Func<Task> action)
    {
        try { await action(); TempData["Success"] = "Kayıt silindi."; }
        catch (ClinicException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction("Index");
    }
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        if (executed.Exception is ClinicException ex && !executed.ExceptionHandled)
        {
            Response.StatusCode = ex.StatusCode;
            ViewData["Title"] = "İşlem tamamlanamadı";
            ViewData["Message"] = ex.Message;
            executed.Result = View("~/Views/Shared/ClinicError.cshtml");
            executed.ExceptionHandled = true;
        }
    }
}

public sealed class HomeController(ClinicService service) : ClinicMvcController
{
    public async Task<IActionResult> Index()
    {
        ViewBag.Pets = (await service.GetPetsAsync()).Take(3).ToList();
        ViewBag.Clinic = await service.GetClinicAsync();
        return View(await service.GetDashboardAsync());
    }
    [AllowAnonymous]
    public IActionResult Error() => View("~/Views/Shared/ClinicError.cshtml");
}

public sealed class PetsController(ClinicService service) : ClinicMvcController
{
    public async Task<IActionResult> Index() => View(await service.GetPetsAsync());
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Details(int id) => View(await service.GetPetHealthAsync(id));
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> HealthReport(int id) => View(await service.GetPetHealthAsync(id));
    [Authorize(Roles = "Admin,Uye")]
    public async Task<IActionResult> Create()
    {
        await Options(); return View("Edit", new PetInput { BirthDate = Ui.Today.AddYears(-1) });
    }
    [HttpPost, Authorize(Roles = "Admin,Uye")]
    public async Task<IActionResult> Create(PetInput input)
    {
        if (await Save(async () => { await service.SavePetAsync(null, input); }, "Patili dostunuz kaydedildi.")) return RedirectToAction(nameof(Index));
        await Options(); return View("Edit", input);
    }
    [Authorize(Roles = "Admin,Uye")]
    public async Task<IActionResult> Edit(int id)
    {
        var p = await service.GetPetAsync(id); await Options(); ViewBag.Id = id;
        return View(new PetInput { OwnerId = p.OwnerId, Name = p.Name, Species = p.Species, Breed = p.Breed, BirthDate = p.BirthDate, Weight = p.Weight });
    }
    [HttpPost, Authorize(Roles = "Admin,Uye")]
    public async Task<IActionResult> Edit(int id, PetInput input)
    {
        if (await Save(async () => { await service.SavePetAsync(id, input); }, "Hasta bilgileri güncellendi.")) return RedirectToAction(nameof(Details), new { id });
        await Options(); ViewBag.Id = id; return View(input);
    }
    [HttpPost, Authorize(Roles = "Admin,Uye")]
    public Task<IActionResult> Delete(int id) => DeleteRecord(() => service.DeletePetAsync(id));
    private async Task Options() { if (User.IsInRole("Admin")) ViewBag.Owners = await service.GetOwnersAsync(); }
}

public sealed class AppointmentsController(ClinicService service) : ClinicMvcController
{
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Index([FromQuery] AppointmentSearchInput filters)
    {
        if (!ModelState.IsValid) throw new ClinicException(400, "Geçerli randevu filtreleri ve sayfa bilgileri girin.");
        var page = await service.SearchAppointmentsAsync(filters);
        ViewBag.Filters = filters;
        ViewBag.Options = await service.GetAppointmentFiltersAsync();
        return View(page);
    }
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Details(int id)
    {
        var appointment = await service.GetAppointmentAsync(id);
        ViewBag.History = await service.GetAppointmentHistoryAsync(id);
        return View(appointment);
    }
    [HttpGet, Authorize(Roles = "Admin,Uye")]
    public async Task<IActionResult> Create(int? petId, int? serviceId, int? vetId)
    {
        if (!ModelState.IsValid || petId <= 0 || serviceId <= 0 || vetId <= 0)
            throw new ClinicException(400, "Geçerli bir hasta, hizmet veya hekim seçin.");
        var (pets, services, vets) = await Options();
        if (petId.HasValue && !pets.Any(p => p.Id == petId))
            throw new ClinicException(404, "Evcil hayvan bulunamadı.");
        if (serviceId.HasValue && !services.Any(s => s.Id == serviceId))
            throw new ClinicException(404, "Aktif hizmet bulunamadı.");
        if (vetId.HasValue)
        {
            var vet = vets.SingleOrDefault(v => v.Id == vetId) ?? throw new ClinicException(404, "Randevu alınabilecek hekim bulunamadı.");
            if (serviceId.HasValue && !vet.ServiceIds.Contains(serviceId.Value))
                throw new ClinicException(400, "Seçilen hekim bu hizmeti vermiyor.");
        }
        return View("Edit", new AppointmentInput
        {
            PetId = petId ?? 0, ServiceId = serviceId ?? 0, VetId = vetId ?? 0,
            StartsAt = Ui.Today.AddDays(1).ToDateTime(new TimeOnly(9, 0))
        });
    }
    [HttpPost, Authorize(Roles = "Admin,Uye")]
    public async Task<IActionResult> Create(AppointmentInput input)
    {
        AppointmentDto? result = null;
        if (await Save(async () => { result = await service.CreateAppointmentAsync(input); }, "Randevu talebiniz alındı. Hekim onayı bekleniyor.")) return RedirectToAction(nameof(Details), new { id = result!.Id });
        await Options(); return View("Edit", input);
    }
    [Authorize(Roles = "Admin,Uye")]
    public async Task<IActionResult> Edit(int id)
    {
        var a = await service.GetAppointmentAsync(id); await Options(); ViewBag.Id = id;
        return View(new AppointmentInput { PetId = a.PetId, ServiceId = a.ServiceId, VetId = a.VetId, StartsAt = a.StartsAt });
    }
    [HttpPost, Authorize(Roles = "Admin,Uye")]
    public async Task<IActionResult> Edit(int id, AppointmentInput input)
    {
        if (await Save(async () => { await service.UpdateAppointmentAsync(id, input); }, "Randevu güncellendi ve yeniden onaya gönderildi.")) return RedirectToAction(nameof(Details), new { id });
        await Options(); ViewBag.Id = id; return View(input);
    }
    [HttpPost]
    public async Task<IActionResult> ChangeStatus(int id, AppointmentStatus status, string? note)
    {
        try { await service.ChangeAppointmentStatusAsync(id, status, note); TempData["Success"] = "Randevu durumu güncellendi."; }
        catch (ClinicException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }
    [HttpPost, Authorize(Roles = "Admin,Uye")]
    public Task<IActionResult> Delete(int id) => DeleteRecord(() => service.DeleteAppointmentAsync(id));
    private async Task<(List<PetDto> Pets, List<ServiceDto> Services, List<BookingVetOption> Vets)> Options()
    {
        var pets = await service.GetPetsAsync();
        var services = (await service.GetServicesAsync()).Where(s => s.IsActive).ToList();
        var vets = await service.GetBookingVetsAsync();
        ViewBag.Pets = pets; ViewBag.Services = services; ViewBag.Vets = vets;
        return (pets, services, vets);
    }
}

public sealed class VaccinationsController(ClinicService service) : ClinicMvcController
{
    public async Task<IActionResult> Index(int? petId, string? petName, VaccinationPeriod period = VaccinationPeriod.All)
    {
        if (!ModelState.IsValid) throw new ClinicException(400, "Geçerli hayvan ve aşı takvimi filtreleri seçin.");
        ViewBag.PetId = petId; ViewBag.PetName = petName; ViewBag.Period = period; ViewBag.Pets = await service.GetPetsAsync();
        return View(await service.GetVaccinationsAsync(petId, petName, period));
    }
    [Authorize(Roles = "Admin,Veteriner")]
    public async Task<IActionResult> Create(int? petId)
    {
        await Options(); return View("Edit", new VaccinationInput { PetId = petId ?? 0, GivenOn = Ui.Today, NextDueOn = Ui.Today.AddYears(1) });
    }
    [HttpPost, Authorize(Roles = "Admin,Veteriner")]
    public async Task<IActionResult> Create(VaccinationInput input)
    {
        if (await Save(async () => { await service.SaveVaccinationAsync(null, input); }, "Aşı kaydı eklendi.")) return RedirectToAction(nameof(Index));
        await Options(); return View("Edit", input);
    }
    [Authorize(Roles = "Admin,Veteriner")]
    public async Task<IActionResult> Edit(int id)
    {
        var v = (await service.GetVaccinationsAsync()).FirstOrDefault(v => v.Id == id) ?? throw new ClinicException(404, "Aşı kaydı bulunamadı.");
        await Options(); ViewBag.Id = id;
        return View(new VaccinationInput { PetId = v.PetId, Name = v.Name, GivenOn = v.GivenOn, NextDueOn = v.NextDueOn, Notes = v.Notes });
    }
    [HttpPost, Authorize(Roles = "Admin,Veteriner")]
    public async Task<IActionResult> Edit(int id, VaccinationInput input)
    {
        if (await Save(async () => { await service.SaveVaccinationAsync(id, input); }, "Aşı kaydı güncellendi.")) return RedirectToAction(nameof(Index));
        await Options(); ViewBag.Id = id; return View(input);
    }
    [HttpPost, Authorize(Roles = "Admin,Veteriner")]
    public Task<IActionResult> Delete(int id) => DeleteRecord(() => service.DeleteVaccinationAsync(id));
    private async Task Options() => ViewBag.Pets = await service.GetPetsAsync();
}

public sealed class ServicesController(ClinicService service) : ClinicMvcController
{
    public async Task<IActionResult> Index() => View(await service.GetServicesAsync());
    [Authorize(Roles = "Admin")]
    public IActionResult Create() => View("Edit", new ServiceInput());
    [HttpPost, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(ServiceInput input)
    {
        if (await Save(async () => { await service.SaveServiceAsync(null, input); }, "Hizmet eklendi.")) return RedirectToAction(nameof(Index));
        return View("Edit", input);
    }
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Edit(int id)
    {
        var s = (await service.GetServicesAsync()).FirstOrDefault(s => s.Id == id) ?? throw new ClinicException(404, "Hizmet bulunamadı.");
        ViewBag.Id = id; return View(new ServiceInput { Name = s.Name, Description = s.Description, DurationMinutes = s.DurationMinutes, Price = s.Price, IsActive = s.IsActive });
    }
    [HttpPost, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Edit(int id, ServiceInput input)
    {
        if (await Save(async () => { await service.SaveServiceAsync(id, input); }, "Hizmet güncellendi.")) return RedirectToAction(nameof(Index));
        ViewBag.Id = id; return View(input);
    }
    [HttpPost, Authorize(Roles = "Admin")]
    public Task<IActionResult> Delete(int id) => DeleteRecord(() => service.DeleteServiceAsync(id));
}

public sealed class VetsController(ClinicService service) : ClinicMvcController
{
    [HttpGet]
    public async Task<IActionResult> Index(int? serviceId)
    {
        if (!ModelState.IsValid || serviceId <= 0) throw new ClinicException(400, "Geçerli bir hizmet seçin.");
        var services = await service.GetServicesAsync();
        if (serviceId.HasValue && !services.Any(s => s.Id == serviceId)) throw new ClinicException(404, "Hizmet bulunamadı.");
        ViewBag.Services = services;
        ViewBag.ServiceId = serviceId;
        return View(await service.GetVetsAsync(serviceId));
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, int? serviceId)
    {
        if (!ModelState.IsValid || serviceId <= 0) throw new ClinicException(400, "Geçerli bir hekim ve hizmet seçin.");
        var vet = await service.GetVetAsync(id);
        if (serviceId.HasValue && !vet.ServiceIds.Contains(serviceId.Value)) throw new ClinicException(404, "Hekim için bu hizmet bulunamadı.");
        ViewBag.ServiceId = serviceId;
        return View(vet);
    }
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create()
    {
        await Options(); return View("Edit", new VetInput { Availability = [new()] });
    }
    [HttpPost, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(VetInput input)
    {
        if (await Save(async () => { await service.SaveVetAsync(null, input); }, "Veteriner hekim eklendi.")) return RedirectToAction(nameof(Index));
        await Options(); return View("Edit", input);
    }
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Edit(int id)
    {
        var v = await service.GetVetAsync(id);
        await Options(); ViewBag.Id = id;
        return View(new VetInput { UserId = v.UserId, FullName = v.FullName, Specialty = v.Specialty, Biography = v.Biography, IsActive = v.IsActive, ServiceIds = v.ServiceIds, Availability = v.Availability.Select(a => new AvailabilityInput { DayOfWeek = a.DayOfWeek, StartTime = a.StartTime, EndTime = a.EndTime }).ToList() });
    }
    [HttpPost, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Edit(int id, VetInput input)
    {
        if (await Save(async () => { await service.SaveVetAsync(id, input); }, "Hekim ve çalışma saatleri güncellendi.")) return RedirectToAction(nameof(Details), new { id });
        await Options(); ViewBag.Id = id; return View(input);
    }
    [HttpPost, Authorize(Roles = "Admin")]
    public Task<IActionResult> Delete(int id) => DeleteRecord(() => service.DeleteVetAsync(id));
    private async Task Options() { ViewBag.Users = await service.GetVetUsersAsync(); ViewBag.Services = await service.GetServicesAsync(); }
}

[Authorize(Roles = "Admin")]
public sealed class ClinicController(ClinicService service) : ClinicMvcController
{
    public async Task<IActionResult> Edit()
    {
        var c = await service.GetClinicAsync();
        return View(new ClinicInput { Name = c.Name, Address = c.Address, Phone = c.Phone, OpeningTime = c.OpeningTime, ClosingTime = c.ClosingTime, OpenDays = c.OpenDays });
    }
    [HttpPost]
    public async Task<IActionResult> Edit(ClinicInput input)
    {
        if (await Save(async () => { await service.SaveClinicAsync(input); }, "Klinik bilgileri güncellendi.")) return RedirectToAction(nameof(Edit));
        return View(input);
    }
}

[Authorize(Roles = "Admin")]
public sealed class ReportsController(ClinicService service) : ClinicMvcController
{
    public async Task<IActionResult> Index()
    {
        ViewBag.Services = await service.GetServicesAsync();
        return View();
    }
}
