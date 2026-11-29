# FieldOps

Şehir altyapı arızaları için otomatik ekip atama sistemi.
**Teknolojiler:** C# / .NET 10 · ASP.NET Core (API + Razor Pages) · PostgreSQL + PostGIS · EF Core · JWT · xUnit · Docker · GitHub Actions

---

## 1. Ay: Yapılanlar

**Ay sonu hedefi:** Bildirim oluşturulup iş olarak izlenebiliyor.
**Durum:** Vatandaş arıza bildirir, sistem bunu bir **iş** olarak kaydeder, vatandaş takip kodu ile durumu izler, operatör işi panelden görür.

### Plandaki işler ve durumları

| Planlanan iş                      | Ne yapıldı                                                                                    | Kodda nerede                      |
| --------------------------------- | --------------------------------------------------------------------------------------------- | --------------------------------- |
| Veri modeli ve veritabanı         | 5 tablo, PostGIS konum alanı, 3 migration, örnek veri                                         | `Domain/`, `Data/`, `Migrations/` |
| Arıza bildirimi                   | Bildirim oluşturma + takip koduyla sorgulama (API ve sayfa)                                   | `Reports/`, `Tracking/`           |
| İş kaydı ve durum yönetimi        | Her bildirim bir iş olur; durum geçiş kuralları, durum geçmişi, eşzamanlı değişiklik koruması | `Domain/Job*.cs`, `Jobs/`         |
| Temel rol bazlı giriş             | JWT ile API girişi, çerez ile panel girişi, 3 rol, yönetici kullanıcı oluşturma               | `Auth/`, `Users/`                 |
| Vatandaş bildirim ve takip ekranı | Haritadan konum seçerek bildirim formu, takip sayfası                                         | `Pages/Report`, `Pages/Track`     |
| Ek: Operatör paneli               | İş listesi, duruma göre filtre, iş iptali                                                     | `Pages/Operator`                  |

### Akış: Bir bildirim nasıl iş olur?

1. Vatandaş **Arıza bildir** sayfasında arıza türünü seçer, haritaya tıklayarak konumu işaretler ve açıklama yazar.
2. Sistem girilen bilgileri doğrular ve bildirimi **iş** olarak kaydeder. İşin durumu `Queued` (Kuyrukta) olur. Aciliyet, arıza türünün varsayılan aciliyetinden alınır.
3. İlk durum kaydı **durum geçmişine** yazılır.
4. Vatandaşa **12 karakterlik takip kodu** verilir.
5. Vatandaş **Bildirim takibi** sayfasına kodu girer ve işin güncel durumunu ile geçmişini görür.
6. Operatör giriş yapar, **Operatör paneli**nde işleri aciliyete göre sıralı görür, duruma göre filtreler, gerekirse işi iptal eder. İptal de durum geçmişine yazılır.

### Veri modeli

PostgreSQL + PostGIS üzerinde 5 tablo vardır. İlişkiler: `fault_types.required_skill_id → skills`, `jobs.fault_type_id → fault_types`, `job_status_histories.job_id → jobs`.

**`skills` (Beceri):** ekiplerin sahip olabileceği uzmanlık alanı.

| Alan | Açıklama |
|---|---|
| `id` | Birincil anahtar |
| `name` | Benzersiz. Örnek veri: Gas, Plumbing, Electrical, RoadWork |

**`fault_types` (Arıza türü):** hangi arıza için hangi beceri gerekir.

| Alan | Açıklama |
|---|---|
| `id`, `name` | Birincil anahtar, benzersiz ad |
| `required_skill_id` | Arızayı çözmek için gereken beceri (`skills`) |
| `estimated_duration_minutes` | Tahmini süre (dakika) |
| `default_urgency` | Varsayılan aciliyet |

Örnek veri (migration ile yüklenir):

