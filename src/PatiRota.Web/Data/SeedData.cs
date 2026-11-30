using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PatiRota.Web.Models;
using PatiRota.Web.Services;

namespace PatiRota.Web.Data;

/// <summary>Idempotent, fictitious presentation data; enabled only in Development/Testing or by explicit configuration.</summary>
public static class SeedData
{
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config)
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        var clock = services.GetRequiredService<ClinicClock>();
        foreach (var role in new[] { AppRoles.Admin, AppRoles.Veteriner, AppRoles.Uye })
            if (!await roles.RoleExistsAsync(role)) Ensure(await roles.CreateAsync(new IdentityRole(role)));

        await User(config["Seed:AdminEmail"] ?? "b241200034@sakarya.edu.tr", "Akın Yücel", AppRoles.Admin, config["Seed:AdminPassword"] ?? "sau", true);
        var selin = await User("selin@patirota.test", "Selin Arslan", AppRoles.Veteriner);
        var emre = await User("emre@patirota.test", "Emre Demir", AppRoles.Veteriner);
        var deniz = await User("deniz@example.com", "Deniz Yılmaz", AppRoles.Uye);
        var ece = await User("ece@example.com", "Ece Kaya", AppRoles.Uye);

        // Never reset or replace users' data on subsequent launches.
        if (await db.Clinics.AnyAsync()) return;
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Clinics.Add(new Clinic { Id = 1, Name = "PatiRota Veteriner Kliniği", Address = "Serdivan, Sakarya · Örnek klinik adresi", Phone = "+90 264 000 00 00", OpeningTime = new(9, 0), ClosingTime = new(18, 0), OpenDaysMask = 126 });
        var consultation = new ClinicServiceEntity { Name = "Genel muayene", Description = "Genel sağlık kontrolü ve kişiye özel bakım planı.", DurationMinutes = 30, Price = 850 };
        var vaccine = new ClinicServiceEntity { Name = "Aşı uygulaması", Description = "Hekim değerlendirmesiyle aşı uygulaması ve takibi.", DurationMinutes = 20, Price = 650 };
        var surgery = new ClinicServiceEntity { Name = "Cerrahi değerlendirme", Description = "Operasyon öncesi değerlendirme ve tedavi planlaması.", DurationMinutes = 60, Price = 1800 };
        var dental = new ClinicServiceEntity { Name = "Diş sağlığı", Description = "Ağız ve diş sağlığı kontrolü, bakım önerileri.", DurationMinutes = 45, Price = 1200 };
        var grooming = new ClinicServiceEntity { Name = "Tıraş ve bakım", Description = "Deri ve tüy yapısına uygun bakım hizmeti.", DurationMinutes = 45, Price = 750 };
        db.Services.AddRange(consultation, vaccine, surgery, dental, grooming);
        var vet1 = Vet(selin, "Küçük hayvan · İç hastalıkları", "Kedi ve köpeklerin koruyucu hekimlik, aşı ve rutin sağlık takibi.", [consultation, vaccine, dental]);
        var vet2 = Vet(emre, "Cerrahi · Dermatoloji", "Cerrahi değerlendirme, deri hastalıkları ve evcil hayvan bakımı.", [consultation, vaccine, surgery, grooming]);
        db.Veterinarians.AddRange(vet1, vet2);
        var pamuk = new Pet { Owner = deniz, Name = "Pamuk", Species = "Kedi", Breed = "British Shorthair", BirthDate = clock.Today.AddYears(-3).AddDays(-40), Weight = 4.2m };
        var milo = new Pet { Owner = deniz, Name = "Milo", Species = "Köpek", Breed = "Golden Retriever", BirthDate = clock.Today.AddYears(-2).AddDays(-12), Weight = 24.5m };
        var luna = new Pet { Owner = ece, Name = "Luna", Species = "Kedi", Breed = "Tekir", BirthDate = clock.Today.AddYears(-1).AddDays(-90), Weight = 3.6m };
        db.Pets.AddRange(pamuk, milo, luna);
        db.Vaccinations.AddRange(
            new Vaccination { Pet = pamuk, Name = "Karma aşı", GivenOn = clock.Today.AddYears(-1).AddDays(8), NextDueOn = clock.Today.AddDays(8), Notes = "Örnek geçmiş aşı kaydı. Doz planı hekim tarafından değerlendirilir." },
            new Vaccination { Pet = pamuk, Name = "Kuduz aşısı", GivenOn = clock.Today.AddMonths(-4), NextDueOn = clock.Today.AddMonths(8) },
            new Vaccination { Pet = milo, Name = "Karma aşı", GivenOn = clock.Today.AddYears(-1).AddDays(18), NextDueOn = clock.Today.AddDays(18) },
            new Vaccination { Pet = luna, Name = "Karma aşı", GivenOn = clock.Today.AddMonths(-5), NextDueOn = clock.Today.AddMonths(7) });
        var nextDay = clock.Today.AddDays(1);
        while (nextDay.DayOfWeek == DayOfWeek.Sunday) nextDay = nextDay.AddDays(1);
        var previousDay = clock.Today.AddDays(-7);
        while (previousDay.DayOfWeek == DayOfWeek.Sunday) previousDay = previousDay.AddDays(-1);
        db.Appointments.AddRange(
            Appointment(pamuk, vet1, consultation, nextDay.ToDateTime(new(10, 0)), AppointmentStatus.Approved),
            Appointment(milo, vet2, grooming, nextDay.ToDateTime(new(14, 0)), AppointmentStatus.Pending),
            Appointment(luna, vet2, consultation, nextDay.ToDateTime(new(11, 0)), AppointmentStatus.Pending),
            Appointment(pamuk, vet1, consultation, previousDay.ToDateTime(new(10, 0)), AppointmentStatus.Completed, "Genel durum iyi. İştah ve hareketlilik normal. Düzenli takip önerildi."),
            Appointment(milo, vet2, consultation, previousDay.ToDateTime(new(14, 0)), AppointmentStatus.Completed, "Rutin kontrol tamamlandı. Kilo takibi ve bakım planı hayvan sahibiyle paylaşıldı."));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        async Task<ApplicationUser> User(string email, string fullName, string role, string password = "Pati123!", bool assignmentAdmin = false)
        {
            var user = await users.FindByEmailAsync(email);
            if (user is null)
            {
                user = new ApplicationUser { UserName = email, Email = email, FullName = fullName, EmailConfirmed = true };
                // The assignment mandates "sau". Only this explicitly seeded account bypasses the normal password policy.
                if (assignmentAdmin)
                {
                    user.PasswordHash = users.PasswordHasher.HashPassword(user, password);
                    Ensure(await users.CreateAsync(user));
                }
                else Ensure(await users.CreateAsync(user, password));
            }
            if (!await users.IsInRoleAsync(user, role)) Ensure(await users.AddToRoleAsync(user, role));
            return user;
        }

        Veterinarian Vet(ApplicationUser user, string specialty, string biography, ClinicServiceEntity[] offered) => new()
        {
            User = user, UserId = user.Id, FullName = user.FullName, Specialty = specialty, Biography = biography,
            VetServices = offered.Select(s => new VetService { Service = s }).ToList(),
            Availability = Enumerable.Range(1, 6).Select(day => new VetAvailability { DayOfWeek = (DayOfWeek)day, StartTime = new(9, 0), EndTime = new(18, 0) }).ToList()
        };
        Appointment Appointment(Pet pet, Veterinarian vet, ClinicServiceEntity service, DateTime start, AppointmentStatus status, string? note = null) => new()
        {
            Pet = pet, Vet = vet, Service = service, StartsAt = start, EndsAt = start.AddMinutes(service.DurationMinutes),
            DurationMinutes = service.DurationMinutes, Fee = service.Price, Status = status, ExamNote = note, CreatedAtUtc = clock.UtcNow
        };
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException("Örnek veri oluşturulamadı: " + string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
