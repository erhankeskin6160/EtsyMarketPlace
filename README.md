# EtsyMarketPlace

Etsy satıcıları için geliştirilmiş; **ASP.NET Core 8 Clean Architecture API**, **PostgreSQL 16**, **Angular 18 Web Kokpiti**, **Windows Forms (.NET 8) Masaüstü Uygulaması** ve **Chrome Manifest V3 Eklentisi (Copilot v2)** bileşenlerinden oluşan hibrit pazar araştırması, yapay zeka destekli listeleme, kargo ve gerçek finans/muhasebe ekosistemidir.

> **Yapay Zeka Ajanları ve Geliştiriciler İçin Zorunlu Başlangıç:** Kod değişikliğinden önce [SYSTEM_ARCHITECTURE_AND_AGENT_HANDBOOK.md](SYSTEM_ARCHITECTURE_AND_AGENT_HANDBOOK.md) ve finansal kodlar için [docs/finans-motoru-ve-parite.md](docs/finans-motoru-ve-parite.md) belgelerini okuyun.

---

## Sistem Mimarisi (Hibrit Ekosistem)

| Katman / Bileşen | Teknoloji & Konum | Sorumluluk |
| :--- | :--- | :--- |
| **Domain & Application** | `src/EtsyMarketPlace.Domain`<br>`src/EtsyMarketPlace.Application` | Saf iş kuralları, MediatR CQRS handler'ları, FluentValidation, VDS sunucu finans motoru, SEO/fiyatlama/kargo kullanım senaryoları |
| **Infrastructure & Persistence** | `src/EtsyMarketPlace.Infrastructure` | **PostgreSQL 16** (EF Core Migrations), self-healing `PostgresCircuitBreakerConnectionInterceptor`, SQLite dual-mode yerel yedeği, Etsy API v3 / kargo / AI istemcileri |
| **Web API & MCP Sunucusu** | `src/EtsyMarketPlace.Api` | ASP.NET Core 8 (Thin Controllers, v1 + legacy dual-routing), ASP.NET Core Identity + JWT `SecurityStamp`, Multi-Tenant `ShopAccessAuthorizationFilter`, Whitelist CORS, Rate Limiting, MCP `/mcp` |
| **Web Kokpiti** | `client/etsy-web` | Angular 18 Standalone + Signals + Transloco i18n (TR/EN %100 parite + hardcoded guard), Chart.js, modüler SaaS kokpiti |
| **Masaüstü Uygulaması** | `SimilarProductsWinForms.csproj` | .NET 8 WinForms — SkiaSharp EXIF/pHash anti-ban görsel işleme, USB/ağ termal etiket yazıcı (ZPL/PDF), `.etsyvault` AES-256 arşivleme, yerel SQLite Model Lake, `--automation-run` görev zamanlayıcı |
| **Chrome Eklentisi** | `tools/etsy-chrome-extension` | Manifest V3 (v2.7.0) — Etsy Satıcı Asistanı & VDS Köprüsü (React bellek + yapısal DOM tabanlı sipariş, adres, fon rezervi ve rakip varyasyon aktarımı) |

---

## Öne Çıkan Özellikler

- **Pazar Araştırması & Rakip İstihbaratı:** Etsy Open API v3 ile anahtar kelime/rakip mağaza analizi, fırsat puanlama, 13 etiket (≤20 karakter) ve 140 karakter başlık uyumluluğu, rakip SEO matrisi ve Shop Research Agent.
- **Fast Creator & AI Audit Studio:** Çoklu sağlayıcılı AI (Gemini, OpenAI, Claude, DeepSeek, Grok, Evren LLM + offline kural motoru), varyasyon/fiyatlama ajanı, canlı ilan denetimi (0–100 puanlama), onaylı canlı Etsy güncellemesi (`listings_w`) ve toplu işleme kuyruğu (Batch Queue).
- **VDS Sunucu Finans Motoru & Genel Muhasebe:** Etsy ödeme hesabı defterinden (`payment-account/ledger-entries`) canlı brüt ciro, komisyon, reklam, iade ve gerçek net kâr hesabı (`docs/finans-motoru-ve-parite.md`), TDHP 600–692 gelir tablosu, sabit kıymet amortismanı ve çoklu format (HTML/CSV/PDF/Excel) dışa aktarım.
- **Çoklu Taşıyıcı Kargo & Sipariş Karşılama:** Aras Global, ShipEntegra, Navlungo ve Shiptomore navlun kıyaslama, GTİP (HS Code) eşleştirme, sipariş bazlı gerçek maliyet/kâr takibi ve termal barkod basımı.
- **Anti-Ban Görsel Stüdyosu & `.etsyvault`:** SkiaSharp EXIF soyma / pHash kırma, dekupe/mockup stüdyosu ve AES-256 şifreli mağaza yedekleme.
- **Multi-Tenant Güvenlik & Abonelik Yönetişimi:** Fail-closed `ShopAccessPolicy` + global `ShopAccessAuthorizationFilter`, Whitelist CORS, .NET 8 Rate Limiting (Auth/AI/Global), Identity `SecurityStamp` ile anında çıkış/şifre sıfırlama iptali, abonelik planları ve Admin yönetişim paneli.