| Arıza türü | Gereken beceri | Süre | Aciliyet |
|---|---|---|---|
| Gas leak (Doğalgaz kaçağı) | Gas | 90 dk | Critical |
| Burst water pipe (Su borusu patlağı) | Plumbing | 120 dk | High |
| Power outage (Elektrik kesintisi) | Electrical | 90 dk | High |
| Pothole (Yol çukuru) | RoadWork | 60 dk | Medium |
| Street light failure (Sokak lambası arızası) | Electrical | 30 dk | Low |

**`jobs` (İş):** her bildirim bir iştir. Her iş için bir beceri gerekir.

| Alan | Açıklama |
|---|---|
| `id` | Birincil anahtar |
| `fault_type_id` | Arıza türü |
| `location` | Konum: `geography(point, 4326)`, yani PostGIS nokta (GPS koordinatı) |
| `description` | Açıklama, en fazla 2000 karakter |
| `initial_urgency` / `urgency` | İlk aciliyet / güncel aciliyet. Ay 2'de aciliyet zamanla artırılacağı için ikisi ayrı tutuldu |
| `status` | İş durumu (metin olarak saklanır) |
| `tracking_code` | Takip kodu, benzersiz |
| `created_at` | Oluşturulma zamanı |
| `version` | Eşzamanlılık sürümü (aşağıya bakın) |

**`job_status_histories` (Durum geçmişi):** işin geçtiği her durum bir satır olarak saklanır.

| Alan | Açıklama |
|---|---|
| `job_id` | Hangi iş |
| `old_status` / `new_status` | Önceki durum (ilk kayıtta boş) / yeni durum |
| `changed_at` | Değişiklik zamanı |

**`users` (Kullanıcı):**

| Alan | Açıklama |
|---|---|
| `user_name` | Benzersiz, küçük harfe çevrilerek saklanır |
| `password_hash` | Şifre düz metin değil, hash olarak saklanır |
| `role` | `Team`, `Operator` veya `Admin` |
| `is_active` | Pasif kullanıcı giriş yapamaz |
| `created_at` | Oluşturulma zamanı |

**Önemli tasarım kararları**
- **Konum PostGIS ile saklanır.** Ay 2-4'te "en yakın ekip" ve mesafe hesapları doğrudan veritabanında yapılabilecek.
- **Durumlar metin olarak saklanır** (`Queued`, `OnRoute` gibi). Veritabanına bakınca okunabilir.
- **Eşzamanlılık koruması:** `jobs.version` alanı (PostgreSQL `xmin`) sayesinde iki kişi aynı işi aynı anda değiştirirse ikincisi hata alır ve veri sessizce ezilmez. Bu, Ay 3'teki çift atama korumasının temelidir.
- **Durum geçmişi silinmez**, her değişiklik yeni satır olarak eklenir.

### İş durumları ve geçiş kuralları

Durum geçişleri kodda tek yerde (`JobStatusTransitions`) tanımlıdır. İzin verilmeyen geçiş yapılamaz.

```mermaid
stateDiagram-v2
    [*] --> Queued
    Queued --> Offered
    Offered --> OnRoute
    OnRoute --> OnSite
    OnSite --> Completed
    Offered --> Queued
    OnRoute --> Queued
    OnSite --> Queued
    Queued --> Cancelled
    Offered --> Cancelled
    OnRoute --> Cancelled
    OnSite --> Cancelled
    Completed --> [*]
    Cancelled --> [*]
```

| Durum | Anlamı |
|---|---|
| `Queued` | Kuyrukta, ekip bekliyor |
| `Offered` | Ekibe teklif edildi |
| `OnRoute` | Ekip yolda |
| `OnSite` | Ekip sahada |
| `Completed` | Tamamlandı |
| `Cancelled` | İptal edildi |


### İş Durumu Geçişleri

