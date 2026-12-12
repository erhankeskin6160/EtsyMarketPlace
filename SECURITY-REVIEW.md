# Güvenlik incelemesi ve düzeltmeler

## Kapsam ve sınırlar

Kaynak kodda kimlik doğrulama, varsayılan yönetici hesapları, yapılandırma sırları ve PostgreSQL veri göçü endpoint'i incelendi. İncelenen EF Core sorgularında doğrulanmış SQL injection bulgusu görülmedi. Canlı VDS'ye bağlantı/istismar denemesi yapılmadı; bu nedenle sunucu erişilebilirliği ve `pg_hba.conf` değişiklikleri bu çalışma kapsamında doğrulanmış değildir.

## Bulgular

| # | Severity | File | Lines | Vulnerability | Confidence |
|---|----------|------|-------|---------------|------------|
| 1 | 🔴 CRITICAL | `src/EtsyMarketPlace.Application/Auth/PasswordHasher.cs` | 19-35 (düzeltildi) | Düz metin parola eşleşmesi ve bilinen yönetici parola/hash değerleri için özel geri dönüş, gerçek PBKDF2 doğrulamasını atlayabiliyordu. | 10/10 |
| 2 | 🟠 HIGH | `src/EtsyMarketPlace.Infrastructure/Database/Postgres/PostgreSqlDataMigrator.cs` | 177-218 (düzeltildi) | Yönetici hesabı ortak sabit parola ile oluşturuluyor ve mevcut `admin` hesabı otomatik olarak yönetici rolüne yükseltilebiliyordu. | 10/10 |
| 3 | 🟠 HIGH | `src/EtsyMarketPlace.Api/appsettings.json`; `src/EtsyMarketPlace.Infrastructure/Database/Postgres/PostgreSqlConnectionStringNormalizer.cs`; `.github/workflows/deploy-api-vds.yml` | `ConnectionStrings:PostgreSql`; 12-14; migration bundle adımı (düzeltildi) | PostgreSQL parolası sürüm kontrollü yapılandırmada ve fallback bağlantı dizesinde bulunuyor, EF migration bundle'a da komut satırı argümanı olarak aktarılıyordu. | 10/10 |
| 4 | 🟠 HIGH | `src/EtsyMarketPlace.Api/Program.cs`; `deploy/Doldur_Tum_Tablolari.ps1`; `.github/workflows/deploy-api-vds.yml` | 511-514; script 5-18; workflow 98-142 (düzeltildi) | PostgreSQL göç endpoint'i anonim erişime açıktı; çağıran betik ve CI workflow'da tekrar kullanılabilir API anahtarı sabitti ve CI endpoint çağrısı anahtar göndermiyordu. | 10/10 |
| 5 | 🟠 HIGH | `src/EtsyMarketPlace.Api/appsettings.json`; `tools/etsy-chrome-extension/src/{popup/popup.html,popup/popup.js,shared/contracts.js}`; `src/EtsyMarketPlace.Api/wwwroot` | `Security:ApiKey`; `Security:Swagger:Password`; popup 125, 476-492; `DEFAULT_SETTINGS` 12-19; eski generated bundle (düzeltildi) | API/Swagger sırları kaynak yapılandırmada, tarayıcı eklentisinin varsayılanında ve API'nin statik JavaScript bundle'ında bulunuyordu. | 10/10 |
| 6 | 🟡 MEDIUM | `src/EtsyMarketPlace.Infrastructure/Database/Migrations/EtsyFinance/Migration004_SeedDefaultAdminUser.cs`; `client/etsy-web/src/app/features/auth/login.component.ts`; `client/etsy-web/public/i18n/{tr,en}.json` | Migration 5-15; login form 46-49, 207-211; translations 123 (düzeltildi) | Yeni SQLite kurulumları varsayılan yönetici hesabı oluşturuyor, ayrıca giriş ekranı ortak yönetici kimlik bilgisini açıklayıp otomatik dolduruyordu. Mevcut yerel hesaplar kendiliğinden değişmez. | 10/10 |
| 7 | 🔴 CRITICAL | VDS PostgreSQL `pg_hba.conf`; `deploy/ensure_postgres_pg_hba.ps1` | Genel `host all all 0.0.0.0/0 trust` ve `scram-sha-256` satırları; otomatik düzeltme 79-103 | Paylaşılan yapılandırmada tüm IPv4 adresleri için genel `trust` ve parola isteyen genel `scram-sha-256` kuralları vardı. `trust` parolasız erişim sağlar; `scram` ise başka IP'lerden geçerli DB kimlik bilgisi olan rollere izin verir. Dağıtım betiği genel all/all IPv4/IPv6 allow kurallarını `reject` yapar; canlı dosya henüz bu çalışma içinde çalıştırılmadı. | 9/10 |

