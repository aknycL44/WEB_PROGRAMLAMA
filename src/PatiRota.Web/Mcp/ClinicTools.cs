using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using PatiRota.Web.Contracts;
using PatiRota.Web.Services;

namespace PatiRota.Web.Mcp;

[McpServerToolType]
public sealed class ClinicTools(ClinicService service)
{
    [McpServerTool(Name = "uygun_saatler", ReadOnly = true, Idempotent = true, OpenWorld = false),
     Description("Hizmet için belirtilen gündeki uygun hekim ve saatleri getirir. Tarih yyyy-MM-dd, saatler Türkiye yerel saatidir. Hayvan kimliği verilirse hayvanın diğer hekimlerdeki randevuları da hesaba katılır.")]
    public Task<List<SlotDto>> GetSlots([Description("Hizmet kimliği")] int hizmetId, [Description("yyyy-MM-dd biçiminde tarih")] string tarih,
        [Description("İsteğe bağlı evcil hayvan kimliği; yalnızca erişim yetkiniz olan hayvanlar")] int? hayvanId = null,
        [Description("İsteğe bağlı hekim kimliği")] int? hekimId = null)
        => Handle(() => service.GetSlotsAsync(hizmetId, ParseDate(tarih), vetId: hekimId, petId: hayvanId));

    [McpServerTool(Name = "asi_takvimi", ReadOnly = true, Idempotent = true, OpenWorld = false),
     Description("Oturum sahibinin erişebildiği evcil hayvanın aşı kayıtlarını getirir. İsteğe bağlı dönem ile yaklaşan veya tarihi geçmiş dozlar seçilir. Aynı adlı hayvanlar hayvanId ile ayırt edilir.")]
    public Task<List<VaccinationDto>> Vaccinations([Description("Evcil hayvanın tam adı")] string hayvanAdi,
        [Description("tumu: tüm kayıtlar; yaklasan: bugün dahil önümüzdeki 30 gün; geciken: sonraki doz tarihi bugünden önce; planlanmamis: sonraki doz tarihi yok")] string donem = "tumu",
        [Description("İsteğe bağlı evcil hayvan kimliği")] int? hayvanId = null)
        => Handle(() => string.IsNullOrWhiteSpace(hayvanAdi)
            ? throw new ClinicException(400, "Evcil hayvan adını girin.")
            : service.GetVaccinationsAsync(petId: hayvanId, petName: hayvanAdi, period: ParseVaccinationPeriod(donem)));

    [McpServerTool(Name = "randevu_olustur", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false),
     Description("Kullanıcının hayvanı için Bekliyor durumunda randevu oluşturur. İşlemden önce kullanıcıdan hayvan, hizmet, hekim ve saat seçimini alın. Çakışma ve yetki denetimleri MVC ve REST API ile aynıdır.")]
    public Task<AppointmentDto> CreateAppointment(int hayvanId, int hizmetId, int hekimId,
        [Description("Türkiye yerel saati: yyyy-MM-ddTHH:mm, saat dilimi eki olmadan")] string tarihSaat)
        => Handle(() => service.CreateAppointmentAsync(new AppointmentInput
        { PetId = hayvanId, ServiceId = hizmetId, VetId = hekimId, StartsAt = ParseDateTime(tarihSaat) }));

    [McpServerTool(Name = "hayvanlarim", ReadOnly = true, Idempotent = true, OpenWorld = false), Description("Kullanıcının erişebildiği evcil hayvanları ve randevu için gerekli kimliklerini getirir.")]
    public Task<List<PetDto>> Pets() => Handle(service.GetPetsAsync);

    [McpServerTool(Name = "saglik_ozeti", ReadOnly = true, Idempotent = true, OpenWorld = false),
     Description("Hayvanın profilini, aşı kayıtlarını ve erişim yetkisi kapsamındaki randevu/muayene notlarını getirir. Veteriner yalnız kendi randevularını görür. GeneratedAt Türkiye yerel saatidir. Sonraki doz tarihinin boş olması tek doz anlamına gelmez; tarih planlanmamıştır.")]
    public Task<PetHealthDto> PetHealth([Description("hayvanlarim aracından alınan evcil hayvan kimliği")] int hayvanId)
        => Handle(() => service.GetPetHealthAsync(hayvanId));

    [McpServerTool(Name = "hizmetler", ReadOnly = true, Idempotent = true, OpenWorld = false), Description("Kliniğin hizmet kimliklerini, sürelerini ve ücretlerini getirir.")]
    public Task<List<ServiceDto>> Services() => Handle(service.GetServicesAsync);

    private static VaccinationPeriod ParseVaccinationPeriod(string value) => value?.Trim().ToLowerInvariant() switch
    {
        "tumu" => VaccinationPeriod.All,
        "yaklasan" => VaccinationPeriod.Upcoming,
        "geciken" => VaccinationPeriod.Overdue,
        "planlanmamis" => VaccinationPeriod.Unscheduled,
        _ => throw new ClinicException(400, "Dönem tumu, yaklasan, geciken veya planlanmamis olmalıdır.")
    };
    private static DateOnly ParseDate(string value) => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        ? date : throw new ClinicException(400, "Tarihi yyyy-MM-dd biçiminde girin.");
    private static DateTime ParseDateTime(string value) => DateTime.TryParseExact(value, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        ? DateTime.SpecifyKind(date, DateTimeKind.Unspecified) : throw new ClinicException(400, "Saat dilimi eki olmadan yyyy-MM-ddTHH:mm biçimini kullanın.");
    private static async Task<T> Handle<T>(Func<Task<T>> operation)
    {
        try { return await operation(); }
        catch (ClinicException ex) { throw new McpException(ex.Message); }
    }
}