| Durum Geçişi | İşlemi Gerçekleştiren | Açıklama |
| ------------ | -------------------- | -------- |
| Kuyrukta → Teklifte | Atama motoru (sistem) | İşin bir ekibe teklif edilmesi |
| Teklifte → Yolda | Ekip | Ekibin işi kabul etmesi |
| Yolda → İşte | Ekip | Ekibin arıza konumuna ulaşması |
| İşte → Tamamlandı | Ekip | İşin tamamlanması |
| Herhangi bir durum → İptal | Operatör | İşin operatör tarafından iptal edilmesi |
| Teklifte / Yolda / İşte → Kuyrukta | Sistem veya ekip | Teklifin reddedilmesi, süre aşımı veya ekibin işi bırakması |



Ay 1'de **operatör yalnızca işi iptal edebilir**. Teklif, ekip durumları ve tamamlama akışı Ay 3'te eklenecek. Geçiş kuralları şimdiden hazır ve test edildi.

### Roller

| Rol | Yetki (Ay 1) |
|---|---|
| Vatandaş (giriş yok) | Bildirim oluşturur, takip koduyla durumu görür |
| `Operator` | Panele girer, işleri listeler, işi iptal eder |
| `Admin` | Operatör yetkileri + yeni kullanıcı oluşturur |
| `Team` | Rol tanımlı, ekip ekranları Ay 3'te |

### Ekranlar ve API

**Sayfalar:** `/` ana sayfa · `/Report` arıza bildir · `/Track` bildirim takibi · `/Login` operatör girişi · `/Operator` operatör paneli

**API uçları:**