---

## Gereksinimler

- **.NET 8 SDK** (Windows 10/11 — WinForms ve tüm çözüm için)
- **Node.js 20+** ve **npm** (`client/etsy-web` için)
- **PostgreSQL 16** (VDS / üretim için birincil veritabanı; yerel testlerde SQLite yedeğiyle izole çalışır)
- **Etsy Geliştirici Hesabı** (API keystring + shared secret; hiçbir anahtar veya token Git deposunda saklanmaz)

---

## Derleme, Çalıştırma ve Doğrulama

### 1. Backend & Masaüstü (.NET 8)

```powershell
# Bağımlılıkları yükle ve tüm çözümü Release modunda derle
dotnet restore SimilarProductsWinForms.sln
dotnet build SimilarProductsWinForms.sln -c Release --no-restore

# Tüm birim ve API entegrasyon testlerini çalıştır (1.398+ test)
dotnet test SimilarProductsWinForms.sln -c Release --no-build

# Bilinen NuGet güvenlik açıklarını denetle (0 açık beklenir)
dotnet list SimilarProductsWinForms.sln package --vulnerable --include-transitive
```

Uygulamaları yerelde başlatmak için:

```powershell
# Web API (varsayılan: http://0.0.0.0:5263)
dotnet run --project .\src\EtsyMarketPlace.Api\EtsyMarketPlace.Api.csproj

# Masaüstü Uygulaması (WinForms)
dotnet run --project .\SimilarProductsWinForms.csproj
```

### 2. Web Kokpiti (Angular 18)

```powershell
cd client/etsy-web
npm ci

# TR/EN i18n paritesi ve hardcoded Türkçe koruması (0 ihlal)
npm run i18n:check

# Production derlemesi
npm run build

# Headless Chrome birim testleri (165 test)
npm run test:ci
```

Yerel geliştirme sunucusu (`http://localhost:4300`):

```powershell
cd client/etsy-web
npm start
```

---

## CI/CD Kalite Kapıları ve Repo Bakımı

- **Pull Request Kapısı ([.github/workflows/ci.yml](.github/workflows/ci.yml)):** `main` ve `development` PR'larında paralel olarak `.NET 8` (restore, NuGet güvenlik denetimi, Release build, tüm testler) ve `Angular 18` (`npm ci`, `i18n:check`, production build, `test:ci`) koşar.
- **VDS API Dağıtımı ([.github/workflows/deploy-api-vds.yml](.github/workflows/deploy-api-vds.yml)):** `development` push'larında backend testleri + Angular i18n/test/build + EF Core PostgreSQL migration bundle üretimi ve self-hosted VDS dağıtımı yapar.
- **VDS Geliştirme Sürümü ([.github/workflows/vds_development_release.yml](.github/workflows/vds_development_release.yml)):** Test kapısından sonra tek dosya WinForms EXE + API paketini `dev-latest` GitHub Release olarak yayınlar.
- **Yerel Dal Temizliği ([deploy/cleanup_merged_branches.ps1](deploy/cleanup_merged_branches.ps1)):** Merge edilmiş eski yerel dalları aktif worktree'leri koruyarak güvenli dry-run modunda listeler (`-Execute` ile temizler).

---

## Veri Doğruluğu & Güvenlik İlkeleri

- Etsy Open API rakip ürünlerin kesin satış adetlerini paylaşmaz; rakip tahminleri favori, görüntülenme, mağaza satışı, yorum ve SEO sinyallerinden üretilir ve resmi Etsy verisi olarak sunulmaz.
- API anahtarları, OAuth token'ları, JWT sırları ve veritabanı parolaları asla Git deposuna konmaz; `appsettings.Local.json`, ortam değişkenleri (`ETSYMARKETPLACE_*`) veya OS korumalı yerel depolar üzerinden sağlanır.

---

## Teknik Dokümantasyon Dizini

- [SYSTEM_ARCHITECTURE_AND_AGENT_HANDBOOK.md](SYSTEM_ARCHITECTURE_AND_AGENT_HANDBOOK.md) — Tek gerçeklik kaynağı: sistem mimarisi, veri akışı ve ajan kuralları
- [docs/finans-motoru-ve-parite.md](docs/finans-motoru-ve-parite.md) — VDS sunucu finans motoru ve masaüstü/web parite sözleşmesi
- [docs/clean-architecture.md](docs/clean-architecture.md) — Clean Architecture katman sınırları ve DIP ilkeleri
- [docs/vds-kurulum.md](docs/vds-kurulum.md) — Windows VDS kurulum, PostgreSQL ve yayın rehberi
- [docs/admin-paneli-yol-haritasi.md](docs/admin-paneli-yol-haritasi.md) — Admin yönetişim ve abonelik paneli tasarımı
- [SECURITY-REVIEW.md](SECURITY-REVIEW.md) — Güvenlik değerlendirme notları
- [PROJECT.md](PROJECT.md) — Güncel proje teknik özeti ve sözleşme matrisi
