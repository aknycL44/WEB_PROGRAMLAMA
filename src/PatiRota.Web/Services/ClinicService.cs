using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Claims;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Contracts;
using PatiRota.Web.Data;
using PatiRota.Web.Models;

namespace PatiRota.Web.Services;

/// <summary>Shared business rules and row authorization for MVC, REST and MCP.</summary>
public sealed class ClinicService(ApplicationDbContext db, IHttpContextAccessor http, ClinicClock clock)
{
    private ClaimsPrincipal User => http.HttpContext?.User ?? new ClaimsPrincipal();
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw Error(401, "Oturum açmanız gerekiyor.");
    private bool IsAdmin => User.IsInRole(AppRoles.Admin);
    private bool IsVet => User.IsInRole(AppRoles.Veteriner);
    private static ClinicException Error(int code, string message) => new(code, message);
    private void Auth() { _ = UserId; }
    private void Admin() { Auth(); if (!IsAdmin) throw Error(403, "Bu işlem için yönetici yetkisi gerekir."); }

    private static void Validate(object? input)
    {
        if (input is null) throw Error(400, "İşlem için gerekli bilgileri eksiksiz girin.");
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(input, new ValidationContext(input), results, true))
            throw Error(400, string.Join(" ", results.Select(x => x.ErrorMessage)));
    }

    private IQueryable<Pet> VisiblePets()
    {
        Auth();
        var query = db.Pets.AsQueryable();
        if (IsAdmin) return query;
        var uid = UserId;
        if (IsVet) return query.Where(p => p.Appointments.Any(a => a.Vet.UserId == uid && a.Status != AppointmentStatus.Rejected && a.Status != AppointmentStatus.Cancelled));
        return query.Where(p => p.OwnerId == uid);
    }

    private IQueryable<Appointment> VisibleAppointments()
    {
        Auth();
        var query = db.Appointments.AsQueryable();
        if (IsAdmin) return query;
        var uid = UserId;
        return IsVet ? query.Where(a => a.Vet.UserId == uid) : query.Where(a => a.Pet.OwnerId == uid);
    }

    private static PetDto ToDto(Pet p) => new(p.Id, p.OwnerId, p.Owner.FullName, p.Name, p.Species, p.Breed, p.BirthDate, p.Weight);
    private static ServiceDto ToDto(ClinicServiceEntity s) => new(s.Id, s.Name, s.Description, s.DurationMinutes, s.Price, s.IsActive);
    private static VetDto ToDto(Veterinarian v) => new(v.Id, v.UserId, v.FullName, v.Specialty, v.Biography, v.IsActive,
        v.VetServices.Select(x => x.ServiceId).ToList(), v.VetServices.Select(x => x.Service.Name).ToList(),
        v.Availability.OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartTime).Select(x => new AvailabilityDto(x.Id, x.DayOfWeek, x.StartTime, x.EndTime)).ToList());
    private static VaccinationDto ToDto(Vaccination v) => new(v.Id, v.PetId, v.Pet.Name, v.Name, v.GivenOn, v.NextDueOn, v.Notes);
    private static AppointmentDto ToDto(Appointment a) => new(a.Id, a.PetId, a.Pet.Name, a.Pet.Owner.FullName,
        a.ServiceId, a.Service.Name, a.VetId, a.Vet.FullName, a.StartsAt, a.EndsAt, a.DurationMinutes, a.Fee, a.Status, a.ExamNote);
    private static ClinicDto ToDto(Clinic c) => new(c.Name, c.Address, c.Phone, c.OpeningTime, c.ClosingTime,
        Enum.GetValues<DayOfWeek>().Where(day => (c.OpenDaysMask & (1 << (int)day)) != 0).ToList());
    private IQueryable<Appointment> AppointmentDetails() => VisibleAppointments().Include(a => a.Pet).ThenInclude(p => p.Owner).Include(a => a.Service).Include(a => a.Vet);

    // SQLite's serializable transaction obtains a write reservation before checking overlaps.
    // Every scheduling mutation uses the same boundary, including administrative edits.
    private async Task<T> TransactionAsync<T>(Func<Task<T>> action)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var result = await action();
            await transaction.CommitAsync();
            return result;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6)
        { throw Error(409, "Başka bir işlem aynı anda kaydı değiştiriyor. Lütfen tekrar deneyin."); }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException sqlite && sqlite.SqliteErrorCode is 5 or 6 or 19)
        { throw Error(409, "Kayıt başka bir işlemle çakıştı veya bağlı kayıtları bulunuyor. Sayfayı yenileyip tekrar deneyin."); }
    }

    public async Task<List<ServiceDto>> GetServicesAsync()
    {
        var query = db.Services.AsNoTracking();
        if (!IsAdmin) query = query.Where(x => x.IsActive);
        return await query.OrderBy(x => x.Name).Select(x => new ServiceDto(x.Id, x.Name, x.Description, x.DurationMinutes, x.Price, x.IsActive)).ToListAsync();
    }

    public async Task<ServiceDto> SaveServiceAsync(int? id, ServiceInput input)
    {
        Admin(); Validate(input);
        return await TransactionAsync(async () =>
        {
            var entity = id.HasValue ? await db.Services.FindAsync(id.Value) ?? throw Error(404, "Hizmet bulunamadı.") : new ClinicServiceEntity();
            if (!id.HasValue) db.Services.Add(entity);
            if (await db.Services.AnyAsync(x => x.Id != (id ?? 0) && x.Name == input.Name.Trim()))
                throw Error(409, "Bu adla bir hizmet zaten bulunuyor.");
            entity.Name = input.Name.Trim(); entity.Description = input.Description?.Trim() ?? "";
            entity.DurationMinutes = input.DurationMinutes; entity.Price = decimal.Round(input.Price, 2); entity.IsActive = input.IsActive;
            await db.SaveChangesAsync();
            return ToDto(entity);
        });
    }

    public async Task DeleteServiceAsync(int id)
    {
        Admin();
        await TransactionAsync(async () =>
        {
            var entity = await db.Services.FindAsync(id) ?? throw Error(404, "Hizmet bulunamadı.");
            if (await db.Appointments.AnyAsync(x => x.ServiceId == id)) throw Error(409, "Randevusu olan hizmet silinemez; hizmeti pasif yapabilirsiniz.");
            db.VetServices.RemoveRange(await db.VetServices.Where(x => x.ServiceId == id).ToListAsync());
            db.Services.Remove(entity); await db.SaveChangesAsync(); return true;
        });
    }

    private IQueryable<Veterinarian> VetDirectory(int? serviceId = null)
    {
        Auth();
        if (serviceId <= 0) throw Error(400, "Geçerli bir hizmet seçin.");
        var admin = IsAdmin;
        var query = db.Veterinarians.AsNoTracking().Where(v => admin || v.IsActive);
        if (serviceId.HasValue)
            query = query.Where(v => v.VetServices.Any(s => s.ServiceId == serviceId && (admin || s.Service.IsActive)));

        // Load the two collections separately so each service isn't repeated for every shift.
        return query.AsSplitQuery()
            .Include(v => v.VetServices.Where(s => admin || s.Service.IsActive).OrderBy(s => s.ServiceId))
                .ThenInclude(s => s.Service)
            .Include(v => v.Availability);
    }

    public async Task<List<VetDto>> GetVetsAsync(int? serviceId = null)
    {
        var vets = await VetDirectory(serviceId).OrderBy(v => v.FullName).ThenBy(v => v.Id).ToListAsync();
        return vets.Select(ToDto).ToList();
    }

    public async Task<VetDto> GetVetAsync(int id)
    {
        var vet = await VetDirectory().SingleOrDefaultAsync(v => v.Id == id) ?? throw Error(404, "Hekim bulunamadı.");
        return ToDto(vet);
    }

    public async Task<List<BookingVetOption>> GetBookingVetsAsync()
    {
        Auth();
        return await db.Veterinarians.AsNoTracking()
            .Where(v => v.IsActive && v.VetServices.Any(s => s.Service.IsActive))
            .OrderBy(v => v.FullName).ThenBy(v => v.Id)
            .Select(v => new BookingVetOption(v.Id, v.FullName,
                v.VetServices.Where(s => s.Service.IsActive).Select(s => s.ServiceId).OrderBy(id => id).ToList()))
            .ToListAsync();
    }

    public async Task<List<UserOptionDto>> GetVetUsersAsync()
    {
        Admin();
        return await UsersInRole(AppRoles.Veteriner).OrderBy(x => x.FullName).Select(x => new UserOptionDto(x.Id, x.FullName, x.Email ?? "")).ToListAsync();
    }

    public async Task<List<UserOptionDto>> GetOwnersAsync()
    {
        Admin();
        return await UsersInRole(AppRoles.Uye).OrderBy(x => x.FullName).Select(x => new UserOptionDto(x.Id, x.FullName, x.Email ?? "")).ToListAsync();
    }

    private IQueryable<ApplicationUser> UsersInRole(string role) => from user in db.Users
        join userRole in db.UserRoles on user.Id equals userRole.UserId
        join r in db.Roles on userRole.RoleId equals r.Id
        where r.Name == role select user;

    public async Task<VetDto> SaveVetAsync(int? id, VetInput input)
    {
        Admin(); Validate(input);
        input.ServiceIds ??= []; input.Availability ??= [];
        if (input.ServiceIds.Count == 0 || input.Availability.Count == 0) throw Error(400, "Hizmet ve çalışma aralığı seçin.");
        foreach (var availability in input.Availability) Validate(availability);
        return await TransactionAsync(async () =>
        {
            if (!await UsersInRole(AppRoles.Veteriner).AnyAsync(x => x.Id == input.UserId)) throw Error(400, "Veteriner rolüne sahip bir kullanıcı seçin.");
            if (await db.Veterinarians.AnyAsync(x => x.Id != (id ?? 0) && x.UserId == input.UserId)) throw Error(409, "Bu kullanıcı zaten bir hekim kaydına bağlı.");
            var serviceIds = input.ServiceIds.Distinct().ToList();
            if (await db.Services.CountAsync(x => serviceIds.Contains(x.Id)) != serviceIds.Count) throw Error(400, "Seçilen hizmetlerden biri bulunamadı.");
            var clinic = await ClinicEntityAsync();
            foreach (var a in input.Availability)
            {
                if (a.StartTime.Ticks % TimeSpan.TicksPerMinute != 0 || a.EndTime.Ticks % TimeSpan.TicksPerMinute != 0)
                    throw Error(400, "Hekim müsaitlik saatlerini dakika hassasiyetinde girin.");
                if (a.EndTime <= a.StartTime || a.StartTime < clinic.OpeningTime || a.EndTime > clinic.ClosingTime || !IsOpen(clinic, a.DayOfWeek))
                    throw Error(400, "Hekim müsaitliği kliniğin çalışma gün ve saatleri içinde olmalıdır.");
            }
            foreach (var day in input.Availability.GroupBy(x => x.DayOfWeek))
            {
                var intervals = day.OrderBy(x => x.StartTime).ToList();
                for (var i = 1; i < intervals.Count; i++)
                    if (intervals[i].StartTime < intervals[i - 1].EndTime) throw Error(400, "Hekimin çalışma aralıkları birbiriyle çakışamaz.");
            }
            var vet = id.HasValue ? await db.Veterinarians.AsSplitQuery()
                .Include(x => x.Availability).Include(x => x.VetServices).SingleOrDefaultAsync(x => x.Id == id)
                ?? throw Error(404, "Hekim bulunamadı.") : new Veterinarian();
            if (id.HasValue)
            {
                if (vet.UserId != input.UserId && await db.Appointments.AnyAsync(x => x.VetId == id))
                    throw Error(409, "Randevusu olan hekimin kullanıcı hesabı değiştirilemez.");
                var future = await db.Appointments.Where(x => x.VetId == id && x.EndsAt > clock.Now && (x.Status == AppointmentStatus.Pending || x.Status == AppointmentStatus.Approved)).ToListAsync();
                if (future.Any(a => !input.IsActive || !serviceIds.Contains(a.ServiceId) || !input.Availability.Any(w => Fits(a.StartsAt, a.EndsAt, w.DayOfWeek, w.StartTime, w.EndTime))))
                    throw Error(409, "Yeni müsaitlik veya hizmetler mevcut gelecek randevularla çakışıyor. Önce bu randevuları düzenleyin.");
                db.VetAvailabilities.RemoveRange(vet.Availability);
                db.VetServices.RemoveRange(vet.VetServices.Where(x => !serviceIds.Contains(x.ServiceId)));
                vet.VetServices.RemoveAll(x => !serviceIds.Contains(x.ServiceId));
            }
            else db.Veterinarians.Add(vet);
            vet.UserId = input.UserId; vet.FullName = input.FullName.Trim(); vet.Specialty = input.Specialty.Trim();
            vet.Biography = input.Biography?.Trim() ?? ""; vet.IsActive = input.IsActive;
            vet.Availability = input.Availability.Select(x => new VetAvailability { DayOfWeek = x.DayOfWeek, StartTime = x.StartTime, EndTime = x.EndTime }).ToList();
            foreach (var serviceId in serviceIds.Where(s => !vet.VetServices.Any(x => x.ServiceId == s)))
                vet.VetServices.Add(new VetService { ServiceId = serviceId });
            await db.SaveChangesAsync();
            await db.Entry(vet).Collection(x => x.VetServices).Query().Include(x => x.Service).LoadAsync();
            return ToDto(vet);
        });
    }

    public async Task DeleteVetAsync(int id)
    {
        Admin();
        await TransactionAsync(async () =>
        {
            var vet = await db.Veterinarians.FindAsync(id) ?? throw Error(404, "Hekim bulunamadı.");
            if (await db.Appointments.AnyAsync(x => x.VetId == id)) throw Error(409, "Randevusu olan hekim silinemez; hekimi pasif yapabilirsiniz.");
            db.Veterinarians.Remove(vet); await db.SaveChangesAsync(); return true;
        });
    }

    public async Task<List<PetDto>> GetPetsAsync() => (await VisiblePets().AsNoTracking().Include(x => x.Owner).OrderBy(x => x.Name).ToListAsync()).Select(ToDto).ToList();

    public async Task<PetDto> GetPetAsync(int id)
    {
        var pet = await VisiblePets().AsNoTracking().Include(x => x.Owner).SingleOrDefaultAsync(x => x.Id == id) ?? throw Error(404, "Evcil hayvan bulunamadı.");
        return ToDto(pet);
    }

    public async Task<PetDto> SavePetAsync(int? id, PetInput input)
    {
        Auth(); Validate(input);
        if (!IsAdmin && !User.IsInRole(AppRoles.Uye)) throw Error(403, "Evcil hayvan bilgilerini sahibi veya yönetici düzenleyebilir.");
        if (input.BirthDate > clock.Today || input.BirthDate < clock.Today.AddYears(-100)) throw Error(400, "Geçerli bir doğum tarihi girin.");
        return await TransactionAsync(async () =>
        {
            var pet = id.HasValue ? await VisiblePets().Include(x => x.Owner).SingleOrDefaultAsync(x => x.Id == id) ?? throw Error(404, "Evcil hayvan bulunamadı.") : new Pet();
            var ownerId = IsAdmin ? input.OwnerId ?? pet.OwnerId : UserId;
            if (!IsAdmin && input.OwnerId is not null && input.OwnerId != UserId) throw Error(403, "Başka bir kullanıcı adına hayvan kaydedemezsiniz.");
            var owner = await UsersInRole(AppRoles.Uye).SingleOrDefaultAsync(x => x.Id == ownerId) ?? throw Error(400, "Geçerli bir hayvan sahibi seçin.");
            if (id.HasValue && pet.OwnerId != ownerId && (await db.Appointments.AnyAsync(x => x.PetId == id) || await db.Vaccinations.AnyAsync(x => x.PetId == id)))
                throw Error(409, "Sağlık kaydı olan evcil hayvanın sahibi değiştirilemez.");
            if (id.HasValue && pet.BirthDate != input.BirthDate)
            {
                if (await db.Vaccinations.AnyAsync(x => x.PetId == id && x.GivenOn < input.BirthDate))
                    throw Error(409, "Doğum tarihi, kayıtlı bir aşının yapıldığı tarihten sonra olamaz.");
                var birthDayStart = input.BirthDate.ToDateTime(TimeOnly.MinValue);
                // An approved visit can still be completed after the owner edits the pet.
                if (await db.Appointments.AnyAsync(x => x.PetId == id && x.StartsAt < birthDayStart &&
                    (x.Status == AppointmentStatus.Approved || x.Status == AppointmentStatus.Completed)))
                    throw Error(409, "Doğum tarihi, onaylı bir randevudan veya tamamlanmış bir muayeneden sonra olamaz.");
            }
            if (!id.HasValue) db.Pets.Add(pet);
            pet.OwnerId = ownerId; pet.Owner = owner; pet.Name = input.Name.Trim(); pet.Species = input.Species.Trim(); pet.Breed = input.Breed.Trim();
            pet.BirthDate = input.BirthDate; pet.Weight = decimal.Round(input.Weight, 2);
            await db.SaveChangesAsync(); return ToDto(pet);
        });
    }

    public async Task DeletePetAsync(int id)
    {
        Auth();
        if (!IsAdmin && !User.IsInRole(AppRoles.Uye)) throw Error(403, "Bu işlem için hayvan sahibi veya yönetici olmalısınız.");
        await TransactionAsync(async () =>
        {
            var pet = await VisiblePets().SingleOrDefaultAsync(x => x.Id == id) ?? throw Error(404, "Evcil hayvan bulunamadı.");
            if (await db.Appointments.AnyAsync(x => x.PetId == id) || await db.Vaccinations.AnyAsync(x => x.PetId == id))
                throw Error(409, "Randevusu veya aşı kaydı olan evcil hayvan silinemez.");
            db.Pets.Remove(pet); await db.SaveChangesAsync(); return true;
        });
    }

    public async Task<List<VaccinationDto>> GetVaccinationsAsync(int? petId = null, string? petName = null,
        VaccinationPeriod period = VaccinationPeriod.All)
    {
        var pets = VisiblePets();
        if (petId.HasValue && !await pets.AnyAsync(x => x.Id == petId)) throw Error(404, "Evcil hayvan bulunamadı.");
        var query = db.Vaccinations.AsNoTracking().Where(v => pets.Any(p => p.Id == v.PetId));
        if (petId.HasValue) query = query.Where(v => v.PetId == petId);
        if (!string.IsNullOrWhiteSpace(petName)) query = query.Where(v => v.Pet.Name == petName.Trim());
        query = FilterVaccinations(query, period, clock.Today).Include(v => v.Pet);
        var ordered = period is VaccinationPeriod.Upcoming or VaccinationPeriod.Overdue
            ? query.OrderBy(v => v.NextDueOn).ThenBy(v => v.Id)
            : query.OrderByDescending(v => v.GivenOn).ThenBy(v => v.Id);
        return (await ordered.ToListAsync()).Select(ToDto).ToList();
    }

    private static IQueryable<Vaccination> FilterVaccinations(IQueryable<Vaccination> query, VaccinationPeriod period, DateOnly today)
    {
        var through = today.AddDays(30);
        return period switch
        {
            VaccinationPeriod.All => query,
            VaccinationPeriod.Upcoming => query.Where(v => v.NextDueOn >= today && v.NextDueOn <= through),
            VaccinationPeriod.Overdue => query.Where(v => v.NextDueOn < today),
            VaccinationPeriod.Unscheduled => query.Where(v => v.NextDueOn == null),
            _ => throw Error(400, "Geçerli bir aşı takvimi dönemi seçin.")
        };
    }

    public async Task<PetHealthDto> GetPetHealthAsync(int id)
    {
        var pet = await GetPetAsync(id);
        // Pet access does not expand a veterinarian's access to another doctor's appointments.
        var appointments = await AppointmentDetails().AsNoTracking().Where(a => a.PetId == id)
            .OrderByDescending(a => a.StartsAt).ThenByDescending(a => a.Id).ToListAsync();
        var vaccinations = await GetVaccinationsAsync(petId: id);
        return new(pet, appointments.Select(ToDto).ToList(), vaccinations, clock.Now);
    }

    private async Task<Pet> ClinicalPetAsync(int petId)
    {
        Auth();
        if (!IsAdmin && !IsVet) throw Error(403, "Aşı kayıtlarını yalnızca hekim veya yönetici değiştirebilir.");
        var pet = await VisiblePets().SingleOrDefaultAsync(x => x.Id == petId) ?? throw Error(404, "Evcil hayvan bulunamadı.");
        var uid = UserId;
        if (!IsAdmin && !await db.Appointments.AnyAsync(x => x.PetId == petId && x.Vet.UserId == uid && (x.Status == AppointmentStatus.Approved || x.Status == AppointmentStatus.Completed)))
            throw Error(403, "Aşı kaydı için bu hayvana ait onaylanmış bir randevunuz bulunmalıdır.");
        return pet;
    }

    public async Task<VaccinationDto> SaveVaccinationAsync(int? id, VaccinationInput input)
    {
        Auth(); Validate(input);
        if (input.GivenOn > clock.Today || input.GivenOn < clock.Today.AddYears(-100)) throw Error(400, "Aşı tarihi bugün veya geçmişte olmalıdır.");
        if (input.NextDueOn.HasValue && input.NextDueOn <= input.GivenOn) throw Error(400, "Sonraki doz tarihi aşı tarihinden sonra olmalıdır.");
        return await TransactionAsync(async () =>
        {
            var pet = await ClinicalPetAsync(input.PetId);
            if (input.GivenOn < pet.BirthDate) throw Error(400, "Aşı tarihi doğum tarihinden önce olamaz.");
            var visiblePets = VisiblePets();
            var vaccination = id.HasValue ? await db.Vaccinations.Include(x => x.Pet).SingleOrDefaultAsync(x => x.Id == id && visiblePets.Any(p => p.Id == x.PetId))
                ?? throw Error(404, "Aşı kaydı bulunamadı.") : new Vaccination();
            if (id.HasValue && vaccination.PetId != input.PetId) throw Error(400, "Aşı kaydının evcil hayvanı değiştirilemez.");
            if (!id.HasValue) db.Vaccinations.Add(vaccination);
            vaccination.PetId = pet.Id; vaccination.Pet = pet; vaccination.Name = input.Name.Trim();
            vaccination.GivenOn = input.GivenOn; vaccination.NextDueOn = input.NextDueOn; vaccination.Notes = input.Notes?.Trim();
            await db.SaveChangesAsync(); return ToDto(vaccination);
        });
    }

    public async Task DeleteVaccinationAsync(int id)
    {
        Auth();
        await TransactionAsync(async () =>
        {
            var pets = VisiblePets();
            var vaccination = await db.Vaccinations.SingleOrDefaultAsync(x => x.Id == id && pets.Any(p => p.Id == x.PetId)) ?? throw Error(404, "Aşı kaydı bulunamadı.");
            await ClinicalPetAsync(vaccination.PetId);
            db.Vaccinations.Remove(vaccination); await db.SaveChangesAsync(); return true;
        });
    }

    private IQueryable<Appointment> FilterAppointments(AppointmentStatus? status, DateOnly? date)
    {
        var query = AppointmentDetails().AsNoTracking();
        if (status.HasValue && !Enum.IsDefined(status.Value)) throw Error(400, "Geçersiz randevu durumu.");
        if (status.HasValue) query = query.Where(x => x.Status == status);
        if (date.HasValue)
        {
            var start = date.Value.ToDateTime(TimeOnly.MinValue);
            var end = date.Value.ToDateTime(TimeOnly.MaxValue);
            query = query.Where(x => x.StartsAt >= start && x.StartsAt <= end);
        }
        return query;
    }

    public async Task<List<AppointmentDto>> GetAppointmentsAsync(AppointmentStatus? status = null, DateOnly? date = null)
        => (await FilterAppointments(status, date).OrderByDescending(x => x.StartsAt).ThenByDescending(x => x.Id).ToListAsync()).Select(ToDto).ToList();

    public async Task<AppointmentPageDto> SearchAppointmentsAsync(AppointmentSearchInput input)
    {
        Auth(); Validate(input);
        if (input.PetId.HasValue
            && !await VisiblePets().AnyAsync(p => p.Id == input.PetId)
            && !await VisibleAppointments().AnyAsync(a => a.PetId == input.PetId))
            throw Error(404, "Evcil hayvan bulunamadı.");

        var query = FilterAppointments(input.Status, input.Date);
        if (input.PetId.HasValue) query = query.Where(a => a.PetId == input.PetId);
        if (input.ServiceId.HasValue) query = query.Where(a => a.ServiceId == input.ServiceId);
        if (input.VetId.HasValue) query = query.Where(a => a.VetId == input.VetId);
        var total = await query.CountAsync();
        var totalPages = total / input.PageSize + (total % input.PageSize == 0 ? 0 : 1);
        // Clamp before multiplying so even int.MaxValue page requests cannot overflow Skip.
        var page = Math.Min(input.Page, Math.Max(1, totalPages));
        var appointments = await query.OrderByDescending(a => a.StartsAt).ThenByDescending(a => a.Id)
            .Skip((page - 1) * input.PageSize).Take(input.PageSize).ToListAsync();
        return new(appointments.Select(ToDto).ToList(), page, input.PageSize, total, totalPages);
    }

    public async Task<AppointmentFilterOptionsDto> GetAppointmentFiltersAsync()
    {
        // History includes inactive services/vets and the caller's cancelled/rejected appointments.
        // It must not depend on the narrower catalog or clinical patient visibility rules.
        var query = VisibleAppointments().AsNoTracking();
        var pets = await query.Select(a => new { Id = a.PetId, Name = a.Pet.Name }).Distinct()
            .OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync();
        var services = await query.Select(a => new { Id = a.ServiceId, Name = a.Service.Name }).Distinct()
            .OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync();
        var vets = await query.Select(a => new { Id = a.VetId, Name = a.Vet.FullName }).Distinct()
            .OrderBy(x => x.Name).ThenBy(x => x.Id).ToListAsync();
        return new(pets.Select(x => new FilterOptionDto(x.Id, x.Name)).ToList(),
            services.Select(x => new FilterOptionDto(x.Id, x.Name)).ToList(),
            vets.Select(x => new FilterOptionDto(x.Id, x.Name)).ToList());
    }

    public async Task<AppointmentDto> GetAppointmentAsync(int id)
    {
        var appointment = await AppointmentDetails().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id) ?? throw Error(404, "Randevu bulunamadı.");
        return ToDto(appointment);
    }

    public async Task<List<AppointmentHistoryDto>> GetAppointmentHistoryAsync(int id)
    {
        if (!await VisibleAppointments().AnyAsync(a => a.Id == id)) throw Error(404, "Randevu bulunamadı.");
        var query = db.AppointmentHistoryEntries.AsNoTracking().Where(h => h.AppointmentId == id);
        if (!IsAdmin)
        {
            var uid = UserId;
            query = IsVet ? query.Where(h => h.VetUserId == uid) : query.Where(h => h.OwnerId == uid);
        }
        var entries = await query.OrderByDescending(h => h.OccurredAtUtc).ThenByDescending(h => h.Id).ToListAsync();
        return entries.Select(h => new AppointmentHistoryDto(h.Id, h.Action, ClinicClock.InIstanbul(h.OccurredAtUtc),
            h.ActorName, h.ActorRole, h.PreviousStatus, h.Status, h.PetName, h.ServiceName, h.VetName, h.StartsAt, h.EndsAt)).ToList();
    }

    private async Task RecordAppointmentHistoryAsync(Appointment appointment, AppointmentHistoryAction action,
        AppointmentStatus? previousStatus = null)
    {
        var uid = UserId;
        var actorName = await db.Users.Where(u => u.Id == uid).Select(u => u.FullName).SingleAsync();
        db.AppointmentHistoryEntries.Add(new AppointmentHistoryEntry
        {
            Appointment = appointment, OccurredAtUtc = clock.UtcNow, Action = action,
            ActorName = actorName, ActorRole = IsAdmin ? AppRoles.Admin : IsVet ? AppRoles.Veteriner : AppRoles.Uye,
            OwnerId = appointment.Pet.OwnerId, VetUserId = appointment.Vet.UserId,
            PreviousStatus = previousStatus, Status = appointment.Status,
            PetName = appointment.Pet.Name, ServiceName = appointment.Service.Name, VetName = appointment.Vet.FullName,
            StartsAt = appointment.StartsAt, EndsAt = appointment.EndsAt
        });
    }

    private static bool IsOpen(Clinic clinic, DayOfWeek day) => (clinic.OpenDaysMask & (1 << (int)day)) != 0;
    private static bool Fits(DateTime start, DateTime end, DayOfWeek day, TimeOnly opens, TimeOnly closes) =>
        start.DayOfWeek == day && start.Date == end.Date && TimeOnly.FromDateTime(start) >= opens && TimeOnly.FromDateTime(end) <= closes;

    private void ValidateBookingDate(DateOnly date)
    {
        var today = clock.Today;
        if (date < today || date > today.AddYears(1))
            throw Error(400, "Bugün ile bir yıl sonrası arasında bir tarih seçin.");
    }

    private async Task<(Pet Pet, ClinicServiceEntity Service, Veterinarian Vet, DateTime Start, DateTime End)> ValidateBookingAsync(AppointmentInput input, int? excludingId = null)
    {
        if (!IsAdmin && !User.IsInRole(AppRoles.Uye)) throw Error(403, "Randevuyu hayvan sahibi veya yönetici oluşturabilir.");
        Validate(input);
        if (input.StartsAt.Kind != DateTimeKind.Unspecified) throw Error(400, "Randevu saatini Türkiye yerel saati olarak, saat dilimi eki olmadan gönderin.");
        ValidateBookingDate(DateOnly.FromDateTime(input.StartsAt));
        if (input.StartsAt <= clock.Now) throw Error(400, "Randevu saati gelecekte olmalıdır.");
        if (input.StartsAt.Ticks % TimeSpan.TicksPerMinute != 0) throw Error(400, "Randevu saatini dakika hassasiyetinde girin.");
        var pet = await VisiblePets().Include(x => x.Owner).SingleOrDefaultAsync(x => x.Id == input.PetId) ?? throw Error(404, "Evcil hayvan bulunamadı.");
        var service = await db.Services.SingleOrDefaultAsync(x => x.Id == input.ServiceId && x.IsActive) ?? throw Error(404, "Aktif hizmet bulunamadı.");
        var start = input.StartsAt; var end = start.AddMinutes(service.DurationMinutes);
        var selected = await db.Veterinarians.Where(v => v.Id == input.VetId && v.IsActive)
            .Select(v => new
            {
                Vet = v,
                OffersService = v.VetServices.Any(s => s.ServiceId == input.ServiceId),
                Shifts = v.Availability.Where(w => w.DayOfWeek == start.DayOfWeek).ToList()
            }).SingleOrDefaultAsync() ?? throw Error(404, "Aktif hekim bulunamadı.");
        if (!selected.OffersService) throw Error(400, "Seçilen hekim bu hizmeti vermiyor.");
        var vet = selected.Vet;
        var clinic = await ClinicEntityAsync();
        if (!IsOpen(clinic, start.DayOfWeek) || !Fits(start, end, start.DayOfWeek, clinic.OpeningTime, clinic.ClosingTime)) throw Error(400, "Randevu süresi kliniğin çalışma saatleri dışında kalıyor.");
        if (!selected.Shifts.Any(x => Fits(start, end, x.DayOfWeek, x.StartTime, x.EndTime))) throw Error(400, "Hekim, hizmetin tamamı boyunca müsait değil.");
        var conflicts = db.Appointments.Where(x => x.Id != (excludingId ?? 0) && (x.Status == AppointmentStatus.Pending || x.Status == AppointmentStatus.Approved) && x.StartsAt < end && x.EndsAt > start);
        if (await conflicts.AnyAsync(x => x.VetId == vet.Id)) throw Error(409, "Hekimin bu saat aralığında başka bir randevusu var. Başka bir saat seçin.");
        if (await conflicts.AnyAsync(x => x.PetId == pet.Id)) throw Error(409, "Evcil hayvanınızın bu saat aralığında başka bir randevusu var.");
        return (pet, service, vet, start, end);
    }

    public async Task<AppointmentDto> CreateAppointmentAsync(AppointmentInput input)
    {
        Auth();
        return await TransactionAsync(async () =>
        {
            var booking = await ValidateBookingAsync(input);
            var appointment = new Appointment { Pet = booking.Pet, PetId = booking.Pet.Id, Service = booking.Service, ServiceId = booking.Service.Id,
                Vet = booking.Vet, VetId = booking.Vet.Id, StartsAt = booking.Start, EndsAt = booking.End, DurationMinutes = booking.Service.DurationMinutes,
                Fee = booking.Service.Price, Status = AppointmentStatus.Pending, CreatedAtUtc = clock.UtcNow };
            db.Appointments.Add(appointment);
            await RecordAppointmentHistoryAsync(appointment, AppointmentHistoryAction.Created);
            await db.SaveChangesAsync(); return ToDto(appointment);
        });
    }

    public async Task<AppointmentDto> UpdateAppointmentAsync(int id, AppointmentInput input)
    {
        Auth();
        return await TransactionAsync(async () =>
        {
            var appointment = await AppointmentDetails().SingleOrDefaultAsync(x => x.Id == id) ?? throw Error(404, "Randevu bulunamadı.");
            if (appointment.Status is not (AppointmentStatus.Pending or AppointmentStatus.Approved) || appointment.StartsAt <= clock.Now)
                throw Error(409, "Yalnızca gelecekteki bekleyen veya onaylanmış randevular düzenlenebilir.");
            var booking = await ValidateBookingAsync(input, id);
            var previousStatus = appointment.Status;
            appointment.PetId = booking.Pet.Id; appointment.Pet = booking.Pet; appointment.ServiceId = booking.Service.Id; appointment.Service = booking.Service;
            appointment.VetId = booking.Vet.Id; appointment.Vet = booking.Vet; appointment.StartsAt = booking.Start; appointment.EndsAt = booking.End;
            appointment.DurationMinutes = booking.Service.DurationMinutes; appointment.Fee = booking.Service.Price;
            appointment.Status = AppointmentStatus.Pending; appointment.ExamNote = null;
            await RecordAppointmentHistoryAsync(appointment, AppointmentHistoryAction.Rescheduled, previousStatus);
            await db.SaveChangesAsync(); return ToDto(appointment);
        });
    }

    public async Task<AppointmentDto> ChangeAppointmentStatusAsync(int id, AppointmentStatus status, string? note = null)
    {
        Auth();
        if (!Enum.IsDefined(status)) throw Error(400, "Geçersiz randevu durumu.");
        return await TransactionAsync(async () =>
        {
            var appointment = await AppointmentDetails().SingleOrDefaultAsync(x => x.Id == id) ?? throw Error(404, "Randevu bulunamadı.");
            var canTreat = IsAdmin || (IsVet && appointment.Vet.UserId == UserId);
            if (status == AppointmentStatus.Cancelled)
            {
                if (!(IsAdmin || appointment.Pet.OwnerId == UserId || canTreat)) throw Error(403, "Bu randevuyu iptal edemezsiniz.");
                if (appointment.Status is not (AppointmentStatus.Pending or AppointmentStatus.Approved) || appointment.StartsAt <= clock.Now)
                    throw Error(409, "Yalnızca gelecekteki bekleyen veya onaylanmış randevular iptal edilebilir.");
            }
            else if (status is AppointmentStatus.Approved or AppointmentStatus.Rejected)
            {
                if (!canTreat) throw Error(403, "Randevuyu yalnızca ilgili hekim veya yönetici onaylayabilir ya da reddedebilir.");
                if (appointment.Status != AppointmentStatus.Pending) throw Error(409, "Yalnızca bekleyen randevu onaylanabilir veya reddedilebilir.");
                if (status == AppointmentStatus.Approved && appointment.StartsAt <= clock.Now) throw Error(409, "Geçmiş randevu onaylanamaz.");
            }
            else if (status == AppointmentStatus.Completed)
            {
                if (!canTreat) throw Error(403, "Muayene notunu yalnızca ilgili hekim veya yönetici girebilir.");
                if (appointment.Status != AppointmentStatus.Approved || appointment.EndsAt > clock.Now) throw Error(409, "Yalnızca hizmet süresi dolmuş, onaylanmış randevu tamamlanabilir.");
                if (DateOnly.FromDateTime(appointment.StartsAt) < appointment.Pet.BirthDate)
                    throw Error(409, "Muayene tarihi hastanın doğum tarihinden önce. Önce hastanın doğum tarihini kontrol edin.");
                if (string.IsNullOrWhiteSpace(note) || note.Length > 5000) throw Error(400, "1–5000 karakter arasında muayene notu girin.");
                appointment.ExamNote = note.Trim();
            }
            else throw Error(400, "Bu durum geçişine izin verilmiyor.");
            var previousStatus = appointment.Status;
            appointment.Status = status;
            await RecordAppointmentHistoryAsync(appointment, AppointmentHistoryAction.StatusChanged, previousStatus);
            await db.SaveChangesAsync(); return ToDto(appointment);
        });
    }

    public async Task DeleteAppointmentAsync(int id)
    {
        Auth();
        await TransactionAsync(async () =>
        {
            var appointment = await AppointmentDetails().SingleOrDefaultAsync(x => x.Id == id) ?? throw Error(404, "Randevu bulunamadı.");
            if (!IsAdmin && appointment.Pet.OwnerId != UserId) throw Error(403, "Randevuyu sahibi veya yönetici silebilir.");
            if (appointment.Status is AppointmentStatus.Completed or AppointmentStatus.Approved) throw Error(409, "Onaylı randevuyu önce iptal edin. Tamamlanmış muayene kayıtları silinemez.");
            db.Appointments.Remove(appointment); await db.SaveChangesAsync(); return true;
        });
    }

    public async Task<List<SlotDto>> GetSlotsAsync(int serviceId, DateOnly date, int? vetId = null,
        int? petId = null, int? excludeAppointmentId = null)
    {
        Auth();
        ValidateBookingDate(date);
        if (excludeAppointmentId.HasValue)
        {
            // An editing context must belong to the caller. Arbitrary appointments cannot be removed from availability.
            var editing = await VisibleAppointments().AsNoTracking().SingleOrDefaultAsync(x => x.Id == excludeAppointmentId)
                ?? throw Error(404, "Randevu bulunamadı.");
            if (!IsAdmin && !User.IsInRole(AppRoles.Uye)) throw Error(403, "Randevuyu hayvan sahibi veya yönetici düzenleyebilir.");
            if (editing.Status is not (AppointmentStatus.Pending or AppointmentStatus.Approved) || editing.StartsAt <= clock.Now)
                throw Error(409, "Yalnızca gelecekteki bekleyen veya onaylanmış randevular düzenlenebilir.");
            petId ??= editing.PetId;
        }
        if (petId.HasValue && !await VisiblePets().AnyAsync(x => x.Id == petId))
            throw Error(404, "Evcil hayvan bulunamadı.");
        var service = await db.Services.AsNoTracking().SingleOrDefaultAsync(x => x.Id == serviceId && x.IsActive) ?? throw Error(404, "Aktif hizmet bulunamadı.");
        var clinic = await ClinicEntityAsync();
        if (!IsOpen(clinic, date.DayOfWeek)) return [];
        var vets = db.Veterinarians.AsNoTracking().Where(x => x.IsActive && x.VetServices.Any(s => s.ServiceId == serviceId));
        if (vetId.HasValue) vets = vets.Where(x => x.Id == vetId);
        var availableVets = await vets.Include(x => x.Availability).OrderBy(x => x.FullName).ToListAsync();
        var ids = availableVets.Select(x => x.Id).ToList();
        var dayStart = date.ToDateTime(TimeOnly.MinValue); var dayEnd = dayStart.AddDays(1);
        var appointments = await db.Appointments.AsNoTracking()
            .Where(x => x.Id != (excludeAppointmentId ?? 0)
                && (ids.Contains(x.VetId) || (petId.HasValue && x.PetId == petId))
                && x.StartsAt < dayEnd && x.EndsAt > dayStart
                && (x.Status == AppointmentStatus.Pending || x.Status == AppointmentStatus.Approved))
            .Select(x => new { x.VetId, x.PetId, x.StartsAt, x.EndsAt }).ToListAsync();
        var slots = new List<SlotDto>();
        var now = clock.Now;
        foreach (var vet in availableVets)
            foreach (var availability in vet.Availability.Where(x => x.DayOfWeek == date.DayOfWeek))
            {
                var opening = availability.StartTime > clinic.OpeningTime ? availability.StartTime : clinic.OpeningTime;
                var closing = availability.EndTime < clinic.ClosingTime ? availability.EndTime : clinic.ClosingTime;
                for (var start = date.ToDateTime(opening); start.AddMinutes(service.DurationMinutes) <= date.ToDateTime(closing); start = start.AddMinutes(15))
                {
                    var end = start.AddMinutes(service.DurationMinutes);
                    if (start <= now || appointments.Any(x => (x.VetId == vet.Id || (petId.HasValue && x.PetId == petId)) && x.StartsAt < end && x.EndsAt > start)) continue;
                    slots.Add(new(vet.Id, vet.FullName, start, end));
                }
            }
        return slots.OrderBy(x => x.StartsAt).ThenBy(x => x.VetName).ToList();
    }

    private async Task<Clinic> ClinicEntityAsync() => await db.Clinics.SingleOrDefaultAsync(x => x.Id == 1) ?? throw Error(404, "Klinik ayarları henüz oluşturulmadı.");
    public async Task<ClinicDto> GetClinicAsync() => ToDto(await ClinicEntityAsync());

    public async Task<ClinicDto> SaveClinicAsync(ClinicInput input)
    {
        Admin(); Validate(input);
        if (input.OpeningTime.Ticks % TimeSpan.TicksPerMinute != 0 || input.ClosingTime.Ticks % TimeSpan.TicksPerMinute != 0)
            throw Error(400, "Klinik çalışma saatlerini dakika hassasiyetinde girin.");
        if (input.ClosingTime <= input.OpeningTime) throw Error(400, "Kapanış saati açılış saatinden sonra olmalıdır.");
        if (input.OpenDays is null || input.OpenDays.Count == 0 || input.OpenDays.Any(x => !Enum.IsDefined(x))) throw Error(400, "Geçerli çalışma günleri seçin.");
        return await TransactionAsync(async () =>
        {
            var clinic = await ClinicEntityAsync();
            var future = await db.Appointments.Where(x => x.EndsAt > clock.Now && (x.Status == AppointmentStatus.Pending || x.Status == AppointmentStatus.Approved)).ToListAsync();
            if (future.Any(x => !input.OpenDays.Contains(x.StartsAt.DayOfWeek) || !Fits(x.StartsAt, x.EndsAt, x.StartsAt.DayOfWeek, input.OpeningTime, input.ClosingTime)))
                throw Error(409, "Yeni çalışma saatleri mevcut gelecek randevularla çakışıyor.");
            clinic.Name = input.Name.Trim(); clinic.Address = input.Address.Trim(); clinic.Phone = input.Phone.Trim();
            clinic.OpeningTime = input.OpeningTime; clinic.ClosingTime = input.ClosingTime; clinic.OpenDaysMask = input.OpenDays.Distinct().Sum(day => 1 << (int)day);
            await db.SaveChangesAsync(); return ToDto(clinic);
        });
    }

    public async Task<List<ReportRowDto>> GetReportAsync(DateOnly? from = null, DateOnly? to = null, int? serviceId = null)
    {
        Admin();
        if (from.HasValue && to.HasValue && from > to) throw Error(400, "Başlangıç tarihi bitiş tarihinden sonra olamaz.");
        if (serviceId <= 0) throw Error(400, "Geçerli bir hizmet seçin.");
        var serviceQuery = db.Services.AsNoTracking();
        if (serviceId.HasValue)
        {
            serviceQuery = serviceQuery.Where(x => x.Id == serviceId);
            if (!await serviceQuery.AnyAsync()) throw Error(404, "Hizmet bulunamadı.");
        }
        var query = db.Appointments.AsNoTracking();
        if (serviceId.HasValue) query = query.Where(x => x.ServiceId == serviceId);
        if (from.HasValue) { var start = from.Value.ToDateTime(TimeOnly.MinValue); query = query.Where(x => x.StartsAt >= start); }
        if (to.HasValue) { var end = to.Value.ToDateTime(TimeOnly.MaxValue); query = query.Where(x => x.StartsAt <= end); }
        // SQLite cannot aggregate decimal natively. Group counts in SQL, sum selected snapshots in decimal in .NET.
        var groups = await query.GroupBy(x => new { x.ServiceId, x.Service.Name }).Select(g => new { g.Key.ServiceId, g.Key.Name, Count = g.Count(), Completed = g.Count(x => x.Status == AppointmentStatus.Completed) }).ToListAsync();
        var paid = await query.Where(x => x.Status == AppointmentStatus.Completed).Select(x => new { x.ServiceId, x.Fee }).ToListAsync();
        var services = await serviceQuery.OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new { x.Id, x.Name }).ToListAsync();
        return services.Select(s => { var g = groups.FirstOrDefault(x => x.ServiceId == s.Id); return new ReportRowDto(s.Id, s.Name, g?.Count ?? 0, g?.Completed ?? 0, paid.Where(x => x.ServiceId == s.Id).Sum(x => x.Fee)); }).ToList();
    }

    public async Task<DashboardDto> GetDashboardAsync()
    {
        Auth();
        var petCount = await VisiblePets().CountAsync();
        var appointments = VisibleAppointments();
        var appointmentCount = await appointments.CountAsync();
        var pendingCount = await appointments.CountAsync(x => x.Status == AppointmentStatus.Pending);
        var upcoming = await AppointmentDetails().AsNoTracking().Where(x => x.StartsAt >= clock.Now && (x.Status == AppointmentStatus.Pending || x.Status == AppointmentStatus.Approved)).OrderBy(x => x.StartsAt).Take(5).ToListAsync();
        var pets = VisiblePets(); var today = clock.Today;
        var vaccinations = db.Vaccinations.AsNoTracking().Where(x => pets.Any(p => p.Id == x.PetId));
        var approaching = FilterVaccinations(vaccinations, VaccinationPeriod.Upcoming, today);
        var overdue = FilterVaccinations(vaccinations, VaccinationPeriod.Overdue, today);
        var upcomingCount = await approaching.CountAsync();
        var overdueCount = await overdue.CountAsync();
        var upcomingVaccines = await approaching.Include(x => x.Pet).OrderBy(x => x.NextDueOn).ThenBy(x => x.Id).Take(5).ToListAsync();
        var overdueVaccines = await overdue.Include(x => x.Pet).OrderBy(x => x.NextDueOn).ThenBy(x => x.Id).Take(5).ToListAsync();
        return new(petCount, appointmentCount, pendingCount, upcomingCount, upcoming.Select(ToDto).ToList(), upcomingVaccines.Select(ToDto).ToList(),
            overdueCount, overdueVaccines.Select(ToDto).ToList());
    }
}
