# PatiRota — Veteriner Kliniği Randevu ve Hasta Takip Sistemi

| Öğrenci bilgisi | Değer |
| --- | --- |
| Öğrenci numarası | **b241200034** |
| Adı soyadı | **Akın Yücel** |
| Ders grubu | **A grubu** |
| Ders / dönem | Web Programlama · 2026–2027 Güz |
| Öğretim elemanı | Dr. Öğr. Üyesi Baran Kaynak |
| GitHub deposu | [aknycL44/WEB_PROGRAMLAMA](https://github.com/aknycL44/WEB_PROGRAMLAMA) |

PatiRota, tek bir veteriner kliniğinin hizmetlerini, hekim çalışma saatlerini, evcil hayvan kayıtlarını, aşı takvimini ve randevularını yönetir. Hayvan sahibi uygun bir saati seçerek randevu talebi oluşturur; ilgili veteriner veya yönetici talebi değerlendirir. Tamamlanan muayenenin notu hayvanın sağlık geçmişine eklenir.

Uygulama **ASP.NET Core MVC (.NET 10)**, **Entity Framework Core**, **SQLite**, **ASP.NET Core Identity**, **Bootstrap 5** ve resmî **ModelContextProtocol.AspNetCore** paketiyle geliştirilmiştir. MVC ekranları, REST API ve MCP araçları aynı `ClinicService` sınıfını çağırır. Böylece çakışma, veri sahipliği ve durum geçişi kuralları her giriş noktasında aynı şekilde uygulanır.

## Çalıştırma

Gereksinim: .NET 10 SDK. Node.js yalnızca isteğe bağlı MCP Inspector testi için gereklidir. SQL Server, ücretli yapay zekâ API anahtarı ve haricî bir veritabanı servisi gerekmez.

```powershell
dotnet restore PatiRota.sln
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src/PatiRota.Web --no-launch-profile --urls http://localhost:5180
```

Tarayıcı: **http://localhost:5180**. Komutlar deponun kök dizininde çalıştırılır. Geliştirme/sunum örneklerini yüklemek için `Development` ortamı seçilir.

Windows'ta aynı işlemi `powershell -ExecutionPolicy Bypass -File .\baslat.ps1` komutuyla başlatabilirsiniz. Bu komut yalnızca çalıştırdığı süreç için betik izni verir. Visual Studio'da `PatiRota.sln` çözümünü açıp `PatiRota.Web` projesini başlangıç projesi seçebilirsiniz.

İlk açılışta EF Core migration'ları uygulanır ve geliştirme verileri oluşturulur. SQLite dosyası tekrar açılışlarda korunur. Bağlantı dizesi `ConnectionStrings:DefaultConnection` ayarıyla değiştirilebilir. Veritabanı dosyaları ve yerel gizli ayarlar Git'e eklenmez.

Identity anahtarları `App_Data/keys` içinde tutulur ve Windows'ta DPAPI ile korunur; bu klasör de Git dışındadır. Varsayılan izinli sunucular `localhost` ve loopback adresleridir. Farklı bir sunucuda çalıştırırken `AllowedHosts` değerini ve HTTPS yapılandırmasını uyarlayın. Örnek hesaplar Development/Testing ortamında veya açıkça `Seed:Enabled=true` seçildiğinde oluşturulur.

Migration araçlarını kullanmak için `dotnet tool restore` çalıştırın. Yeni bir model değişikliğinde `dotnet ef migrations add DegisiklikAdi --project src/PatiRota.Web --output-dir Data/Migrations` komutunu kullanabilirsiniz; normal çalıştırma için yeni migration üretmek gerekmez.

### Örnek hesaplar

Bu hesaplar yalnızca geliştirme/sunum verileridir. `sau`, şartnamede istenen yönetici hesabına özel ilk oluşturma parolasıdır; yeni üyeliklerde ve şifre değiştirirken güçlü parola doğrulaması uygulanır. Başlangıç verileri mevcut bir kullanıcının parolasını sıfırlamaz; kullanıcı şifresini değiştirdikten sonra uygulamayı yeniden başlatmak eski parolayı geri getirmez.

| Rol | E-posta | Parola |
| --- | --- | --- |
| Admin | `b241200034@sakarya.edu.tr` | `sau` |
| Veteriner | `selin@patirota.test` | `Pati123!` |
| Üye | `deniz@example.com` | `Pati123!` |
| İkinci üye | `ece@example.com` | `Pati123!` |

Üyelik ekranı yalnızca `Uye` rolü oluşturur. İstek gövdesine rol veya başka kullanıcı kimliği eklemek yönetici yetkisi kazandırmaz. Admin, hekim yönetimindeki **Veteriner hesabı oluştur** bağlantısıyla yeni bir veteriner hesabı açabilir; ardından hekim profiline hizmet ve haftalık müsaitlik ekler.

## Kullanım ve yetkiler

| İşlem | Admin | Veteriner | Üye |
| --- | --- | --- | --- |
| Klinik ayarları, hizmet ve hekim yönetimi | Tümü | Görüntüleme | Görüntüleme |
| Evcil hayvan kayıtları | Tümü | Kendi randevularıyla ilişkili hastalar | Kendi hayvanları |
| Randevu görüntüleme | Tümü | Kendi randevuları | Kendi hayvanlarının randevuları |
| Randevu onaylama/reddetme | Tümü | Kendi randevuları | Yok |
| Muayene notu ve tamamlama | Tümü | Kendi randevuları | Yok |
| Aşı kaydı oluşturma/düzenleme/silme | Tümü | Onaylı/tamamlanmış kendi randevularıyla ilişkili hastalar | Yok |
| Aşı geçmişi okuma | Tümü | İlişkili hastalar | Kendi hayvanları |
| Ciro raporu | Var | Yok | Yok |
| Kendi şifresini değiştirme | Var | Var | Var |

Kimlik denetimi sadece menü gizlemekten oluşmaz. Veri sorguları oturumdaki kullanıcının kimliği ve rolüyle sınırlandırılır. Başka üyeye ait kaydın URL'deki `id` değerini kullanmak kaydı açmaz. Yetki dışı tekil kayıtlar `404`, rolün yapamayacağı işlemler `403` ile sonuçlanır.

Hayvanın sağlık profilindeki **Sağlık özetini aç** bağlantısı, hasta bilgilerini, tamamlanan muayeneleri ve aşı geçmişini yazdırılabilir biçimde gösterir. **Yazdır / PDF kaydet** tarayıcının yazdırma penceresini açar. Çıktıda gezinme menüsü, işlem düğmeleri, randevu ücretleri ve tamamlanmamış ziyaretler bulunmaz. Uzun notlar gerektiğinde sonraki sayfalara devam eder. Sonraki aşı tarihi boşsa **Planlanmadı** yazılır; bu durum tek doz uygulandığı anlamına gelmez.

Sağlık profili, yazdırma görünümü, REST API ve `saglik_ozeti` MCP aracı aynı `GetPetHealthAsync` servisini kullanır. Üye kendi hayvanlarını, Admin tüm hastaları görebilir. Veteriner yalnız ilişkili hastalara erişir ve o hastanın yalnızca kendi randevu/muayene notlarını görür. Bu nedenle özet, kullanıcının erişim yetkisi kapsamındaki kayıtları içerir.

Randevu listesinde durum, gün, hayvan, hizmet ve hekim filtreleri birlikte kullanılabilir. Sonuçlar sunucuda sayfalara ayrılır; önceki/sonraki sayfa bağlantıları filtreleri ve sayfa boyutunu korur. **Filtrele** ilk sayfadan başlar, **Temizle** varsayılan listeyi açar. Ekranda toplam kayıt sayısı ve gösterilen kayıt aralığı yer alır; eşleşme olmadığında boş sonuç mesajı gösterilir.

Filtre seçenekleri kullanıcının görebildiği randevu geçmişinden oluşturulur: üye kendi hayvanlarının, veteriner kendi randevularının, Admin tüm randevuların seçeneklerini görür. Pasif hizmet ve hekimlerle yapılmış eski randevular da filtrelenebilir. Veteriner, kendi iptal/reddedilmiş randevusunu geçmişte bulabilir; bu kayıt tek başına hastanın sağlık profiline veya aşılarına erişim sağlamaz.

### Hizmete göre hekim bulma ve randevu alma

**Hizmetler** sayfasında bir hizmetin **Hekimleri gör** bağlantısı, o hizmeti sunan hekimleri listeler. Aynı filtre **Hekimlerimiz** sayfasından da uygulanabilir. Örneğin **Diş sağlığı** seçildiğinde yalnızca bu hizmeti veren hekimler görünür. Kartlarda seçilen hizmet vurgulanır. **Profili incele** ile açılan sayfadan **Hekimlere dön** bağlantısı filtreyi korur.

Üye, filtrelenmiş listeden açtığı profilde **Randevu oluştur** dediğinde hizmet ve hekim seçili gelir. Doğrudan profilden gelirse yalnızca hekim, hizmet kartındaki **Randevu al** bağlantısından gelirse yalnızca hizmet seçilir. Üye hayvanını, günü ve uygun saati seçip talebi kaydeder. Hizmet değiştiğinde o hizmeti sunmayan hekim seçimi temizlenir. Hizmeti sunan aktif hekim yoksa form nedenini gösterir ve başka bir hizmet seçilene kadar kaydı engeller.

Üye ve veteriner, hekim listesinde ve profillerde yalnızca aktif hekimleri ve aktif hizmetlerini görür. Admin pasif kayıtları da inceleyebilir. Ön seçim bağlantıları yeni bir yetki vermez. Randevu formu başka üyenin hayvanını, pasif kayıtları ve uyumsuz hekim–hizmet çiftlerini kabul etmez.

### Hasta kayıtlarında tarih kontrolü

Doğum tarihi, kayıtlı bir aşının uygulama gününden veya onaylı ya da tamamlanmış bir randevunun gününden sonraya taşınamaz. Aynı gün geçerlidir. İptal edilen ve reddedilen randevular bu düzenlemeyi engellemez. Çelişki olduğunda form hatayı gösterir, REST API `409` döndürür ve hastanın diğer bilgilerinde de değişiklik yapılmaz.

Hekim muayene notunu sonradan girebildiği için sistem randevu tamamlanırken de doğum tarihini kontrol eder. Eski bir randevu hastanın doğumundan önce görünüyorsa önce hasta kaydı düzeltilmelidir. Başarısız işlem muayene notunu, randevu durumunu ve işlem geçmişini değiştirmez.

Aşı formunda sonraki doz tarihi isteğe bağlıdır. Girildiğinde uygulama gününden sonra olmalıdır. Klinik ayarlarında en az bir çalışma günü seçilmeli ve kapanış saati açılış saatinden sonra olmalıdır. Tarayıcı bu kurallara uymayan formu göndermeden önce uyarır. Sunucu da aynı kuralları denetler.

### Şifre değiştirme

Giriş yapan Admin, Veteriner ve Üye, menüdeki **Şifre değiştir** bağlantısıyla `/Account/ChangePassword` ekranını açabilir. Mevcut şifre doğrulanır; yeni şifre ve tekrarı aynı olmalıdır. Yeni şifre 8–100 karakter uzunluğunda, büyük harf, küçük harf, rakam ve özel karakter içermeli ve mevcut şifreden farklı olmalıdır. İstemci doğrulamasına ek olarak sunucuda model ve Identity doğrulamaları uygulanır.

Bu ekran yalnızca web oturum çereziyle çalışır; REST/MCP bearer belirteci tek başına erişim sağlamaz. Değiştirilecek hesap giriş yapan kullanıcıdan alınır, gönderilen kullanıcı kimliği veya rol alanları hesabı ve yetkileri değiştiremez. Form CSRF korumasına sahiptir. Mevcut şifre beş kez yanlış girildiğinde hesap beş dakika kilitlenir ve web oturumu kapatılır. Hatalı formda şifre alanları boşaltılır; gönderilen şifreler yanıtta tekrar gösterilmez ve sayfa `no-store` başlığıyla sunulur.

Başarılı değişiklikte açık web oturumu `RefreshSignInAsync` ile yenilenir ve **Beni hatırla** tercihi korunur. Diğer tarayıcı oturumları bir sonraki güvenlik damgası kontrolünde yeniden giriş ister; Identity'nin varsayılan kontrol aralığı 30 dakikadır. Daha önce verilmiş REST/MCP bearer belirteçleri anında iptal edilmez; oluşturuldukları andan itibaren bir saatlik geçerlilik sürelerini korur. Oturum davranışı, ASP.NET Core Identity'nin [oturum yenileme uygulaması](https://github.com/dotnet/aspnetcore/blob/v10.0.7/src/Identity/Core/src/SignInManager.cs) ve [güvenlik damgası kontrol aralığı](https://github.com/dotnet/aspnetcore/blob/v10.0.7/src/Identity/Core/src/SecurityStampValidatorOptions.cs) ile uyumludur.

### Randevu işlem geçmişi

Randevu detayındaki **İşlem geçmişi**, oluşturma, yeniden planlama, onay, red, iptal ve tamamlama işlemlerini en yeniden eskiye gösterir. Her kayıtta işlemi yapan kişinin o andaki adı ve rolü, işlem zamanı, önceki/sonraki durum ve işlem sonrasındaki hayvan, hizmet, hekim ve randevu saatleri saklanır. Sonradan bir adın değiştirilmesi eski kayıtları değiştirmez. Muayene notları işlem geçmişine kopyalanmaz; sağlık kaydında kalır.

Geçmişi okumak için önce randevuya **güncel erişim yetkisi** gerekir. Ardından üye yalnızca işlem anında kendi hesabına ait olan, veteriner yalnızca işlem anında kendisine atanmış olan kayıtları görür; Admin tümünü görebilir. Yönetici randevuyu başka bir hayvan sahibine veya hekime taşıdığında yeni kişiler önceki kişilere ait işlem kayıtlarını göremez. Yeniden planlama kaydı yalnızca işlem sonrasındaki bilgileri içerir.

İşlem geçmişi MVC, REST API veya MCP üzerinden yapılan randevu değişikliğinde ortak servis tarafından yazılır. Randevu ve geçmiş kaydı aynı SQLite transaction'ında, aynı `SaveChanges` çağrısıyla kaydedilir; başarısız işlem geçmişe eklenmez. İşlem anı veritabanında UTC olarak saklanır; API'deki `occurredAt` alanında İstanbul saat dilimiyle (`+03:00`) döner. Randevunun `startsAt`/`endsAt` alanları Türkiye yerel saatidir. Aynı andaki olaylar kimliklerine göre sıralanır.

Bu özellikten önceki randevular için geriye dönük işlem kaydı üretilmez; ilk sonraki gerçek işleme kadar geçmiş boş görünür. İzin verilen bir randevu kaydı silindiğinde bağlı işlem geçmişi de kalıcı olarak silinir; silme açıklaması ve onay mesajı bunu belirtir.

### Randevu kuralları

- Yeni talep `Pending` (**Bekliyor**) durumundadır. İlgili veteriner veya Admin onaylayabilir ya da reddedebilir.
- Randevu hem klinik çalışma gün/saatlerine hem seçilen hekimin müsaitlik aralığına tamamen sığmalıdır. Hekim seçilen hizmeti sunmalıdır.
- Geçmiş zamana randevu alınamaz. Randevunun başlangıç/bitiş saatleri **Europe/Istanbul** yerel saatidir; bu alanlara `Z` veya başka saat dilimi eklenmez. İşlem geçmişinin `occurredAt` alanı ise saat dilimini açıkça içerir.
- Uygun saat arama, randevu oluşturma ve yeniden planlama için son tarih İstanbul takviminde bugünden bir yıl sonrasıdır. O günün tüm uygun saatleri seçilebilir. Sonraki gün için API `400` döndürür.
- Çakışma hesabı yalnızca başlangıç saatini karşılaştırmaz: `yeniBaşlangıç < mevcutBitiş && yeniBitiş > mevcutBaşlangıç`. Aynı hayvanın farklı hekimlerle eşzamanlı randevusu da engellenir.
- Uygun saat listesi, seçilen hayvanın başka hekimlerdeki randevularını da dikkate alır. Hayvan değiştirildiğinde liste yenilenir. Düzenleme ekranında yalnızca düzenlenen yetkili kayıt hesaptan çıkarılır; mevcut saat diğer kurallara uygunsa tekrar seçilebilir. Hayvan ve randevu kimlikleri bu sorguda da sahiplik denetiminden geçer.
- Hizmet süresi ve ücret randevuya kopyalanır. Sonradan hizmet fiyatını değiştirmek önceki randevunun ücretini değiştirmez.
- Çakışma denetimi ve kayıt aynı SQLite yazma transaction'ı içindedir. Aynı boş saat için eşzamanlı iki talebin yalnızca biri kaydedilir; diğeri `409` alır.
- İptal edilen/reddedilen randevu saati tekrar seçilebilir. Yeniden planlanan aktif randevu yeniden onay bekler.
- Tamamlama için randevu onaylı olmalı, hizmetin bitiş saati geçmiş olmalı ve muayene notu girilmelidir. Tamamlanan klinik kayıtlar sonradan yeniden planlanamaz.
- İlişkili randevu veya aşı geçmişi bulunan hayvanı/hizmeti/hekimi silmek tarihçeyi kaybettirmemek için engellenir. Kullanımı biten hizmet ve hekim pasifleştirilebilir.

## Mimari ve proje yapısı

```text
src/PatiRota.Web/
  Contracts/       Doğrulamalı giriş modelleri ve DTO'lar
  Controllers/     MVC sayfaları, kimlik işlemleri ve REST API
  Data/            Identity DbContext, geliştirme örnekleri
  Data/Migrations/ EF Core Code First migration'ları
  Models/          Veritabanı varlıkları
  Services/        Ortak iş kuralları ve İstanbul saati
  Views/           Razor görünümleri
  wwwroot/         Yerel Bootstrap, jQuery, CSS ve JavaScript
tests/PatiRota.Tests/
  ClinicRulesTests.cs  Gerçek SQLite üzerinde servis entegrasyon testleri
  VetDirectoryTests.cs  Hekim ve hizmet görünürlüğü, hizmet filtreleri ve çalışma aralıkları
  VetDirectoryHttpTests.cs  Hizmet kartından randevuya geçiş, seçimler ve yetki kontrolleri
  ServiceConsistencyTests.cs  Doğum tarihi, muayene tamamlama ve bir yıllık randevu sınırı
  ConsistencyHttpTests.cs  Çelişkili hasta güncellemelerinde MVC ve REST davranışı
  SlotAvailabilityTests.cs  Hayvan takvimi, düzenleme ve saat sorgusu yetki testleri
  AppointmentSearchTests.cs  Randevu filtreleri, sayfalama ve yetkili tarihçe seçenekleri
  AppointmentHistoryTests.cs  İşlem geçmişi, yeniden atama yetkileri ve atomik kayıt
  AppointmentHistoryHttpTests.cs  Geçmiş DTO'su, MVC gösterimi ve HTTP yetkileri
  AppointmentHistoryMigrationTests.cs  Mevcut veritabanını kayıt kaybetmeden yükseltme
  VaccinationCalendarTests.cs  Aşı dönemleri, tarih sınırları ve pano sayaçları
  PetHealthTests.cs  Sağlık özeti, hekim notlarının ayrılması ve salt okunur erişim
  ReportFilterTests.cs  Hizmet/tarih filtreleri ve kayıtlı ücretlerden gelir hesabı
  ReportCsvExporterTests.cs  CSV hücreleri, Türkçe biçim ve formül benzeri metinler
  HttpIntegrationTests.cs  Gerçek HTTP hattında Identity, REST, CSRF ve MCP testleri
  PasswordChangeTests.cs  Şifre değiştirme, oturum yenileme, kilitleme ve hesap yetkileri
README.md           Proje raporu
teslim.txt          SABİS'e yüklenecek üç satırlık dosya
```

```mermaid
flowchart LR
    MVC["MVC / Razor"] --> Service["ClinicService"]
    REST["REST API / DTO"] --> Service
    MCP["MCP araçları"] --> Service
    Identity["ASP.NET Core Identity\nKullanıcı + roller"] --> Service
    Service --> EF["EF Core / LINQ"]
    EF --> SQLite[(SQLite)]
```

### Veritabanı modeli

```mermaid
erDiagram
    ApplicationUser ||--o{ Pet : owns
    ApplicationUser ||--o| Veterinarian : corresponds_to
    Veterinarian ||--o{ VetAvailability : has
    Veterinarian ||--o{ VetService : offers
    ClinicServiceEntity ||--o{ VetService : offered_by
    Pet ||--o{ Vaccination : receives
    Pet ||--o{ Appointment : attends
    Veterinarian ||--o{ Appointment : examines
    ClinicServiceEntity ||--o{ Appointment : requested_for
    Appointment ||--o{ AppointmentHistoryEntry : records
    ApplicationUser {
        string Id PK
        string FullName
        string Email
        string PasswordHash
    }
    Clinic {
        int Id PK "1 — tek klinik"
        string Name
        string Address
        string Phone
        time OpeningTime
        time ClosingTime
        int OpenDaysMask
    }
    ClinicServiceEntity {
        int Id PK
        string Name
        int DurationMinutes
        decimal Price
        bool IsActive
    }
    Veterinarian {
        int Id PK
        string UserId FK "benzersiz"
        string FullName
        string Specialty
        bool IsActive
    }
    VetService {
        int VetId PK,FK
        int ServiceId PK,FK
    }
    VetAvailability {
        int Id PK
        int VetId FK
        int DayOfWeek
        time StartTime
        time EndTime
    }
    Pet {
        int Id PK
        string OwnerId FK
        string Name
        string Species
        string Breed
        date BirthDate
        decimal Weight
    }
    Vaccination {
        int Id PK
        int PetId FK
        string Name
        date GivenOn
        date NextDueOn
        string Notes
    }
    Appointment {
        int Id PK
        int PetId FK
        int ServiceId FK
        int VetId FK
        datetime StartsAt
        datetime EndsAt
        int DurationMinutes "anlık kopya"
        decimal Fee "anlık kopya"
        int Status
        string ExamNote
    }
    AppointmentHistoryEntry {
        int Id PK
        int AppointmentId FK
        datetime OccurredAtUtc
        int Action
        string ActorName
        string ActorRole
        string OwnerId "işlem anındaki erişim kapsamı"
        string VetUserId "işlem anındaki erişim kapsamı"
        int PreviousStatus "boş olabilir"
        int Status
        string PetName
        string ServiceName
        string VetName
        datetime StartsAt
        datetime EndsAt
    }
```

Identity'nin kullanıcı/rol/claim/token tabloları EF Core Identity tarafından oluşturulur. `VetService` birleşik anahtarlı çoktan çoğa ilişki tablosudur. `Veterinarian.UserId` benzersizdir. Hekim ve hayvanın başlangıç/bitiş saatleri üzerinde çakışma sorgularını destekleyen indeksler bulunur. Tek klinik seçildiği için `Clinic.Id = 1` veritabanı kısıtı vardır.

`AppointmentHistoryEntry`, randevuya bire-çok bağlıdır ve randevu silindiğinde `Cascade` ile silinir. `OwnerId`/`VetUserId` işlem anındaki erişim kapsamının kopyalarıdır; kullanıcı tablosuna güncel ilişki olarak bağlanmaz ve DTO'ya dahil edilmez. Adlar ile randevu saatleri de olay anındaki değerleri korur. `(AppointmentId, OccurredAtUtc, Id)` indeksi geçmiş sorgusunu destekler. Yeni migration yalnızca geçmiş tablosunu ve indeksini ekler; mevcut randevuları değiştirmez ve geçmiş olay üretmez.

## REST API

API, entity veya navigation property döndürmez; `Contracts` içindeki DTO'ları döndürür. LINQ filtreleri veri sahipliği, tarih, hizmet, hekim ve aşı takvimi sorgularında kullanılır. Randevu oluşturma ekranı uygun saatleri, rapor ekranı rapor verilerini `fetch` ile REST API'den alır.

| Yöntem | Uç | Açıklama |
| --- | --- | --- |
| POST | `/api/auth/token` | E-posta/parola ile süreli erişim belirteci |
| GET | `/api/services` | Hizmet DTO'ları |
| GET / POST / PUT / DELETE | `/api/services`, `/api/services/{id}` | Hizmet okuma ve Admin yönetimi |
| GET | `/api/vets`, `/api/vets?serviceId=1` | Tüm görünür hekimler veya seçilen hizmeti sunanlar |
| GET | `/api/vets/{id}` | Tek hekimin profili, hizmetleri ve haftalık çalışma aralıkları |
| POST / PUT / DELETE | `/api/vets`, `/api/vets/{id}` | Admin için hekim oluşturma, düzenleme ve silme |
| GET | `/api/slots?serviceId=1&date=2030-01-08&vetId=1&petId=1` | Hekim ve hayvanın takvimine uygun saatler; `vetId` ve `petId` isteğe bağlı |
| GET | `/api/pets` | Kullanıcının erişebildiği hayvanlar |
| GET | `/api/pets/{id}` | Yetki denetimli tek hayvan |
| GET | `/api/pets/{id}/health` | Hayvan profili, erişilebilir randevular ve aşı geçmişini bir sağlık DTO'sunda döndürür |
| POST / PUT / DELETE | `/api/pets`, `/api/pets/{id}` | Hayvan oluşturma, güncelleme ve silme |
| GET | `/api/vaccinations?petId=1&period=Upcoming` | Hayvanın aşı kayıtları; hayvan ve sonraki doz dönemi filtreleri isteğe bağlı |
| GET / POST / PUT / DELETE | `/api/vaccinations`, `/api/vaccinations/{id}` | Yetki denetimli aşı CRUD; yazma Admin veya ilgili veteriner |
| GET | `/api/appointments` | Kullanıcıya göre filtrelenen randevular; mevcut dizi yanıtı korunur |
| GET | `/api/appointments/search` | Birlikte çalışan durum/gün/hayvan/hizmet/hekim filtreleri ve sayfalı DTO |
| GET | `/api/appointments/{id}` | Yetki denetimli tek randevu |
| GET | `/api/appointments/{id}/history` | Güncel erişime ve işlem anındaki sahip/hekim kapsamına göre süzülen işlem geçmişi |
| POST | `/api/appointments` | Randevu oluşturma |
| PUT | `/api/appointments/{id}` | Randevuyu yeniden planlama |
| DELETE | `/api/appointments/{id}` | İzin verilen randevu kaydını silme |
| PATCH | `/api/appointments/{id}/status` | `{ "status": "Approved", "note": null }`; onay, red, iptal veya tamamlama |
| GET | `/api/reports?from=2030-01-01&to=2030-01-31&serviceId=1` | Admin için tarih ve hizmet filtreli adet/ciro raporu; filtreler isteğe bağlı |
| GET | `/api/reports/export?from=2030-01-01&to=2030-01-31&serviceId=1` | Aynı filtrelerle Admin'e CSV dosyası indirir |
| GET / PUT | `/api/clinic` | Klinik bilgisi okuma ve Admin ayar güncellemesi |

Tablodaki toplu CRUD satırlarında `POST` koleksiyon ucuna, `GET / PUT / DELETE` tekil `{id}` ucuna uygulanır. Eski `/api/appointments` listesi `status` ve `date` ile filtrelenir ve sayfalama olmadan `AppointmentDto[]` döndürmeye devam eder. Aşı listesi `petId`, `petName` ve `period` ile filtrelenebilir. Birden fazla aşı filtresi birlikte kullanıldığında hepsi uygulanır. Örnek randevu oluşturma tarihlerini kullanmadan önce bugünden başlayarak en fazla bir yıl içindeki bir tarihle değiştirin.

`GET /api/vets?serviceId=1` sorgusu, hizmeti sunan hekimleri adlarına, aynı ad için kimliklerine göre sıralar. Her profilin diğer görünür hizmetleri de yanıtta yer alır. Geçersiz veya sıfırdan küçük ya da sıfıra eşit kimlik `400` döndürür. Pozitif bir hizmet kimliğiyle eşleşen görünür hekim yoksa yanıt `200` ve `[]` olur. Görünmeyen tekil hekim profili `404` döndürür.

`/api/appointments/search` sorgusu isteğe bağlı `status`, `date` (`YYYY-MM-DD`), `petId`, `serviceId` ve `vetId` filtrelerinin kesişimini alır. Durum değerleri `Pending`, `Approved`, `Rejected`, `Completed` ve `Cancelled` şeklindedir; günün başlangıç/bitiş sınırları İstanbul yerel saatiyle dahildir. `page` varsayılanı **1** ve en küçük değeri **1**, `pageSize` varsayılanı **10** ve izin verilen aralığı **1–50**'dir. Ekranda 10/20/50 seçenekleri sunulur; URL'deki geçerli farklı bir boyut da korunur.

Yanıt `items`, `page`, `pageSize`, `totalCount` ve `totalPages` alanlarını içerir. Yetki ve tüm filtreler uygulandıktan sonra toplam kayıt sayısı hesaplanır; kayıtlar başlangıç zamanı azalan, eşitlikte kimlik azalan sırayla veritabanında `Skip`/`Take` ile sayfalanır. Son sayfayı aşan istek son geçerli sayfaya indirilir. Boş sonuç `200` ile `items: []`, `page: 1`, `totalCount: 0`, `totalPages: 0` döndürür. Toplamlar da yalnızca kullanıcının erişebildiği randevuları kapsar.

Geçersiz tarih/durum, pozitif olmayan kimlik/sayfa veya sınır dışı sayfa boyutu MVC ve API'de `400` döndürür. Bulunamayan veya erişim dışı hayvan filtresi `404` döndürür; veterinerin kendi iptal/reddedilmiş randevusundaki hayvanı filtrelemesine izin verilir. Pozitif fakat eşleşmeyen hizmet/hekim kimliği boş sonuç verir. MVC randevu listesi ve yeni arama API'si aynı servis sorgusunu kullanır; yanıtları `no-store` ile önbelleğe alınmaz.

Aşı takvimindeki `period` değerleri: `All` tüm kayıtlar (varsayılan), `Upcoming` sonraki doz tarihi bugün ile bugünden 30 gün sonrası arasında olanlar (iki sınır dahil), `Overdue` sonraki doz tarihi bugünden önce olanlar, `Unscheduled` sonraki doz tarihi girilmemiş olanlar. Gün sınırı **Europe/Istanbul** saatine göredir. Yaklaşan ve tarihi geçmiş kayıtlar sonraki doz tarihine göre eskiden yeniye sıralanır; diğer listeler uygulama tarihine göre yeniden eskiye sıralanır. Geçersiz dönem `400`, erişim yetkisi olmayan hayvan kimliği `404` döndürür.

Panodaki “Önümüzdeki 30 gün” sayısı yalnızca `Upcoming` kayıtlarını içerir. Tarihi geçmiş kayıtlar ayrı sayaç ve listeyle gösterilir; ilgili bağlantılar filtrelenmiş aşı takvimini açar. Bu sınıflandırma kaydedilmiş sonraki doz tarihine dayanır; aşı planı veteriner hekim tarafından değerlendirilir.

Raporlarda başlangıç ve bitiş günleri dahildir. `serviceId` verilirse yalnızca o hizmetin satırı döner; geçmişi korumak için pasif hizmetler de seçilebilir. Seçilen aralıkta randevusu olmayan hizmet sıfır değerlerle gösterilir. Randevu sayısı tüm durumları, gelir ise yalnızca tamamlanmış randevularda saklanan ücretleri içerir. Güncel hizmet fiyatının değiştirilmesi geçmiş gelir hesabını değiştirmez. Geçersiz filtre `400`, bulunamayan hizmet `404` döndürür; JSON ve CSV uçları yalnızca Admin'e açıktır.

Rapor ekranındaki **CSV indir** düğmesi başarılı rapor yüklemesinden sonra açılır. Filtre değişikliği, yükleme veya hata sırasında kapanır; tekrar **Raporu getir** seçildiğinde yeni sonuçlarla kullanılabilir. İndirme, en son yüklenen raporun tarih ve hizmet filtrelerini gönderir. Sunucu indirme sırasında güncel veriyi aynı servis üzerinden yeniden sorgular. **Tüm zamanlar**, tarih ve hizmet filtrelerini birlikte temizler.

CSV dosyası `patirota-hizmet-raporu.csv` adıyla, UTF-8 BOM, noktalı virgül ayırıcı ve virgüllü iki basamaklı tutar biçimiyle üretilir. Sütunlar hizmet adı, toplam randevu, tamamlanan randevu ve gelir (TRY) şeklindedir. Tırnaklar ve satır sonları CSV hücreleri içinde korunur. Excel'de formül olarak yorumlanabilecek hizmet adlarına, tırnaklanmış hücrenin içinde sekme öneki eklenir; veritabanındaki ad değiştirilmez. Bu, Excel'e yönelik bir önlemdir; tüm elektronik tablo uygulamalarında aynı yorumlama davranışı garanti edilmez. [OWASP CSV Injection açıklaması](https://community.owasp.org/attacks/CSV_Injection).

Randevu düzenlerken `/api/slots` sorgusuna `excludeAppointmentId` eklenebilir. Bu kimlik yalnızca kullanıcının düzenlemeye yetkili olduğu, gelecekteki bekleyen/onaylı bir kaydı gösterebilir. `petId` verilmezse bu kaydın hayvanı kullanılır. Yeni bir randevu oluştururken bu parametre gönderilmez; kayıt anındaki çakışma denetimi her durumda yeniden çalışır.

**HTTP durumları:** `200` başarılı okuma/güncelleme, `201` oluşturma, `204` silme, `400` geçersiz veri, `401` kimlik doğrulama gerekli, `403` rol yetkisi yok, `404` kayıt yok veya kullanıcıya ait değil, `409` çakışma veya ilişkili kayıt nedeniyle işlem yapılamıyor.

Sağlık özeti yanıtının alanları `pet`, `appointments`, `vaccinations` ve `generatedAt` şeklindedir. `generatedAt` Türkiye yerel saatini belirtir. API/MCP randevu listesi erişilebilir tüm durumları içerir; yazdırma görünümü bunlardan yalnızca `Completed` olanları gösterir. Randevular seçilen hayvana göre veritabanında filtrelenir. Aşıdaki `nextDueOn`/`notes` ve randevudaki `examNote` alanları boşsa hem REST hem MCP yanıtında açıkça `null` döner. Sağlık API'si ve MVC görünümleri `no-store` yanıtıyla önbelleğe alınmaz.

İşlem geçmişi API'si `AppointmentHistoryDto[]` döndürür. `action`, `Created`, `Rescheduled` veya `StatusChanged` değerini alır; onay/red/iptal/tamamlama `status` alanından anlaşılır. Oluşturma kaydında `previousStatus` açıkça `null` döner. Yetkili ancak geçmişi olmayan randevu `200` ve `[]`, bulunamayan veya erişilemeyen randevu `404`, kimlik doğrulaması olmayan API çağrısı `401` döndürür. Geçmiş API'si ve randevu detay sayfası `no-store` yanıtı kullanır.

### Örnek istek ve cevap

Önce geçerli kullanıcıyla `POST /api/auth/token` çağrılır. Dönen belirteç kişiye özeldir, kod deposuna yazılmaz. ASP.NET Core Identity'nin şifreli Bearer token'ıdır; JWT değildir.

```http
POST /api/auth/token HTTP/1.1
Content-Type: application/json

{"email":"deniz@example.com","password":"Pati123!"}
```

Uygun saat sorgusundan alınan gerçek `petId`, `serviceId`, `vetId` ve `startsAt` değerlerini kullanın. Aşağıdaki tarih/kimlikler şemayı göstermek için örnektir:

```http
POST /api/appointments HTTP/1.1
Authorization: Bearer <accessToken>
Content-Type: application/json

{"petId":1,"serviceId":1,"vetId":1,"startsAt":"2030-01-08T10:00:00"}
```

Başarılı yanıt `201 Created` ve kayda işaret eden `Location` başlığı içerir. DTO biçimi:

```json
{
  "id": 12,
  "petId": 1,
  "petName": "Pamuk",
  "ownerName": "Deniz Yılmaz",
  "serviceId": 1,
  "serviceName": "Genel muayene",
  "vetId": 1,
  "vetName": "Selin Arslan",
  "startsAt": "2030-01-08T10:00:00",
  "endsAt": "2030-01-08T10:30:00",
  "durationMinutes": 30,
  "fee": 850,
  "status": "Pending",
  "examNote": null
}
```

Çakışmada başarılı kayıt yanıtı yerine `409 Conflict` ve açıklayıcı Problem Details döner. Bekleyen ve onaylı randevular çakışma hesabına dahildir.

Sayfalı arama örneği (kimlikler ve kayıtlar gösterim amaçlıdır):

```http
GET /api/appointments/search?status=Pending&date=2030-01-08&petId=1&serviceId=1&vetId=1&page=1&pageSize=10 HTTP/1.1
Authorization: Bearer <accessToken>
```

`200 OK` yanıtı, kayıtları aynı `AppointmentDto` biçimiyle `items` içinde döndürür:

```json
{
  "items": [
    {
      "id": 12,
      "petId": 1,
      "petName": "Pamuk",
      "ownerName": "Deniz Yılmaz",
      "serviceId": 1,
      "serviceName": "Genel muayene",
      "vetId": 1,
      "vetName": "Selin Arslan",
      "startsAt": "2030-01-08T10:00:00",
      "endsAt": "2030-01-08T10:30:00",
      "durationMinutes": 30,
      "fee": 850,
      "status": "Pending",
      "examNote": null
    }
  ],
  "page": 1,
  "pageSize": 10,
  "totalCount": 1,
  "totalPages": 1
}
```

İşlem geçmişi örneği; aşağıdaki kimlik ve zamanlar gösterim amaçlıdır:

```http
GET /api/appointments/12/history HTTP/1.1
Authorization: Bearer <accessToken>
```

`200 OK` yanıtı:

```json
[
  {
    "id": 31,
    "action": "Created",
    "occurredAt": "2030-01-07T08:00:00+03:00",
    "actorName": "Deniz Yılmaz",
    "actorRole": "Uye",
    "previousStatus": null,
    "status": "Pending",
    "petName": "Pamuk",
    "serviceName": "Genel muayene",
    "vetName": "Selin Arslan",
    "startsAt": "2030-01-08T10:00:00",
    "endsAt": "2030-01-08T10:30:00"
  }
]
```

Tarayıcıda oturum çereziyle yapılan yazma çağrıları antiforgery doğrulamasından geçer. Haricî istemciler `Authorization: Bearer ...` kullanır. MCP yalnızca Bearer kimliğini kabul eder; web oturum çerezi MCP çağrısını yetkilendirmez.

## MCP sunucusu ve yapay zekâ entegrasyonu

Uç: **`http://localhost:5180/mcp`**, taşıma: **Streamable HTTP**. Her çağrıda `Authorization: Bearer <accessToken>` gereklidir. Sunucu kullanıcı kimliğini belirteçten alır; araç argümanından kullanıcı seçilemez. OAuth sunucusu veya ücretli bir yapay zekâ servisi gerektirmeyen, yerel geliştirme için belirteçle bağlantı modeli kullanılır.

| Araç | Amaç | Veri yazıyor mu? |
| --- | --- | --- |
| `uygun_saatler` | Hizmet ve tarihe göre boş hekim/saat listesini getirir; isteğe bağlı `hayvanId` ve `hekimId` ile daraltılır | Hayır |
| `asi_takvimi` | İzin verilen hayvanın aşı kayıtlarını getirir; isteğe bağlı `donem` ve `hayvanId` filtrelerini kullanır | Hayır |
| `randevu_olustur` | Yetki, müsaitlik ve çakışmayı kontrol edip Bekliyor durumunda randevu oluşturur | **Evet** |
| `hayvanlarim` | Kullanıcının erişebildiği hayvan kimliklerini ve temel bilgilerini getirir | Hayır |
| `saglik_ozeti` | `hayvanId` ile profil, aşı geçmişi ve yetki kapsamındaki randevu/muayene notlarını getirir | Hayır |
| `hizmetler` | Hizmet kimliklerini, sürelerini ve ücretlerini getirir | Hayır |

`asi_takvimi` için `hayvanAdi` zorunludur. `donem` değerleri `tumu` (varsayılan), `yaklasan`, `geciken` ve `planlanmamis` olup REST API'deki dönemlerle aynı kuralları kullanır. Aynı adlı hayvanları ayırmak için isteğe bağlı `hayvanId` gönderilebilir. Yalnızca hayvan adıyla yapılan önceki çağrılar tüm geçmişi döndürmeye devam eder. Her filtre kullanıcının mevcut veri erişim sınırları içinde uygulanır.

`saglik_ozeti` aracına yalnızca `hayvanId` gönderilir; kimlik `hayvanlarim` sonucundan seçilir. Örneğin araç adı `saglik_ozeti`, argümanları `{ "hayvanId": 1 }` olan `tools/call` isteği, erişim yetkisi varsa aynı hayvanın REST sağlık özetiyle eşleşen kayıtlarını getirir. Araç veri değiştirmez; yabancı veya bulunamayan hayvan için hata döner.

Örnek MCP `tools/call` isteği; `hayvanId` yerine `hayvanlarim` aracından alınan gerçek kimlik kullanılmalıdır:

```json
{
  "jsonrpc": "2.0",
  "id": 1,
  "method": "tools/call",
  "params": {
    "name": "asi_takvimi",
    "arguments": { "hayvanAdi": "Pamuk", "hayvanId": 1, "donem": "yaklasan" }
  }
}
```

### MCP Inspector ile deneme

1. Uygulamayı başlatıp oturum açın. MCP bağlantı ekranından veya `/api/auth/token` üzerinden kişisel belirteç alın.
2. Node.js kurulu bir terminalde `npx @modelcontextprotocol/inspector@v1-latest` çalıştırın. Bu komut, burada anlatılan klasik Inspector arayüzünü açar; yeni v2 sürümü için resmî kaynaktaki Node.js gereksinimini kontrol edin.
3. Inspector'da **Streamable HTTP** taşımasını seçin; sunucu URL'sine `http://localhost:5180/mcp` yazın.
4. İstek başlıklarına `Authorization` / `Bearer <accessToken>` ekleyin. Belirteci URL'ye yazmayın.
5. Bağlanın ve **Tools → List Tools** ile araçları listeleyin.
6. `asi_takvimi` aracına kendi hesabınızdaki hayvanın adını gönderin. Ardından `uygun_saatler` ile gerçek bir boş saat bulun; `randevu_olustur` çağrısından sonra web ekranında Bekliyor kaydını kontrol edin.
7. Aynı saate ikinci talep ve başka kullanıcıya ait hayvan ile talep deneyin; açıklayıcı hata dönmelidir.

Inspector sürümüne göre özel başlık alanı **Headers**, **Authentication** veya **Authorization** içinde bulunabilir. Proje OAuth keşfi sunmadığı için Bearer başlığı elle girilir. Belirteç süresi dolduğunda tekrar giriş yaparak yenisini alın. [Resmî Inspector kaynağı](https://github.com/modelcontextprotocol/inspector).

### VS Code ile bağlantı

VS Code'un MCP sunucusu ekleme ekranında HTTP sunucusu URL'si olarak aynı `/mcp` adresini, özel istek başlığı olarak `Authorization: Bearer <accessToken>` değerini kullanın. Depoya gerçek belirteç içeren yapılandırma eklemeyin. VS Code/Copilot sürümüne göre editör ve Copilot MCP yapılandırma yerleri farklılaşabildiğinden kullanılan istemcinin [resmî MCP kurulum yönergesini](https://code.visualstudio.com/docs/agent-customization/mcp-servers) izleyin.

## Doğrulama ve testler

13 Aralık 2026 tarihinde **148 testin tamamı geçti**. Bunların 101'i servis ve veritabanı, 13'ü CSV biçimi, 33'ü HTTP/MCP entegrasyonu ve biri migration testidir.

Hekim dizini için yedi servis ve üç HTTP testi eklendi. Testler aynı adlı hekimleri, üç hizmet ve on iki çalışma aralığının tekrarsız dönmesini, pasif kayıtların görünürlüğünü ve randevu ön seçimlerini kapsar. Admin pasif kayıtları yönetebilir ancak bu kayıtlar Admin'in de randevu seçeneklerine girmez. Hekim listesi ve profil sorguları hizmetleri ve çalışma aralıklarını ayrı sorgularla yükler. Randevu kaydında yalnızca seçilen günün çalışma aralıkları alınır. EF Core'un çoklu koleksiyon uyarısı `ClinicHarness` testlerinde hata sayılır.

Chrome'da ayrı bir deneme veritabanıyla **Diş sağlığı → Hekimleri gör → Profili incele → Randevu oluştur** akışı denendi. Seçilen hekim ve hizmetle bekleyen bir randevu kaydedildi. Geri dönüş, filtre temizleme, eşleşmeyen hizmet, hekim bulunmayan bir hizmetten başka hizmete geçiş ve yönetici profil düzenlemesi kontrol edildi. 390 piksel genişlikte yatay taşma veya JavaScript hatası görülmedi.

Tarih tutarlılığına yönelik 19 test, hasta bilgilerinin çelişkili bir düzenlemede korunmasını, yetki sınırlarını, muayene notunun sonradan girilmesini ve bir yıllık randevu sınırını kapsar. Normal yıl ve artık yıl örneklerinde son günün son uygun saati kaydedilebildi. Sınırın ertesi günü hem saat sorgusu hem kayıt isteği reddedildi.

Chrome'da 15 form doğrulama senaryosu geçti. Ayrıca ayrı bir deneme veritabanında klinik ve aşı formlarının hatalı değerleri göndermediği, düzeltme sonrası kaydedilebildiği ve doğum tarihi çelişkisinde hasta bilgilerinin korunduğu doğrulandı. Mobil görünümde (390 piksel) hata mesajı yatay taşma yapmadı. Bir yıl sonraki 12 Aralık 2027 pazar gününe deneme kliniğinde hekim çalışma aralığı eklendi ve formdan son uygun saat olan 17.30'a randevu alındı.

11 Aralık 2026 tarihinde şifre değiştirme Chrome'da doğrulandı: uyuşmayan şifre tekrarı istemcide gönderimi engelledi; yanlış mevcut şifre ve yetersiz yeni şifre sunucuda reddedildi, şifre alanları boşaltıldı. Başarılı değişiklikten sonra oturum ve **Beni hatırla** tercihi korundu; eski şifreyle API girişi `401`, yeni şifreyle giriş `200` döndürdü. Menüde etkin sayfa doğru gösterildi; 390 piksel mobil görünümde yatay taşma ve JavaScript hatası görülmedi. Kontrol ayrı bir deneme veritabanında yapıldı; kullanılan deneme hesabının şifresi geri alındı ve asıl yerel veritabanındaki hesaplar değiştirilmedi.

5 Aralık 2026 tarihinde işlem geçmişi Chrome'da kontrol edildi: MVC formundan oluşturma, düzenleme ve iptal; API üzerinden hekim onayı; eski/yeni randevu saatlerinin korunması ve olayların sırası doğrulandı. Önceden oluşturulmuş örnek randevularda geçmişin boş olduğu görüldü. 390 piksel mobil görünümde ve 200 karakterlik kesintisiz deneme adında sayfa yatay taşması, JavaScript hatası oluşmadı. Geçici randevu API üzerinden `204` ile silindi; ardından geçmiş ucu `404` döndürdü.

5 Aralık 2026 tarihinde randevu arama ekranı Chrome'da doğrulandı: tüm filtrelerin birlikte çalışması, önceki/sonraki bağlantılarında filtrelerin ve özel `pageSize=2` değerinin korunması, filtre değişince ilk sayfaya dönülmesi, temizleme, boş sonuç ve çok büyük sayfa numarasının (`int.MaxValue`) son sayfaya indirilmesi başarılı oldu. 390 piksel mobil görünümde sayfa yatay taşması ve JavaScript hatası görülmedi. Kontrol için oluşturulan üç geçici randevu işlem sonunda API üzerinden `204` yanıtıyla silindi.

2 Aralık 2026 tarihinde Chrome'da dört aşı dönemi, filtrelerin korunması ve temizlenmesi, boş sonuç mesajı ve panodaki ayrı sayaçlar kontrol edildi. 390 piksel mobil görünümde sayfa taşması ve JavaScript hatası görülmedi. Görünüm kontrolünde eklenen geçici aşı kayıtları işlem sonunda silindi.

Rapor ekranı da Chrome'da kontrol edildi: gerçek CSV indirme, dosyanın ekranla aynı filtreleri kullanması, filtre değişince indirmenin kapanması, geçersiz tarih, sunucu hatası, eski isteğin geç dönmesi ve filtreleri temizleme senaryoları başarılı oldu. 390 piksel mobil rapor görünümünde sayfa taşması ve JavaScript hatası görülmedi.

3 Aralık 2026 tarihinde sağlık profili ve özeti Chrome'da kontrol edildi. Örnek hasta özeti A4 PDF'de tek sayfa, tarayıcıda eklenen uzun deneme notu dört sayfa olarak üretildi. Yazdırmada menüler ve düğmeler gizlendi; 390 piksel profil/özet görünümlerinde ve uzun kesintisiz metinde yatay taşma olmadı. Bu deneme veritabanını değiştirmedi. MCP Inspector **1.0.7** üzerinden gerçek `saglik_ozeti` çağrısı başarılı oldu.

30 Kasım 2026 tarihinde Chrome ile üç rolün ekranları, web formundan randevu oluşturma/silme, uygun saatlerin API'den yüklenmesi, rapor ekranı ve 390 piksel mobil görünüm kontrol edildi. Aynı tarihte MCP Inspector **1.0.7** ile gerçek `asi_takvimi("Pamuk")` çağrısı başarılı oldu.

Uygun saat geliştirmesi ayrıca Chrome'da doğrulandı: hayvan değişince önceki saat seçimi temizlenir; hayvanın diğer hekimdeki randevusuyla çakışan saat listelenmez; düzenleme ekranında mevcut saat seçili gelir ve aynı saatle kaydetme başarılı olur. Bu kontrolün geçici randevusu işlem sonunda silindi; JavaScript hatası oluşmadı.

```powershell
dotnet build PatiRota.sln
dotnet test PatiRota.sln --no-build
```

Servis entegrasyon testleri geçici, gerçek SQLite dosyaları oluşturur ve İstanbul saatini denetlenebilir bir `TimeProvider` üzerinden sabitler. EF InMemory yerine SQLite kullanılması transaction ve eşzamanlılık davranışını da sınar.

Test kapsamı: başka kullanıcının kaydına erişim/değişiklik, sahte OwnerId, aşı yazma yetkisi, hizmetin tam süresinin çakışma hesabına katılması, aynı hayvanın iki hekimle çakışması, eşzamanlı rezervasyon, hizmet süre/ücret kopyası, klinik/hekimin müsaitliği, onay yetkisi, yeniden planlama, tamamlamanın ön koşulları ve ilişkili sağlık geçmişinin korunması. HTTP entegrasyon testleri ayrıca gerçek Identity belirteci, API durum kodları, DTO biçimi, çerezli istekte CSRF engeli, MCP araç keşfi ve MCP üzerinden randevu yazma/çakışma denetimini kapsar.

`PasswordChangeTests.cs` içindeki yedi HTTP testi, üç rolün kendi şifresini değiştirmesini, eski şifrenin artık kabul edilmemesini, yeni şifreyle girişi, parola özeti ve güvenlik damgasının değişmesini ve **Beni hatırla** tercihinin korunmasını sınar. Yetkisiz/bearer erişimi, CSRF, sahte kullanıcı kimliği ve rol alanları, geçersiz/yetersiz/aynı şifre, şifrelerin yanıta taşınmaması, `no-store` başlığı ve beş yanlış mevcut şifreden sonra kilitleme/çıkış da denetlenir.

Saat sorgusu testleri, başka hekimdeki hayvan çakışmalarını, bitişik saatlerin serbest kalmasını, düzenlenen kaydın kendi saatini engellememesini ve başka bir hayvana geçişi kapsar. Başka kullanıcıya ait veya bulunmayan kimlikler, geçmiş/sonlanmış randevular ve veterinerin yeniden planlama yetkisi de sınanır. REST ve MCP üzerinden hayvan filtresinin aynı sonucu üretmesi doğrulanır.

`AppointmentSearchTests.cs` filtrelerin kesişimini, günün iki sınırını, aynı saatteki kayıtların kimliğe göre tutarlı sıralanmasını, sayfalarda tekrar olmamasını ve toplamların üye/veteriner/Admin yetkisine göre hesaplanmasını sınar. Geçersiz sorgular, boş sonuçlar, çok büyük sayfa numarası, başka kullanıcıya ait/bulunamayan hayvanlar ve eski dizi yanıtıyla kayıt eşliği kontrol edilir. Pasif hizmet/hekim seçenekleri ve veterinerin iptal/red tarihçesini görmesinin sağlık erişimini genişletmemesi de kapsanır. `HttpIntegrationTests.cs` arama DTO'sunu, eski API uyumunu, MVC/API sorgu doğrulamasını ve bu tarihçe yetkilerini gerçek HTTP istekleriyle doğrular.

`AppointmentHistoryTests.cs` gerçek aktör adı, ad/saat kopyalarının korunması, UTC/İstanbul dönüşümü, olay sırası, geçersiz işlemlerde kayıt oluşmaması, yeniden atamada geçmişin ayrılması ve silme davranışını sınar. Geçmiş yazımını reddeden SQLite tetikleyicisiyle randevu değişikliğinin de geri alınması; eşzamanlı rezervasyonda yalnızca başarılı randevunun geçmişinin oluşması kontrol edilir. `AppointmentHistoryHttpTests.cs`, REST ve MVC erişimini, DTO'da özel kapsam alanları ve muayene notu bulunmamasını, `no-store` başlığını ve aktör adının HTML olarak çalıştırılmadan gösterilmesini doğrular. `AppointmentHistoryMigrationTests.cs`, ilk migration ile oluşturulmuş veritabanını yükselterek mevcut randevu, ücret, not ve ilişkilerin korunmasını; eski kayıtlar için geçmiş uydurulmamasını denetler.

Aşı takvimi testleri dün, bugün, 30 ve 31 gün sonrası ile tarihi planlanmamış kayıtları ayırır. İstanbul'da gece yarısı değişimi, hayvan adı/kimliği ile dönem filtrelerinin birlikte çalışması, üye/veteriner/Admin veri erişimi ve panodaki ayrı sayaçlar sınanır. REST ile MCP'nin aynı kayıtları döndürmesi, geçersiz dönemlerin reddedilmesi ve eski tek argümanlı MCP çağrısının korunması da HTTP testleriyle doğrulanır.

Rapor testleri tarih sınırları ile hizmet filtresinin kesişimini, pasif hizmetlerin geçmişini, sıfır sonuçları ve yalnızca tamamlanmış kayıtlardaki ücretlerin ondalık hassasiyetini koruyarak toplanmasını sınar. CSV bağımsız bir ayrıştırıcıyla okunur; Türkçe karakterler, tırnak, ayırıcı, satır sonu ve formül benzeri hizmet adları kontrol edilir. HTTP testleri JSON/CSV sonuç eşleşmesini, dosya başlıklarını, önbelleğe almama ayarını ve yönetici yetkisini doğrular.

Sağlık özeti testleri sahiplik, aynı hastadaki iki hekimin notlarının ayrılması, iptal/red ilişkilerinde erişim engeli, boş geçmiş, planlanmamış aşı tarihi, İstanbul saat damgası ve okumanın verileri değiştirmemesini kapsar. HTTP testleri REST/MCP kayıt eşliğini, salt okunur araç tanımını, MVC erişim denetimini ve muayene notlarının HTML olarak çalıştırılmadan gösterilmesini doğrular.

## Ekran görüntüleri

Görseller çalışan yerel uygulamadan, yalnızca örnek veriler kullanılarak alınmıştır. Erişim anahtarları görüntülere dahil edilmemiştir.

### Hayvan sahibi panosu

Tarihi geçmiş doz kayıtları ve önümüzdeki 30 günün kayıtları ayrı gösterilir. Kontrol için oluşturulan geçici örnek kayıtlar görüntü alındıktan sonra silinmiştir.

![Ayrı aşı hatırlatma listeleriyle PatiRota hayvan sahibi panosu](docs/screenshots/asi-hatirlatmalari.png)

### Aşı takvimi

Hayvan ve sonraki doz dönemi birlikte filtrelenebilir; seçili filtreler sonuç ekranında korunur.

![Yaklaşan dozlara göre filtrelenmiş aşı takvimi](docs/screenshots/asi-takvimi.png)

### Doğum tarihi kontrolü

![Kayıtlı aşıdan sonraki bir doğum tarihi girildiğinde gösterilen uyarı](docs/screenshots/dogum-tarihi-kontrolu.png)

### Yazdırılabilir sağlık özeti

![Hasta bilgileri, tamamlanan muayeneler ve aşı geçmişi](docs/screenshots/saglik-ozeti.png)

![Gezinme menüsü ve düğmelerin gizlendiği yazdırma görünümü](docs/screenshots/saglik-ozeti-yazdir.png)

### Hizmete göre hekim listesi

![Diş sağlığı filtresiyle eşleşen hekim ve vurgulanan hizmet](docs/screenshots/hekim-filtresi.png)

### API ile uygun saat seçimi

![Randevu formu ve müsait saatler](docs/screenshots/randevu.png)

### Randevu arama ve sayfalama

Durum, gün, hayvan, hizmet ve hekim filtreleri birlikte uygulanır; sonuç toplamı ve sayfa bağlantıları seçili filtreleri korur. Görseller 5 Aralık 2026 tarihindeki tarayıcı kontrolünde yenilenmiştir.

![Birlikte kullanılan filtreler ve sayfa bağlantılarıyla randevu arama ekranı](docs/screenshots/randevu-arama.png)

### Randevu işlem geçmişi

İşlemi yapan kişi, önceki/sonraki durum ve işlem sonrasındaki randevu bilgileri en yeni işlemden başlayarak gösterilir. Görseller 5 Aralık 2026 tarihindeki tarayıcı kontrolünde alınmıştır; deneme randevusu işlem sonunda silinmiştir.

![Oluşturma, onay ve yeniden planlama kayıtlarıyla randevu işlem geçmişi](docs/screenshots/randevu-gecmisi.png)

### Mevcut saati koruyarak randevu düzenleme

Kayıt düzenlenirken kendi saati müsaitlik listesinden çıkarılmaz. Hayvanın ve hekimin diğer randevuları çakışma hesabında kalır.

![Mevcut saat seçili randevu düzenleme ekranı](docs/screenshots/randevu-duzenleme.png)

### Yönetici raporları

Tarih ve hizmet filtreleriyle getirilen rapor aynı seçimlerle CSV olarak indirilebilir.

![Hizmet filtresi ve CSV indirme düğmesi bulunan yönetici raporu](docs/screenshots/rapor-csv.png)

### Şifre değiştirme

Üç rol de mevcut şifresini doğrulayarak kendi şifresini değiştirebilir. Görseller 11 Aralık 2026 tarihindeki tarayıcı kontrolünde alınmıştır.

![Mevcut şifre, yeni şifre ve tekrar alanlarıyla şifre değiştirme ekranı](docs/screenshots/sifre-degistirme.png)

### Mobil görünüm

<img src="docs/screenshots/mobil.png" alt="PatiRota mobil pano" width="390" />

<img src="docs/screenshots/hekim-filtresi-mobil.png" alt="Mobil hekim listesinde hizmet filtresi ve sonuç sayısı" width="390" />

<img src="docs/screenshots/asi-takvimi-mobil.png" alt="Aşı takviminin mobil dönem filtresi" width="390" />

<img src="docs/screenshots/dogum-tarihi-kontrolu-mobil.png" alt="Hasta düzenleme formunda doğum tarihi uyarısı" width="390" />

<img src="docs/screenshots/rapor-mobil.png" alt="Mobil hizmet filtresi ve CSV indirme görünümü" width="390" />

<img src="docs/screenshots/saglik-ozeti-mobil.png" alt="Sağlık özetinin mobil görünümü" width="390" />

<img src="docs/screenshots/randevu-arama-mobil.png" alt="Randevu filtreleri ve sayfalamanın mobil görünümü" width="390" />

<img src="docs/screenshots/randevu-gecmisi-mobil.png" alt="İşlem zamanları ve randevu bilgileriyle mobil işlem geçmişi" width="390" />

<img src="docs/screenshots/sifre-degistirme-mobil.png" alt="Şifre değiştirme formunun mobil görünümü" width="390" />

### MCP istemcisinden gerçek araç çağrısı

MCP sunucusunda altı araç bulunur. `saglik_ozeti`, giriş yapılan Deniz hesabının Pamuk isimli hayvanına ait yetkili sağlık kayıtlarını döndürür. `randevu_olustur` yazma aracının başarı, çakışma ve başka kullanıcı verisine erişim davranışı HTTP/MCP testleriyle ayrıca doğrulanmıştır.

![MCP Inspector araç listesi ve başarılı aşı takvimi çağrısı](docs/screenshots/mcp-tools.png)

![MCP Inspector üzerinden başarılı sağlık özeti çağrısı](docs/screenshots/mcp-saglik-ozeti.png)

## Şartname eşleştirmesi

| Gereksinim | Uygulamadaki karşılığı |
| --- | --- |
| ASP.NET Core MVC / .NET 10 | Razor görünümleri ve MVC controller'ları |
| EF Core Code First / migration / LINQ | `ApplicationDbContext`, `Migrations`, `ClinicService` |
| Identity ve en az üç rol | Admin, Veteriner, Uye; kayıt ve giriş ekranları |
| Klinik saatleri ve hizmet süre/ücretleri | Klinik ayarları ve hizmet yönetimi |
| Hekim uzmanlığı, verdiği hizmet, müsaitlik | Hekim yönetimi ve haftalık çalışma aralıkları |
| Birden fazla evcil hayvan | Üyeye bağlı hayvan CRUD |
| Aşı geçmişi ve sonraki doz | Dönem filtreli aşı takvimi, yaklaşan ve tarihi geçmiş kayıtlar için ayrı pano listeleri |
| Tamamlanan muayene için not | Randevu tamamlama akışı |
| Süreyi içeren çakışma denetimi | Ortak servis + SQLite transaction |
| Randevu onay/red | Admin ve ilgili veteriner |
| Temel varlıklarda CRUD | Hizmet, hekim, hayvan, aşı ve randevu ekranları |
| İstemci/sunucu doğrulama | DataAnnotations, jQuery Validation ve servis kuralları |
| REST API / DTO / HTTP durumları | `/api` uçları ve `Contracts` |
| En az üç MCP aracı, en az biri yazma | `/mcp` altında altı araç; `randevu_olustur` veri yazar |
| MVC, REST, MCP aynı iş kuralları | Üçü de `ClinicService` çağırır |
| Yetkilendirilmiş MCP ve veri sahipliği | Bearer kimliği ve servis sorgu filtreleri |

### 7 Aralık 2026 uygunluk kontrolü

Paylaşılan 2026–2027 Güz proje şartnamesi, `7f75daf` sürümündeki kaynak kod ve mevcut test sonuçlarıyla karşılaştırıldı. İncelenen zorunlu teknik maddelerde eksik bulunmadı. Son otomatik çalıştırma **5 Aralık 2026 tarihinde 112/112 başarılıdır**; bu incelemede uygulama kodu değiştirilmedi ve testler yeniden çalıştırılmadı.

| Kontrol | Kod veya teslim kanıtı |
| --- | --- |
| .NET 10 MVC, EF Core, SQLite, Identity ve resmî MCP paketi | [Proje bağımlılıkları](src/PatiRota.Web/PatiRota.Web.csproj), [uygulama yapılandırması](src/PatiRota.Web/Program.cs) |
| Hizmet, hekim, hayvan, aşı ve randevu CRUD; Admin yönetimi | [MVC controller'ları](src/PatiRota.Web/Controllers/ClinicControllers.cs), [servis kuralları](src/PatiRota.Web/Services/ClinicService.cs) |
| İstemci ve sunucu doğrulaması | [Giriş modelleri](src/PatiRota.Web/Contracts/ClinicContracts.cs), [form doğrulama betikleri](src/PatiRota.Web/Views/Shared/_ValidationScriptsPartial.cshtml), [istemci kuralları](src/PatiRota.Web/wwwroot/js/site.js) |
| Üye kaydı, üç rol ve şartnamedeki Admin hesabı | [Hesap işlemleri](src/PatiRota.Web/Controllers/AccountController.cs), [başlangıç hesapları](src/PatiRota.Web/Data/SeedData.cs) |
| Sahiplik, hizmet süresi, müsaitlik, onay/red ve muayene notu | [İş kuralları testleri](tests/PatiRota.Tests/ClinicRulesTests.cs), [uygun saat testleri](tests/PatiRota.Tests/SlotAvailabilityTests.cs) |
| Gerçek ekranlarda REST kullanımı, LINQ filtreleri, DTO ve HTTP durumları | [API controller](src/PatiRota.Web/Controllers/ApiController.cs), [ekranların API çağrıları](src/PatiRota.Web/wwwroot/js/site.js), [HTTP testleri](tests/PatiRota.Tests/HttpIntegrationTests.cs) |
| En az üç MCP aracı, veri yazma, ortak servis ve yetkilendirme | [Altı MCP aracı](src/PatiRota.Web/Mcp/ClinicTools.cs), [Bearer korumalı MCP ucu](src/PatiRota.Web/Program.cs) |
| Rapor, öğrenci bilgileri, ER diyagramı, API örneği ve MCP istemci görselleri | Bu README ve Git'te bulunan 17 bağlantılı ekran görüntüsü |
| Herkese açık GitHub deposu | [WEB_PROGRAMLAMA](https://github.com/aknycL44/WEB_PROGRAMLAMA), 7 Aralık 2026 tarihinde `public` olarak doğrulandı |
| Üç satırlık teslim dosyası | [teslim.txt](teslim.txt): öğrenci numarası, ad soyad ve depo adresi |

Tek klinik kullanılması şartnamede kabul edilir; bu nedenle ayrıca Klinik oluşturma/silme ekranı gerekmez. Fotoğraf yükleme isteğe bağlıdır. İlişkili sağlık kayıtları olan bir varlığın silinmesinin engellenmesi, mevcut CRUD işlemlerinin veri bütünlüğü kuralıdır. `sau` ve `Pati123!` örnek hesap parolalarıdır; bağlantı dizesi parolası veya haricî API anahtarı değildir. Kullanıcı parolaları Identity tarafından hash olarak saklanır; yerel veritabanı ve gizli ayarlar Git dışındadır.

### Teslim kontrolleri

- **10 farklı gün koşulu** GitHub'a gönderilen commit'ler üzerinden kontrol edilir. Aynı gün yapılan birden fazla commit gün sayısını artırmaz. Aşağıdaki komutlar sadece GitHub'daki `main` dalına ulaşmış commit'leri sayar.
- İlk commit'te [README bulunuyor](https://github.com/aknycL44/WEB_PROGRAMLAMA/blob/3f9a994/README.md); açıklaması yalnızca ders projesi olduğunu söylüyor. Veteriner sistemi tanıtımı sonraki commit'lerde eklenmiştir. İlk açıklamanın ayrıntı düzeyi öğretim elemanının değerlendirmesine bağlıdır; Git geçmişi değiştirilmemiştir.
- `teslim.txt` hazırdır; SABİS'e yüklenmiş olduğu veya son teslim tarihi bu kod incelemesiyle doğrulanamaz. Son teslimden önce dosya ve GitHub bağlantısı SABİS üzerinde kontrol edilmelidir.
- Yüz yüze sunum, kodu açıklayabilme ve özgünlük değerlendirmesi otomatik testlerle doğrulanamaz. Şartnamedeki bu koşullar ayrıca yerine getirilmelidir.

PowerShell ile GitHub'daki commit sayısını ve Türkiye saatine göre farklı geliştirme günlerini kontrol etmek için aşağıdaki komutları depo kökünde çalıştırın.

```powershell
git fetch origin main
if ($LASTEXITCODE -ne 0) { throw "GitHub geçmişi alınamadı." }
$projectCommitDates = @(git log origin/main --format="%aI")
$projectDays = @($projectCommitDates | ForEach-Object {
    ([DateTimeOffset]::Parse($_)).ToOffset([TimeSpan]::FromHours(3)).ToString("yyyy-MM-dd")
} | Sort-Object -Unique)
[pscustomobject]@{
    CommitSayisi = $projectCommitDates.Count
    FarkliGun = $projectDays.Count
    KalanGun = [Math]::Max(0, 10 - $projectDays.Count)
}
$projectDays
```

## Teslim ve sunum

`teslim.txt` dosyası şartnamedeki üç satırlık SABİS biçimindedir. Rapor bu `README.md` dosyasıdır; ayrı bir rapor dosyası gerekmez.

GitHub değerlendirmesinde **en az 10 farklı güne yayılan gerçek geliştirme commit'leri** istenir. Bu koşul tek oturumda veya geçmiş tarihli commit oluşturarak karşılanamaz. Çalışmayı, düzeltmeleri ve öğrendiğiniz noktaları gerçek günlerinde commit edin. İki kişilik grup için şartnamedeki dengeli 20 commit koşulu ayrıca geçerlidir.

SABİS'teki son teslim tarihini kontrol edin; teslim sonrasında depoda değişiklik yapmayın. `teslim.txt` içindeki GitHub bağlantısını ve herkese açık depo erişimini ayrıca kontrol edin. Sunumda ortak servis katmanını, sahiplik filtresini, çakışma formülünü, transaction'ı, DTO kullanımını ve MCP aracının aynı iş kurallarını nasıl çağırdığını kod üzerinden açıklayın.
