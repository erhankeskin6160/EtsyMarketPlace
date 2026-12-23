# 🧭 Admin Paneli Geliştirme Yol Haritası (Control Plane)

> **Durum:** 🎉 **TÜM AŞAMALAR TAMAMLANDI (Aşama 0 → Aşama 4)**  
> **Genel İlerleme:** `5 / 5` kilometre taşı tamamlandı (**%100**)  
> **Son Güncelleme:** 23 Aralık 2026

![Admin Paneli Yol Haritası](assets/admin-panel-roadmap.jpg)

```mermaid
flowchart LR
    P0["✅ Aşama 0<br/>Shopier Admin-Only<br/>(TAMAMLANDI)"] --> P1["✅ Aşama 1<br/>Hızlı Kazanım<br/>(TAMAMLANDI)"]
    P1 --> P2["✅ Aşama 2<br/>Feature Flags<br/>(TAMAMLANDI)"]
    P2 --> P3["✅ Aşama 3<br/>Operasyon & AI<br/>(TAMAMLANDI)"]
    P3 --> P4["✅ Aşama 4<br/>Kurumsal SaaS<br/>(TAMAMLANDI)"]

    style P0 fill:#064e3b,stroke:#10b981,color:#ecfdf5
    style P1 fill:#064e3b,stroke:#10b981,color:#ecfdf5
    style P2 fill:#064e3b,stroke:#10b981,color:#ecfdf5
    style P3 fill:#064e3b,stroke:#10b981,color:#ecfdf5
    style P4 fill:#064e3b,stroke:#10b981,color:#ecfdf5
```

---

## ✅ Aşama 0 — Shopier Admin-Only & Güvenlik İzolasyonu *(Tamamlandı)*
> **Commit:** `27117d7` (`development` dalında yayında)

- [x] `ShopierController` üzerine `[Authorize(Roles = UserRoles.AdminRoles)]` rol kilidi
- [x] `/tools/shopier` ve `/admin/shopier` rotalarına `adminGuard` koruması
- [x] Shopier linkini son kullanıcı navbar'ından gizleyip yalnızca Admin şeridine taşıma
- [x] `shopier.service.ts` içinde `/api/` URL öneki düzeltmesi
- [x] `/admin` sayfasına **Shopier Tek Tıkla Aktarım (Sadece Admin)** ayar/test kartı
- [x] `ShopierControllerAuthorizationTests` güvenlik birim testi

---

## ✅ Aşama 1 — Hızlı Kazanım: Sekmeli Admin Paneli & Kullanıcı Araçları *(Tamamlandı)*
> **Commit:** `733805a` (`development` dalında yayında)

- [x] `/admin` sayfasını **4 sekmeli modüler yapıya** bölme (`Kullanıcılar & Roller`, `Abonelik & Ödeme`, `Entegrasyonlar`, `Audit Günlüğü`)
- [x] **Kullanıcı Arama & Filtreleme:** Kullanıcı adı, e-posta, mağaza ID araması + Rol ve Durum filtreleri
- [x] **Mağaza Atama & AI Kota Editörü Modalı:** Chip tabanlı çoklu mağaza ekleme/çıkarma + hızlı kota önayarları (`100K`, `500K`, `2M`, `5M`)
- [x] **Yönetici Şifre Sıfırlama Modalı:** Güçlü şifre üretici, göster/gizle, doğrulama (`PUT /api/admin/users/{id}/password`)
- [x] **Audit Günlüğü Filtreleme & CSV İndirme:** Kullanıcı/detay/IP araması, aksiyon filtresi ve UTF-8 BOM Excel uyumlu CSV çıktısı
- [x] **Sıfır Mock Temizliği:** Sahte `admin@etsymarketplace.local` fallback'i ve sabit `124500` token değerinin kaldırılması; gerçek hata banner'ı + Tekrar Dene
- [x] **Backend Doğrulama & Testler:** `UpdateUserCommandValidator`, `ResetUserPasswordCommandValidator`, `AssignedShopIds` trim/dedup ve 5 yeni xUnit birim testi
- [x] **i18n Parite:** `admin/tr.json` ve `admin/en.json` birebir anahtar eşleşmesi

---

## ✅ Aşama 2 — Feature Flags & Kademeli Yayın Kontrolü *(Tamamlandı)*
> **Hedef:** Deploy almadan veya kod değiştirmeden Shopier dahil tüm modülleri tek tıkla **Kapalı / Sadece Admin / Beta (Seçili Kullanıcı) / Herkese Açık** durumuna alabilmek.