| Uç | Yetki | Görevi |
|---|---|---|
| `POST /api/reports` | Herkese açık | Bildirim oluşturur, takip kodu döner |
| `GET /api/reports/{takipKodu}` | Herkese açık | Durum ve geçmişi döner |
| `POST /api/auth/login` | Herkese açık | JWT döner |
| `GET /api/auth/me` | Giriş yapmış | Kullanıcı adı ve rol |
| `POST /api/users` | Admin | Kullanıcı oluşturur |
| `GET /api/operator/jobs?status=&limit=` | Operator, Admin | İş listesi (aciliyet, sonra eski olan önce) |
| `PATCH /api/operator/jobs/{id}/status` | Operator, Admin | Durum değiştirir (Ay 1'de yalnızca `Cancelled`) |

**Güvenlik ve doğrulama**
- Şifreler hash'lenir. Kullanıcı yoksa da şifre kontrolü yapılır (kullanıcı adı tahmin saldırısını zorlaştırır).
- JWT anahtarı kodda değil, kullanıcı gizli anahtarlarında (user secrets) tutulur. En az 32 bayt değilse uygulama açılmaz.
- Bildirim alanları (arıza türü, koordinat aralığı, açıklama uzunluğu) sunucuda doğrulanır.
- Takip kodu 12 karakterdir, karışan harfler (I, L, O, U) kullanılmaz. Kod çakışırsa sistem 3 kereye kadar yeni kod üretir.

### Test ve otomasyon

- **Ay 1 sonunda 125 test metodu** (güncel sayı için 2. Ay bölümüne bakın) (xUnit): durum geçişleri, takip kodu, doğrulama, giriş/JWT, kullanıcı yönetimi, operatör uçları, sayfalar.
- **Gerçek veritabanı testleri:** Testcontainers ile PostGIS container'ı ayağa kalkar, migration'lar çalışır; konum kaydı, örnek veri ve eşzamanlılık çakışması gerçek PostgreSQL üzerinde test edilir.
- **CI:** Her push ve pull request'te GitHub Actions projeyi derler ve testleri çalıştırır (`.github/workflows/ci.yml`).

### Ekran görüntüleri

**1. Arıza bildirim formu** (arıza türü seçimi, haritadan konum)
![Arıza formu](docs/ay1/01-ariza-formu.png)

**2. Bildirim alındı, takip kodu verildi**
![Takip kodu](docs/ay1/02-takip-kodu.png)

**3. Takip kodu ile durum sorgulama**
![Bildirim takibi](docs/ay1/03-bildirim-takibi.png)

**4. Operatör girişi**
![Operatör girişi](docs/ay1/04-operator-girisi.png)

**5. Operatör paneli: kuyruktaki işler aciliyete göre sıralı, "İptal et" düğmesiyle**
![Operatör iş listesi](docs/ay1/05-operator-is-listesi.png)

**6. Duruma göre filtre (iptal edilen işler)**
![İptal filtresi](docs/ay1/06-iptal-filtresi.png)

---

## 2. Ay: Yapılanlar

**Ay sonu hedefi:** Bir iş için gerekçeli ekip seçimi çalışıyor.
**Durum:** Operatör, kuyruktaki bir iş için **"Ekip öner"**e basar. Sistem uygun olmayan ekipleri eler (nedeniyle birlikte), kalanları dört ölçüte göre puanlar, sıralar ve tüm gerekçeyi karar kaydı olarak saklar. Bu ay **ekip atanmaz ve teklif gönderilmez**; atama, teklif, kabul ve ret akışı 3. Ay'dadır.

### Plandaki işler ve durumları

| Planlanan iş | Ne yapıldı | Kodda nerede |
| --- | --- | --- |
| Ekip ve vardiya verisi | Ekip, beceri (seviye 1-3) ve vardiya tabloları; ekip durum geçiş kuralları; 24 demo ekip; ekiplerin haritada ve tabloda görüldüğü operatör sayfası | `Domain/Team*.cs`, `Domain/Shift.cs`, `Teams/`, `Pages/Teams` |
| Eleme kuralları | 7 kural, sırayla bakılır, ilk uymayan kural elenme nedenidir | `Assignment/TeamEliminator.cs` |
| Puanlama fonksiyonu | 4 not + ağırlıklı toplam + sıralama (eşitlik kuralıyla) | `Assignment/TeamScorer.cs`, `CriterionScores.cs` |
| Karar gerekçesi kaydı | Her öneri veritabanına yazılır: işin aciliyeti, ağırlık seti, her ekibin notları ya da elenme nedeni | `Domain/AssignmentDecision*.cs`, `Assignment/TeamRecommendationService.cs` |
| Dinamik önceliklendirme | Kuyrukta bekleyen işin aciliyeti her 30 dakikada bir basamak yükselir (en fazla Yüksek) | `Assignment/UrgencyEscalator.cs` |
| Ek: Operatör ekranları | Kuyruktaki işte "Ekip öner" düğmesi, öneri ve karar sayfası, ekip listesi | `Pages/Operator`, `Pages/Recommendation`, `Pages/Teams` |

### Akış: Bir iş için ekip nasıl önerilir?

1. Operatör panelinde `Kuyrukta` durumundaki bir işin yanındaki **Ekip öner**e basar.
2. Sistem işi ve ekipleri veritabanından okur. İşin **güncel aciliyeti**, bekleme süresine göre hesaplanır (veritabanındaki aciliyet değişmez).
3. **Eleme:** Her ekip için 7 kurala sırayla bakılır. İlk uymayan kural, ekibin elenme nedenidir.
4. **Puanlama:** Elemeden geçen ekiplere dört not (Mesafe, İş yükü, Beceri, Geçmiş cevap) ve toplam puan verilir, ekipler sıralanır.
5. **Karar kaydı:** Aday ve elenen bütün ekipler, notları ve nedenleriyle tek işlemde veritabanına yazılır.
6. Operatör öneri sayfasında adayları, 4 notu, toplam puanı ve elenen ekiplerin nedenlerini görür. İş kuyrukta kalır.

Her çağrı yeni bir karar kaydı yazar (bir iş birden çok kez değerlendirilebilir, geçmiş korunur). Aday kalmasa da karar yazılır: "kimse aday değil, şu nedenlerle" bilgisi de gerekçenin parçasıdır.

### Eleme kuralları (sırayla)

| # | Kural | Elenme nedeni |
|---|---|---|
| 1 | İşin istediği beceriye sahip mi? | `MissingSkill` |
| 2 | Şu an vardiyada mı? | `NotOnShift` |
| 3 | Durumu `Idle` (boşta) mı? | `NotIdle` |
| 4 | Konum bilgisi 60 saniyeden yeni mi? | `StaleLocation` |
| 5 | Mesafe sınırı içinde mi? (Yüksek 12 km, Orta 8 km, Düşük 4 km; Kritik'te sınır yok) | `TooFar` |
| 6 | Bu işi daha önce reddetmemiş mi? | `RejectedThisJob` |
| 7 | Cevapsızlık nedeniyle bekletmede değil mi? | `CoolingDown` |

Mesafe sınırları şehir genişliğinin (20 km) yüzdesidir (%60, %40, %20). 6. ve 7. kuralın verisi (ret kaydı, bekletme) 3. Ay'da teklif akışıyla dolacak; kurallar hazır ve birim testleriyle doğrulanmıştır.

### Puanlama

**Toplam puan = (w1·Mesafe + w2·İşYükü + w3·Beceri + w4·GeçmişCevap) / 100.** Her not 0-100 arasındadır.

| Not | Hesap |
| --- | --- |
| Mesafe | `100 × max(0, 1 − d / D)`. d: ekibin işe uzaklığı (PostGIS, km). D: Yüksek/Orta/Düşük'te o seviyenin mesafe sınırı; Kritik'te şehrin köşegeni (25 km) |
| İş yükü | `100 × max(0, 1 − T / K)`. T: ekibin bu vardiyada üstlendiği işlerin tahmini süresi (dk). K: vardiya süresinin %75'i |
| Beceri | `100 × seviye / 3` (Uzman 100, Orta 66,7, Temel 33,3) |
| Geçmiş cevap | Son 10 tekliften kabul oranı; 5'ten az teklif almış ekibe 100 |

İki ağırlık seti vardır, işin aciliyetine göre seçilir:

| Set | Mesafe | İş yükü | Beceri | Geçmiş cevap |
| --- | --- | --- | --- | --- |
| Acil (Kritik, Yüksek) | 60 | 5 | 10 | 25 |
| Normal (Orta, Düşük) | 35 | 40 | 15 | 10 |

Eşitlikte sırayla daha yakın olan, daha az çalışmış olan, küçük numaralı ekip öne geçer. Rastgelelik yoktur: aynı girdi aynı sonucu verir. Ağırlıklar, mesafe yüzdeleri ve süreler `appsettings.json` içindeki `Assignment` bölümündedir; başlangıç değerleridir ve 5. Ay'da deneylerle ayarlanacaktır.

### Dinamik önceliklendirme

Kuyrukta bekleyen işin aciliyeti her 30 dakikada bir basamak yükselir, en fazla **Yüksek**'e çıkar. Kritik yalnızca arıza türünden gelir; beklemiş bir sokak lambası gaz kaçağıyla aynı seviyeye çıkmaz. Böylece düşük öncelikli iş yoğun günde sonsuza kadar beklemez. Güncel aciliyet her zaman **başlangıç aciliyetinden** hesaplanır (`jobs.initial_urgency`), bu yüzden aynı girdi aynı sonucu verir.

### Veri modeli (1. Ay'a eklenenler)

Eleme ve puanlamada kullanılan ekip tabloları: `teams` (konum `geography(point,4326)`, durum, konum zamanı, bekletme bitişi), `team_skills` (ekip + beceri + seviye 1-3), `shifts` (ekip + başlangıç/bitiş; her gün için ayrı satır).

Karar kaydı iki tablodadır:
- `assignment_decisions`: hangi iş, hangi aciliyetle, hangi ağırlık setiyle, ne zaman.
- `assignment_decision_candidates`: karardaki her ekip için bir satır. Ya elenme nedeni (`elimination_reason`) ya da dört not, toplam puan ve sıra (`rank`) doludur. Sıra 1 olan ekip seçilen ekiptir.

`jobs` tablosuna `assigned_team_id` ve `assigned_at` alanları eklendi (3. Ay'da dolacak; iş yükü hesabı bunları okur).

**Önemli tasarım kararları**
- **Eleme ve puanlama saf fonksiyonlardır:** veritabanına, saate ve rastgeleliğe bakmazlar; "şimdi" ve ayarlar dışarıdan verilir. Test etmesi ve deneylerde tekrarlaması kolaydır.
- **Karar gerekçesi silinmez:** her öneri yeni kayıttır; kayıtta "bu ekip neden seçildi, diğerleri neden elendi" sorusunun cevabı vardır.
- **Tek ekip tek satır:** bir kararda aynı ekip iki kez bulunamaz (benzersiz indeks); bir satır ya elenmiştir ya adaydır (CHECK kısıtı).
- **Ayarlar kodda değil `appsettings.json`'da**, başlangıç değerleri olarak.

### Demo ekipleri

Geliştirme ortamında (`Seed:DemoTeams: true`) uygulama ilk açılışta **24 ekip** oluşturur: her arıza türü için 6 ekip (Gas, Plumbing, Electrical, RoadWork), 3'ü gündüz (08:00-20:00), 3'ü gece (20:00-08:00) vardiyasında; farklı beceri seviyeleri, şehre dağılmış konumlar, 4 ekipte ikinci beceri, 1 ekip `Offline`. Vardiyalar ilk açılıştan itibaren 45 günlüktür. Veriler sentetiktir.

Ekip konumu 60 saniyeden eskiyse ekip elenir. Gerçek konum gönderimi 3. Ay'da gelecek; o zamana kadar **Ekipler** sayfasındaki geçici **"Konumları yenile (demo)"** düğmesi (yalnızca demo modunda görünür) konum zamanını günceller.

### Ekranlar

**Sayfalar:** `/Teams` ekipler (harita, durum, vardiya, konum yaşı) · `/Operator` operatör paneli (artık "Ekip öner" düğmesiyle) · `/Recommendation` öneri ve karar sayfası (iş, aciliyet, adaylar, elenenler, harita)

### Sınırlılıklar (bilinçli)

- Bu ay **atama yoktur**; öneri üretilir, ekip atanmaz. Teklif, kabul, ret, zaman aşımı ve çift atama koruması 3. Ay'dadır.
- **İş yükü** ve **geçmiş cevap** notlarının hesabı hazır ve testlidir; ancak işlere ekip atanmadığı ve teklif kaydı olmadığı için canlı demoda herkes için aynı değeri (100) alır. Gerçek değerler 3. Ay'da oluşacak, etkileri 4-5. Ay'daki simülasyon deneyleriyle ölçülecek.
- **Mesafe kuşuçuşudur;** yol ağı, trafik ve engeller yoktur.
- **Veri sentetiktir;** hizmet alanı gerçek şehir sınırı değil varsayılan bir dikdörtgendir (Eskişehir çevresi).
- Ağırlıklar ve sınırlar **başlangıç değerleridir**, deneyle ayarlanacaktır.

### Test ve otomasyon

- **690 test** (xUnit; 2. Ay'da eklenenler dahil): durum geçişleri, eleme kuralları, puanlama formülleri, eşitlik kuralı, aciliyet yükselmesi, karar kaydı, öneri servisi, operatör sayfaları.
- **Gerçek veritabanı testleri:** Testcontainers ile PostGIS ayağa kalkar; 24 demo ekiple uçtan uca senaryolar çalışır (ör. sokak lambası merkezde tek aday; gaz kaçağında sınır yok; aday olmayan saat; ekip durumunun değişmediği; elle hesaplanmış iş yükü notu 44,44).
- Saat, testlerde sahte saatle (`FakeClock`) verilir; sonuçlar tekrarlanabilirdir.
- **CI:** Her push ve pull request'te GitHub Actions derler ve testleri çalıştırır.

### Ekran görüntüleri

**1. Ekipler sayfası: 24 ekip haritada ve tabloda**
![Ekipler](docs/ay2/01-ekipler.png)

**2. Konum yaşı ve "Eski" uyarısı, demo yenileme düğmesi**
![Konum yaşı](docs/ay2/02-konum-yasi.png)

**3. Operatör panelinde kuyruktaki işte "Ekip öner" düğmesi**
![Ekip öner](docs/ay2/03-ekip-oner-dugmesi.png)

**4. Öneri sayfası: adaylar, dört not, toplam puan, sıra**
![Adaylar](docs/ay2/04-oneri-adaylar.png)

**5. Elenen ekipler ve nedenleri**
![Elenenler](docs/ay2/05-elenenler.png)

**6. Bekleyen işin aciliyetinin yükselmesi ve açıklaması**
![Aciliyet yükselmesi](docs/ay2/06-aciliyet-yukselmesi.png)

**7. Kritik iş (gaz kaçağı): mesafe sınırı yok, daha çok aday**
![Kritik iş](docs/ay2/07-kritik-is.png)

---

## Kurulum ve Çalıştırma

Gereksinimler: .NET 10 SDK, Docker.

```bash
cp .env.example .env                       # POSTGRES_PASSWORD değerini değiştirin
docker compose up -d                       # PostGIS veritabanı (localhost:5433)

cd src/FieldOps.Api
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5433;Database=fieldops;Username=fieldops;Password=<.env'deki şifre>"
dotnet user-secrets set "Jwt:Key" "<en az 32 karakterlik rastgele metin>"
dotnet user-secrets set "Seed:AdminUsername" "admin"
dotnet user-secrets set "Seed:AdminPassword" "<şifre>"

dotnet tool restore && dotnet ef database update   # tabloları oluşturur
dotnet run                                         # http://localhost:5197
```

Geliştirme ortamında (`appsettings.Development.json` içinde `Seed:DemoTeams: true`) uygulama ilk açılışta 24 demo ekibi oluşturur; bu ayar kapalıysa ekip oluşturulmaz.

Testler (Docker açık olmalı): `dotnet test`

---

## 2-6. Ay Planı

| Ay | Yapılacak çalışma | Ay sonunda beklenen çıktı |
|---|---|---|
| 1 | Veri modeli ve veritabanı; arıza bildirimi, iş kaydı ve durum yönetimi; temel rol bazlı giriş; vatandaş bildirim ve takip ekranı | Bildirim oluşturulup iş olarak izlenebiliyor  |
| 2 | Ekip ve vardiya verisi; eleme kuralları; puanlama fonksiyonu ve karar gerekçesi kaydı; dinamik önceliklendirme | Bir iş için gerekçeli ekip seçimi çalışıyor (tamamlandı) |
| 3 | Bekleme kuyruğu; teklif, kabul, ret, zaman aşımı ve tamamlama akışı; eşzamanlılık koruması; ekip ve operatör ekranları | Uçtan uca atama ve çift atama koruması hazır (1. öncelik tamam) |
| 4 | Simülatör ve senaryolar; ölçüm altyapısı; en yakın ekip yöntemi; ilk deneme koşuları; eşzamanlılık testleri | Senaryolar çalışıyor, ilk karşılaştırma sonuçları var |
| 5 | Tam deney koşuları (5 tekrar); ağırlık ayarı; performans testleri; tablo ve grafiklerin hazırlanması | Tüm deney sonuçları ve grafikler hazır |
| 6 | Sonuçların değerlendirilmesi ve tartışma; hata düzeltme; rapor yazımı ve sunum hazırlığı. Zaman kalırsa 3. öncelikten bir özellik | Rapor, sunum ve tekrar üretilebilir deney paketi (2. öncelik tamam) |

