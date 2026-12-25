# Project: EtsyMarketPlace — Teknik Özet & Aktif Sözleşmeler

> Bu belge, proje kökündeki güncel mimari bileşenleri, aktif kalite kapılarını ve sistem sözleşmelerini özetler.  
> Kapsamlı mimari el kitabı için [SYSTEM_ARCHITECTURE_AND_AGENT_HANDBOOK.md](SYSTEM_ARCHITECTURE_AND_AGENT_HANDBOOK.md), finansal parite kuralları için [docs/finans-motoru-ve-parite.md](docs/finans-motoru-ve-parite.md) dosyalarına bakın.

## Katmanlı Kod Yerleşimi

| Katman | Dizin | Açıklama |
| :--- | :--- | :--- |
| **Domain** | `src/EtsyMarketPlace.Domain` | Varlıklar, değer nesneleri, saf iş kuralları |
| **Application** | `src/EtsyMarketPlace.Application` | Use-case servisleri, MediatR CQRS handler'ları, FluentValidation, DIP portları |
| **Infrastructure** | `src/EtsyMarketPlace.Infrastructure` | PostgreSQL 16 (EF Core + `PostgresCircuitBreakerConnectionInterceptor`), SQLite yedekleri, Etsy v3 / AI / Kargo istemcileri |
| **API (Thin Controllers)** | `src/EtsyMarketPlace.Api` | REST (`/api/*` & `/api/v1/*`), MCP (`/mcp`), Güvenlik filtreleri, Rate Limiting, SPA barındırma |
| **Web Client** | `client/etsy-web` | Angular 18 Standalone, Signals, Transloco TR/EN i18n, Karma/Jasmine (`ChromeHeadlessCI`) |
| **Desktop Client** | `SimilarProductsWinForms.csproj` | .NET 8 WinForms — SkiaSharp EXIF/pHash, termal yazıcı (ZPL/PDF), `.etsyvault`, Model Lake |
| **Chrome Extension** | `tools/etsy-chrome-extension` | Manifest V3 (v2.7.0) — Etsy Copilot v2 VDS Köprüsü |
| **Testler** | `tests/EtsyMarketPlace.Application.Tests`<br>`tests/EtsyMarketPlace.Api.Tests` | 1.264+ uygulama birim testi, 134+ izole API entegrasyon testi (toplam 1.398+ .NET testi) + 165 Angular birim testi |

---

## Aktif Sistem Sözleşmeleri

### 1. Statik Dosya & SPA Önbellek Sözleşmesi
- `/index.html` ve SPA fallback yanıtları: `Cache-Control: no-cache, no-store, must-revalidate`, `Pragma: no-cache`, `Expires: 0`.
- Hash'lenmiş `*.js` ve `*.css` dosyaları: `Cache-Control: public, max-age=31536000, immutable`.
- Derlenmiş `src/EtsyMarketPlace.Api/wwwroot/` içeriği Git'te takip edilmez; CI/CD dağıtımı sırasında `client/etsy-web` `npm run build` çıktısından taze kopyalanır.

### 2. Multi-Tenant Güvenlik & Kimlik Doğrulama Sözleşmesi
- **Global Shop İzolasyonu:** `ShopAccessAuthorizationFilter` (`IOrderedFilter`, `Order = -3000`) + fail-closed `ShopAccessPolicy`.
- **CORS:** `CorsOriginPolicy` whitelist (wildcard `AllowAnyOrigin` yok).
- **Rate Limiting:** `.NET 8` yerleşik `Auth`, `AI` ve `Global` politikaları (`429 Too Many Requests` + `Retry-After`).
- **Oturum İptali:** ASP.NET Core Identity `SecurityStamp` doğrulaması; `logout` ve şifre sıfırlama anında mevcut JWT'leri geçersiz kılar.
- **Sıfır Hardcoded PII / IP:** Kaynak kodda gerçek müşteri adı/sipariş/tutar sabitleri ve cleartext HTTP IP fallback'leri bulundurulmaz.

### 3. Veritabanı Dayanıklılık & Test İzolasyon Sözleşmesi
- **Birincil Veritabanı:** PostgreSQL 16 (`EtsyMarketPlaceDbContext` + EF Core Migrations).
- **Dual-Mode Devre Kesici:** `PostgresAvailabilityCircuitBreaker` (15 sn soğuma, self-healing) + `PostgresCircuitBreakerConnectionInterceptor` — PostgreSQL erişilemediğinde SQLite yedeğine milisaniyede düşer.
- **Test İzolasyonu:** `ApiTestFactory`, `Database:SkipStartupMigration=true`, izole geçici SQLite dizini ve fail-fast bağlantı dizesiyle çalışır.

### 4. Finansal Veri & Parite Sözleşmesi
- Web finans KPI'ları yalnızca VDS sunucu finans motorundan (`EtsyLedgerFinancialEngine` / `EtsyLedgerReportService`) beslenir.
- Referans parite değerleri ve doğrulama kuralları [docs/finans-motoru-ve-parite.md](docs/finans-motoru-ve-parite.md) dosyasında tanımlıdır.

### 5. CI/CD Kalite Kapıları
- **PR Kapısı (`.github/workflows/ci.yml`):** Paralel `.NET 8` (NuGet açık denetimi + Release build + testler) ve `Angular 18` (`npm run i18n:check` + `npm run build` + `npm run test:ci`).
- **VDS Dağıtım (`.github/workflows/deploy-api-vds.yml`):** Test + Angular i18n/test/build + EF Core migration bundle + self-hosted VDS deploy.
- **VDS Release (`.github/workflows/vds_development_release.yml`):** Çözüm testleri + i18n + Angular build + standalone WinForms/API `dev-latest` yayını.