## Uygulanan düzeltmeler

- Parola doğrulaması artık yalnızca PBKDF2 hash + salt üzerinden, sabit zamanlı karşılaştırmayla yapılır; düz metin ve özel yönetici geri dönüşleri kaldırıldı.
- Yeni PostgreSQL `admin` hesabı yalnızca `Database:BootstrapAdminPassword` gizli yapılandırmasından oluşturulur. Mevcut `admin` kullanıcılarına otomatik rol yükseltmesi yapılmaz.
- SQLite migration'ı yeni kurulumlarda ortak varsayılan yönetici hesabı üretmez.
- Giriş ekranından ortak yönetici kimlik bilgisini gösteren ve dolduran buton kaldırıldı.
- VDS dağıtım betiği genel IPv4/IPv6 all/all allow kurallarını daha önceki özel IP izinlerini koruyarak `reject` yapar; HBA/service bulunamaz veya servis yeniden başlatılamazsa dağıtım hata verir.
- `/api/system/migrate-postgres` artık `Admin` veya `SuperAdmin` kimlik doğrulaması ister.
- PostgreSQL parola, API anahtarı ve Swagger parolası sürüm kontrollü `appsettings.json` içinden çıkarıldı; dağıtım betikleri anahtarı `ETSYMARKETPLACE_API_KEY` ortam değişkeninden alır ve yoksa hata verir. Chrome eklentisinde sabit anahtar varsayılanı kaldırıldı, giriş alanı maskelendi ve boş anahtarla kayıt engellendi. API statik web bundle'ı yeniden üretildi; önceki hassas bundle kaldırıldı ve dağıtım betiği sunucudaki eski hashed asset'leri temizler.
- PostgreSQL fallback bağlantı dizesinden parola kaldırıldı.
- EF migration bundle bağlantı dizesi artık geçici process environment variable ile verilir, komut satırı argümanlarına yazılmaz. CI göç çağrısı API anahtarıyla kimlik doğrular ve başarısız olursa pipeline'ı durdurur.

## Dağıtım ve kalan işlemler

Kod değişiklikleri VDS üzerindeki mevcut sırları otomatik döndürmez. Dağıtımdan önce:

1. Yeni VDS dağıtımı `ensure_postgres_pg_hba.ps1` ile genel `host all all .../0` IPv4/IPv6 izinlerini `reject` yapar, özel IP izinlerini korur ve PostgreSQL'i yeniden başlatır. Dağıtım sonrasında aktif `pg_hba.conf` dosyasını ve firewall'da 5432'nin yalnızca gerekli IP'lerden açık olduğunu doğrulayın. Bu çalışma canlı VDS dosyasını doğrudan değiştirmediği için düzeltme henüz VDS'de etkin değildir.
2. Daha önce kaynakta bulunan PostgreSQL parolasını, API anahtarını ve Swagger kimlik bilgisini döndürün. Önceden oluşturulmuş uygulama `admin` hesabının parolasını da değiştirin. Bu değerler Git geçmişinde kalmış olabilir; mevcut dosyadan kaldırmak geçmişi temizlemez.
3. GitHub `production` environment'ına `ETSYMARKETPLACE_API_KEY` secret'ını ekleyin; bu secret olmadan deploy bilinçli olarak başarısız olur. VDS uygulamasına `ConnectionStrings__PostgreSql` ve `Security__ApiKey` değerlerini secret store/servis ortamı üzerinden verin. Dağıtım betiği API anahtarını hedef sunucudaki `appsettings.Production.json` dosyasına yazıyorsa bu dosyanın NTFS izinlerini yalnızca servis hesabı ve yöneticilerle sınırlandırın. `Database__BootstrapAdminPassword` yalnızca henüz `admin` hesabı yoksa güçlü, benzersiz bir başlangıç parolası için gereklidir; ilk kurulumdan sonra bu değişkeni kaldırın.
4. Göç betiğini çalıştırırken aynı API anahtarını `ETSYMARKETPLACE_API_KEY` ortam değişkeniyle sağlayın.
5. Mevcut SQLite veritabanlarında eski migration'ın oluşturduğu `admin` hesabı varsa parolasını döndürün veya hesabı devre dışı bırakın; bu kod değişikliği mevcut kayıtları geriye dönük değiştirmez.

Canlı VDS bağlantısı, firewall ve `pg_hba.conf` durumu bu kod çalışması içinde test edilmedi. SQL injection için de canlı payload/istismar testi yapılmadı; sonuç yalnızca incelenen kod yolları için statik incelemedir.