- [x] **Domain & DB:** `FeatureFlagEntity` + EF Core PostgreSQL migration (`AddFeatureFlags` — `feature_flags` tablosu)
- [x] **Application (CQRS):** `GetMyFeatureFlagsQuery`, `GetAllFeatureFlagsQuery`, `UpdateFeatureFlagCommand`, `FeatureFlagEvaluator` + FluentValidation + xUnit testleri
- [x] **API (`FeatureFlagsController` + `RequireFeatureFlagAttribute`):**
  - `GET /api/features/me` (aktif kullanıcının görebileceği modül haritası)
  - `GET /api/admin/feature-flags` ve `PUT /api/admin/feature-flags/{key}`
  - `ShopierController` üzerine `[RequireFeatureFlag("shopier_export")]` dinamik koruması
- [x] **Angular Admin Sekmesi (`Özellik Bayrakları`):**
  - Shopier (`shopier_export`), AI Audit, Viral 3D, Navlungo OAuth vb. modüller için 4 kademeli yayın seçici (`Kapalı` / `Sadece Admin` / `Beta` / `Herkese Açık`)
  - Beta kullanıcı/mağaza ID listesi editörü
- [x] **Dinamik Navbar & Guard Entegrasyonu:** `ShellComponent` ve `featureFlagGuard` üzerinden canlı menü görünürlüğü ve rota koruması

---

## ✅ Aşama 3 — Operasyon, OAuth Sağlık & AI Maliyet Kokpiti *(Tamamlandı)*
> **Hedef:** Kesintileri, süresi dolan Etsy token'larını ve aşırı AI harcamalarını müşteriden önce yakalamak.

- [x] **Bağlı Mağaza & OAuth Sağlık Tablosu:** Tüm mağazaların Etsy token geçerlilik süresi, kalan dakika, kargo (Aras/ShipEntegra/Navlungo/Shiptomore) ve Shopier bağlantı durumu
- [x] **Admin Hızlı Kurtarma Aksiyonları:** Seçili mağaza için "Token Yenile" (`POST /api/admin/operations/shops/{shopId}/refresh-token`) ve "Sync Zorla" (`POST /api/admin/operations/shops/{shopId}/force-sync`) + AuditLog kaydı
- [x] **Etsy API 429 & Rate Limit Telemetrisi:** `IEtsyRateLimitStatusProvider` canlı günlük/saniyelik kota ve `Retry-After` görünümü
- [x] **AI Maliyet & Sağlayıcı Analizi:** Gemini, OpenAI, DeepSeek, Claude, Evren bazlı token tüketimi, USD/TL maliyet ve hata oranı (`7 / 30 / 90 Gün`)
- [x] **Global AI Fallback & Bütçe Eşiği:** Birincil/yedek sağlayıcı, 429 otomatik fallback ve aylık USD bütçe uyarı politikası (`PUT /api/admin/operations/ai-governance`)

---

## ✅ Aşama 4 — Kurumsal SaaS: Güvenlik, Destek & Bakım Modu *(Tamamlandı)*
> **Hedef:** Müşteri desteği, denetim izi ve planlı bakım süreçlerini kurumsal olgunluğa taşımak.

- [x] **Gelişmiş Audit Diff & Oturum Yönetimi:** Kritik değişikliklerde (`UpdateUser`, `UpdateSystemGovernance`) `Önce -> Sonra` diff kaydı + aktif kullanıcı oturumunu tek tıkla sonlandırma (`POST /api/admin/enterprise/users/{id}/force-logout`)
- [x] **Salt-Okunur Kullanıcı Görünümü (Read-Only Impersonate):** Destek verirken müşterinin mağaza/kokpit bağlamını yazma izni olmadan inceleme (`POST /api/admin/enterprise/impersonate/{userId}` + AuditLog)
- [x] **Global Sistem Duyuru Banner'ı:** Tüm kullanıcılara üst şeritte önem seviyeli duyuru yayınlama (`GET /api/system/public-state`)
- [x] **Bakım Modu Anahtarı (Maintenance Mode):** Adminler erişmeye devam ederken son kullanıcılara bakım ekranı gösterme
- [x] **İç Destek / Hata Bildirim Kutusu:** Kullanıcının aktif mağaza ID'si ve sayfa rotasıyla admin paneline düşen destek kayıtları (`POST /api/support/tickets`, `GET/PUT /api/admin/enterprise/tickets`)
