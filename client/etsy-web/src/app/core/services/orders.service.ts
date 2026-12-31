import { Injectable, inject, signal } from '@angular/core';
import { TRANSLOCO_LOADER, TranslocoService } from '@jsverse/transloco';
import { ToastrService } from 'ngx-toastr';
import { BehaviorSubject, Observable, forkJoin, of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { EtsyApiService } from './etsy-api.service';
import { LocaleFormatService } from '../i18n/locale-format.service';
import { OrderFulfillmentItem, CarrierQuote, PackageSpecs, CarrierAccountSession, GtipCodeItem } from '../models/orders.models';
import { findCountryByCode } from '../data/world-countries.data';

const STORAGE_KEY_CARRIER_SESSIONS = 'etsy_carrier_sessions_v2';

interface OrderReceiptAddressWire {
  buyerName?: string;
  buyerEmail?: string;
  phone?: string;
  streetAddress?: string;
  secondAddress?: string;
  city?: string;
  state?: string;
  postalCode?: string;
  countryName?: string;
  countryCode?: string;
  status?: string;
  wasShipped?: boolean;
  items?: Array<{
    id?: string;
    listingId?: number;
    title?: string;
    quantity?: number;
    price?: number;
    sku?: string;
    imageUrl?: string;
  }>;
  data?: OrderReceiptAddressWire;
}

@Injectable({
  providedIn: 'root'
})
export class OrdersService {
  private readonly localeFormat = inject(LocaleFormatService);
  private readonly transloco = inject(TRANSLOCO_LOADER, { optional: true }) ? inject(TranslocoService) : null;
  private readonly toastr = inject(ToastrService, { optional: true });
  private ordersSubject = new BehaviorSubject<OrderFulfillmentItem[]>([]);
  public orders$ = this.ordersSubject.asObservable();
  public readonly pendingOrdersCount = signal<number>(0);
  public ordersLoading = false;
  public ordersLoadError: string | null = null;

  private publishOrders(orders: OrderFulfillmentItem[]): void {
    this.ordersSubject.next(orders);
    this.pendingOrdersCount.set(orders.filter(o => o.status === 'unfulfilled').length);
  }

  private selectedOrderSubject = new BehaviorSubject<OrderFulfillmentItem | null>(null);
  public selectedOrder$ = this.selectedOrderSubject.asObservable();

  private sessionsSubject = new BehaviorSubject<CarrierAccountSession[]>(this.loadInitialSessions());
  public sessions$ = this.sessionsSubject.asObservable();

  constructor(private etsyApi: EtsyApiService) {
    this.transloco?.langChanges$.subscribe(() => {
      this.refreshSessionLabelsForActiveLang();
    });
    this.syncCarrierSessionsFromServer();
    this.loadOrders();
  }

  private t(key: string, fallback: string, params?: Record<string, unknown>): string {
    const translated = this.transloco?.translate(key, params);
    return translated && translated !== key ? translated : fallback;
  }

  private isPlaceholderBuyerName(name: string | undefined | null): boolean {
    const trimmed = (name || '').trim();
    if (!trimmed) return true;
    return (
      trimmed === 'Etsy Alıcısı' ||
      trimmed === 'Etsy Buyer' ||
      trimmed.startsWith('Etsy Siparişi #') ||
      trimmed.startsWith('Etsy Order #')
    );
  }

  private refreshSessionLabelsForActiveLang(): void {
    const defaults = this.getDefaultCarrierSessions();
    const updated = this.sessionsSubject.value.map(s => {
      const def = defaults.find(d => d.id === s.id);
      if (!def) return s;
      const isApiCarrier = s.id === 'shipentegra' || s.id === 'shiptomore';
      const statusLabel = s.isConnected
        ? (isApiCarrier
            ? this.t('core.orders.statusApiConnected', '🟢 API Bağlı')
            : this.t('core.orders.statusConnected', '🟢 Bağlı'))
        : this.t('core.orders.statusLogin', '⚠️ Giriş Yap');
      return {
        ...s,
        autoLabel: def.autoLabel,
        notes: def.notes,
        statusLabel
      };
    });
    this.sessionsSubject.next(updated);
  }

  /** Sunucudaki Aras Global, ShipEntegra, Navlungo, ShipToMore tokenlarını Web UI ile senkronize eder. */
  public syncCarrierSessionsFromServer(): void {
    this.etsyApi.getShippingCarrierSessions().subscribe({
      next: (res) => {
        if (!res || !Array.isArray(res.results)) return;
        const current = [...this.sessionsSubject.value];
        let changed = false;

        for (const srv of res.results) {
          const idx = current.findIndex(c => c.id === srv.carrierKey);
          if (idx < 0) continue;

          const item = { ...current[idx] };
          if (srv.isConnected && srv.carrierKey === 'navlungo' && !srv.bearerToken) {
            item.isConnected = true;
            item.statusLabel = this.t('core.orders.statusApiConnected', '🟢 API Bağlı');
            item.expiresAtUtc = srv.expiresAtUtc || undefined;
            if (srv.tokenSnippet) {
              item.notes = srv.tokenSnippet;
            }
            if (srv.updatedAtUtc) {
              item.lastUpdated = this.localeFormat.formatDateTime(srv.updatedAtUtc);
            }
            current[idx] = item;
            changed = true;
          } else if (srv.bearerToken && srv.bearerToken.length > 20 && srv.isConnected) {
            item.tokenOrKey = srv.bearerToken;
            item.isConnected = true;
            item.statusLabel = this.t('core.orders.statusConnected', '🟢 Bağlı');
            item.expiresAtUtc = srv.expiresAtUtc || undefined;
            if (srv.updatedAtUtc) {
              item.lastUpdated = this.localeFormat.formatDateTime(srv.updatedAtUtc);
            }
            current[idx] = item;
            changed = true;
          } else if ((srv.carrierKey === 'aras' || srv.carrierKey === 'navlungo') && !srv.isConnected) {
            // Sunucuda oturum yoksa yerel token geçerli JWT ise sunucuya senkronize etmeyi dene;
            // geçersizse veya süresi dolmuşsa UI'ı kesinlikle bağlı değil durumuna çek.
            const localValid = this.validateJwt(item.tokenOrKey);
            if (localValid.isValid && !localValid.expired && item.tokenOrKey && item.tokenOrKey.length > 30) {
              this.connectCarrier(srv.carrierKey, item.tokenOrKey);
            } else {
              item.isConnected = false;
              item.expiresAtUtc = srv.expiresAtUtc || undefined;
              item.statusLabel = this.t('core.orders.statusLogin', '⚠️ Giriş Yap');
              current[idx] = item;
              changed = true;
            }
          }
        }

        if (changed) {
          this.persistSessions(current);
        }
      },
      error: () => {}
    });
  }

  /** Tarayıcı üzerinden veya telefon/şifre ile Aras Global / taşıyıcı Bearer Token'ını otomatik yakalar ve kaydeder. */
  public triggerCarrierBrowserLogin(carrierId: string, email?: string, password?: string, openBrowser: boolean = true): Observable<Record<string, unknown>> {
    return new Observable(observer => {
      this.etsyApi.connectCarrier({
        carrierKey: carrierId,
        email: email,
        password: password,
        openBrowser: openBrowser
      }).subscribe({
        next: (res) => {
          if (res && res.bearerToken) {
            const list = this.sessionsSubject.value.map(s => {
              if (s.id === carrierId) {
                return {
                  ...s,
                  isConnected: true,
                  statusLabel: this.t('core.orders.statusConnected', '🟢 Bağlı'),
                  tokenOrKey: res.bearerToken,
                  expiresAtUtc: res.expiresAtUtc || s.expiresAtUtc,
                  lastUpdated: this.localeFormat.formatDateTime(new Date())
                };
              }
              return s;
            });
            this.persistSessions(list);
          }
          observer.next(res);
          observer.complete();
        },
        error: (err) => {
          observer.error(err);
        }
      });
    });
  }

  // --- CARRIER ACCOUNT SESSIONS MANAGEMENT ---
  private getDefaultCarrierSessions(): CarrierAccountSession[] {
    return [
      {
        id: 'aras',
        name: 'Aras Global',
        logoUrl: 'assets/shipping/aras_global.png',
        isConnected: false,
        statusLabel: this.t('core.orders.statusLogin', '⚠️ Giriş Yap'),
        autoLabel: this.t('core.orders.autoLabelLogin', '⚡ Oturum Aç'),
        portalUrl: 'https://panel.arasglobalcargo.com/auth',
        tokenOrKey: '',
        lastUpdated: '-',
        notes: this.t('core.orders.notesAras', 'Aras Hava Kargo API oturumunuzu güvenle bağlayın')
      },
      {
        id: 'shipentegra',
        name: 'ShipEntegra',
        logoUrl: 'assets/shipping/shipentegra.jpg',
        isConnected: true,
        statusLabel: this.t('core.orders.statusApiConnected', '🟢 API Bağlı'),
        autoLabel: this.t('core.orders.autoLabelLogin', '⚡ Oturum Aç'),
        portalUrl: 'https://app.shipentegra.com/login',
        tokenOrKey: '',
        apiKey: '8501f5b8c5bbbe241d6d35eccdcdcfc3',
        apiSecret: 'f8515b70e86b0671ca653c2702b8a2295157b32b',
        lastUpdated: '14.10.2026',
        notes: this.t('core.orders.notesShipentegra', 'Resmi API Key & Secret Entegrasyonu (UPS, FedEx, Widect)')
      },
      {
        id: 'navlungo',
        name: 'Navlungo',
        logoUrl: 'assets/shipping/navlungo.png',
        isConnected: false,
        statusLabel: this.t('core.orders.statusLogin', '⚠️ Giriş Yap'),
        autoLabel: this.t('core.orders.autoLabelLogin', '⚡ Oturum Aç'),
        portalUrl: 'https://ship.navlungo.com/',
        tokenOrKey: '',
        lastUpdated: '-',
        notes: this.t('core.orders.notesNavlungo', 'DHL Express rota fiyatlaması')
      },
      {
        id: 'shiptomore',
        name: 'Shiptomore',
        logoUrl: 'assets/shipping/shiptomore.png',
        isConnected: true,
        statusLabel: this.t('core.orders.statusApiConnected', '🟢 API Bağlı'),
        autoLabel: this.t('core.orders.autoLabelConnection', '⚙️ Bağlantı'),
        portalUrl: 'https://dev.shiptomore.com/portal/keys',
        tokenOrKey: 'NhuCndOc1smCm0uBInrLByukAoV5JNRj',
        apiKey: 'NhuCndOc1smCm0uBInrLByukAoV5JNRj',
        clientSecret: '',
        lastUpdated: '14.10.2026',
        notes: this.t('core.orders.notesShiptomore', 'Resmî REST API Entegrasyonu (dev.shiptomore.com)')
      }
    ];
  }

  private loadInitialSessions(): CarrierAccountSession[] {
    const defaults = this.getDefaultCarrierSessions();
    const saved = localStorage.getItem(STORAGE_KEY_CARRIER_SESSIONS);
    if (saved) {
      try {
        const list: CarrierAccountSession[] = JSON.parse(saved);
        let upgraded = false;
        // Upgrade any placeholder tokens containing '...' or empty and inject defaults
        list.forEach(item => {
          const def = defaults.find(d => d.id === item.id);
          if (def) {
            item.autoLabel = def.autoLabel;
            item.notes = def.notes;
            if (!item.apiKey && def.apiKey) { item.apiKey = def.apiKey; upgraded = true; }
            if (!item.apiSecret && def.apiSecret) { item.apiSecret = def.apiSecret; upgraded = true; }
            if (item.id === 'shipentegra' && item.apiKey && item.apiSecret) {
              item.isConnected = true;
              item.statusLabel = this.t('core.orders.statusApiConnected', '🟢 API Bağlı');
              upgraded = true;
            }
          }
          if (!item.tokenOrKey || item.tokenOrKey.includes('...') || (item.id === 'aras' && !this.validateJwt(item.tokenOrKey).isValid)) {
            if (def && def.tokenOrKey) {
              item.tokenOrKey = def.tokenOrKey;
              item.isConnected = true;
              item.statusLabel = this.t('core.orders.statusConnectedDot', '● Bağlı');
              upgraded = true;
            }
          }
        });
        if (upgraded) {
          try { localStorage.setItem(STORAGE_KEY_CARRIER_SESSIONS, JSON.stringify(list)); } catch {}
        }
        return list;
      } catch {
        // fallback to defaults
      }
    }

    return defaults;
  }

  private persistSessions(sessions: CarrierAccountSession[]): void {
    this.sessionsSubject.next(sessions);
    try {
      localStorage.setItem(STORAGE_KEY_CARRIER_SESSIONS, JSON.stringify(sessions));
    } catch {
      // Storage fallback
    }
  }

  public updateCarrierSession(updated: Partial<CarrierAccountSession> & { id: string }): void {
    const list = this.sessionsSubject.value.map(s => {
      if (s.id === updated.id) {
        return {
          ...s,
          ...updated,
          lastUpdated: this.localeFormat.formatDateTime(new Date())
        };
      }
      return s;
    });
    this.persistSessions(list);
  }

  public disconnectCarrier(carrierId: string): void {
    const list = this.sessionsSubject.value.map(s => {
      if (s.id === carrierId) {
        return {
          ...s,
          isConnected: false,
          statusLabel: this.t('core.orders.statusLoginRequired', '⚠️ Giriş Gerekli'),
          tokenOrKey: '',
          lastUpdated: this.localeFormat.formatDateTime(new Date())
        };
      }
      return s;
    });
    this.persistSessions(list);
  }

  public connectCarrier(carrierId: string, token: string, secret?: string, apiKey?: string, apiSecret?: string, refreshToken?: string): void {
    const list = this.sessionsSubject.value.map(s => {
      if (s.id === carrierId) {
        return {
          ...s,
          isConnected: true,
          statusLabel: this.t('core.orders.statusConnected', '🟢 Bağlı'),
          tokenOrKey: token,
          clientSecret: secret || s.clientSecret,
          apiKey: apiKey || s.apiKey,
          apiSecret: apiSecret || s.apiSecret,
          lastUpdated: this.localeFormat.formatDateTime(new Date())
        };
      }
      return s;
    });
    this.persistSessions(list);

    // Call backend API to persist credentials in SQLite / store
    this.etsyApi.connectCarrier({
      carrierKey: carrierId,
      apiKey: apiKey,
      apiSecret: apiSecret,
      bearerToken: token,
      refreshToken: refreshToken
    }).subscribe({
      next: (res) => {
        if (res && res.isConnected === false) {
          this.updateCarrierSession({
            id: carrierId as CarrierAccountSession['id'],
            isConnected: false,
            statusLabel: this.t('core.orders.statusLogin', '⚠️ Giriş Yap'),
            expiresAtUtc: res.expiresAtUtc || undefined
          });
          if (res.message) {
            this.toastr?.warning(res.message);
          }
          return;
        }
        if (res && (res.bearerToken || res.expiresAtUtc)) {
          this.updateCarrierSession({
            id: carrierId as CarrierAccountSession['id'],
            isConnected: true,
            statusLabel: this.t('core.orders.statusConnected', '🟢 Bağlı'),
            tokenOrKey: res.bearerToken || token,
            expiresAtUtc: res.expiresAtUtc || undefined
          });
        }
      },
      error: (err) => {
        this.updateCarrierSession({
          id: carrierId as CarrierAccountSession['id'],
          isConnected: false,
          statusLabel: this.t('core.orders.statusLogin', '⚠️ Giriş Yap')
        });
        if (!err?.status) {
          const msg = err?.error?.message || err?.message;
          if (msg) {
            this.toastr?.error(msg);
          }
        }
      }
    });
  }

  public validateJwt(token: string | null | undefined): { isValid: boolean; expired: boolean; expDate?: Date; timeLeftStr?: string; reason?: string } {
    if (!token || typeof token !== 'string') {
      return { isValid: false, expired: true, reason: this.t('core.orders.jwtEmpty', 'Token girilmedi veya boş') };
    }
    const clean = token.trim();
    if (clean.includes('...') || clean.length < 30) {
      return { isValid: false, expired: true, reason: this.t('core.orders.jwtIncomplete', 'Token taslak veya eksik (...)') };
    }
    const parts = clean.split('.');
    if (parts.length < 2) {
      return { isValid: false, expired: true, reason: this.t('core.orders.jwtInvalidFormat', 'Geçersiz JWT formatı') };
    }
    try {
      let base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
      while (base64.length % 4) {
        base64 += '=';
      }
      const jsonStr = decodeURIComponent(
        Array.prototype.map.call(atob(base64), (c: string) => {
          return '%' + ('00' + c.charCodeAt(0).toString(16)).slice(-2);
        }).join('')
      );
      const payload = JSON.parse(jsonStr);

      if (!payload || typeof payload !== 'object') {
        return { isValid: false, expired: true, reason: this.t('core.orders.jwtPayloadUnreadable', 'JWT payload içeriği okunamadı') };
      }

      if (payload.exp === undefined || payload.exp === null) {
        return { isValid: true, expired: false, timeLeftStr: this.t('core.orders.jwtNoExpiry', 'Süresiz / Uzun Vadeli Token') };
      }

      const expMs = Number(payload.exp) * 1000;
      const nowMs = Date.now();
      const expDate = new Date(expMs);

      if (nowMs >= expMs) {
        const expStr = this.localeFormat.formatDateTime(expDate);
        return { 
          isValid: false, 
          expired: true, 
          expDate, 
          reason: this.t('core.orders.jwtExpired', `Süresi doldu (${expStr})`, { date: expStr })
        };
      }

      const diffMin = Math.max(1, Math.round((expMs - nowMs) / 60000));
      const hours = Math.floor(diffMin / 60);
      const mins = diffMin % 60;
      const timeLeftStr = hours > 0
        ? this.t('core.orders.jwtTimeLeftHoursMins', `${hours} saat ${mins} dakika`, { hours, mins })
        : this.t('core.orders.jwtTimeLeftMins', `${mins} dakika`, { mins });

      return { 
        isValid: true, 
        expired: false, 
        expDate, 
        timeLeftStr 
      };
    } catch {
      return { isValid: false, expired: true, reason: this.t('core.orders.jwtDecodeError', 'JWT çözümlenirken hata oluştu') };
    }
  }

  public isCarrierSessionLive(carrierId: string): boolean {
    const session = this.sessionsSubject.value.find(s => s.id === carrierId);
    if (!session || !session.isConnected) {
      return false;
    }
    if (carrierId === 'shipentegra') {
      if (session.apiKey && session.apiSecret) return true;
      return Boolean(session.tokenOrKey && !session.tokenOrKey.includes('...') && session.tokenOrKey.length > 10);
    }
    if (carrierId === 'shiptomore') {
      if (session.apiKey && session.clientSecret) return true;
      return Boolean(session.tokenOrKey && !session.tokenOrKey.includes('...') && session.tokenOrKey.length > 10);
    }
    if (carrierId === 'aras') {
      if (!session.tokenOrKey) return false;
      const val = this.validateJwt(session.tokenOrKey);
      return val.isValid && !val.expired;
    }
    return Boolean(session.tokenOrKey && !session.tokenOrKey.includes('...') && session.tokenOrKey.length > 10);
  }

  // --- GTIP / HS CODE CATALOG & SEARCH ENGINE ---
  private readonly gtipCatalog: (GtipCodeItem & { keywords: string })[] = [
    { code: '3926400000', category: '3D Baskı & Figür', description: 'Plastikten / PLA / Reçineden 3D Baskı Heykelcik, Biblolar ve Süs Eşyası', keywords: '3d print pla resin figure figurine statue decor miniature dragon bust sculpture' },
    { code: '3926909990', category: '3D Baskı & Aparat', description: 'Plastikten Diğer Eşyalar (Stand, Tutucu, Organizer, Yedek Parça)', keywords: 'plastic holder stand mount organizer clip bracket custom 3d headset controller' },
    { code: '9503007000', category: 'Oyuncak & Hobi', description: 'Plastik Oyuncaklar, Eklemli 3D Figürler (Articulated Fidget / Toy)', keywords: 'toy fidget articulated flexi game puzzle dice tower' },
    { code: '9405210000', category: 'Aydınlatma & Lamba', description: 'LED Masa Lambası, Gece Lambası, Lithophane / 3D Baskı Aydınlatma', keywords: 'lamp led light nightlight lithophane lampshade chandelier' },
    { code: '6912002510', category: 'Seramik & Kupa', description: 'Seramik / Porselen Kahve Kupası, Bardak ve Sofra Eşyası (Mug)', keywords: 'mug cup ceramic coffee tea tableware bowl plate' },
    { code: '4420190000', category: 'Ahşap & Dekor', description: 'Ahşap Dekoratif Süs Eşyası, Lazer Kesim Duvar Dekoru ve Heykelcik', keywords: 'wood wooden laser cut sign wall art plaque box' },
    { code: '7117199000', category: 'Takı & Aksesuar', description: 'Bijuteri, Kolye, Küpe, Bileklik ve Metal/Plastik Takılar', keywords: 'jewelry necklace earring bracelet ring pendant charm keychain' },
    { code: '7113110000', category: 'Gümüş Takı', description: '925 Ayar Gümüş Takı ve Mücevherat (Kolye, Yüzük, Küpe)', keywords: 'silver 925 sterling ring necklace jewelry gold' },
    { code: '6109100012', category: 'Tekstil & Giyim', description: 'Pamuklu Baskılı Tişört, Sweatshirt ve Örme Giyim Eşyası', keywords: 't-shirt shirt tee hoodie sweatshirt apparel cotton clothing' },
    { code: '4202229000', category: 'Çanta & Cüzdan', description: 'Bez Çanta (Tote Bag), Deri/Tekstil Cüzdan ve Kılıf', keywords: 'bag tote wallet pouch purse leather case backpack' },
    { code: '4911910040', category: 'Tablo & Poster', description: 'Basılı Sanat Posteri, Kanvas Tablo, Fotoğraf ve Sticker', keywords: 'poster print canvas art sticker decal paper bookmark card' },
    { code: '8306290000', category: 'Metal Dekor', description: 'Adi Metalden Duvar Sanatı, Dekoratif Metal Tablo ve Heykelcik', keywords: 'metal wall art iron steel decor sculpture sign' },
    { code: '3406000000', category: 'Mum & Kokulu Ürün', description: 'El Yapımı Soya Mumu, Dekoratif Kokulu Mum', keywords: 'candle soy wax scented aroma holder' },
    { code: '6307909891', category: 'Ev Tekstili', description: 'Dekoratif Yastık Kılıfı, Makrome ve Dokuma Ev Tekstili', keywords: 'pillow cushion macrame tapestry textile woven rug towel' },
    { code: '3924104000', category: 'Mutfak & Sunum', description: 'Plastik Mutfak Gereçleri, Kurabiye Kalıbı (Cookie Cutter)', keywords: 'cookie cutter kitchen coaster tray planter pot vase' }
  ];

  public searchGtip(term: string): GtipCodeItem[] {
    let clean = (term || '').trim().toLowerCase();
    const dash = clean.indexOf(' - ');
    if (dash > 0) {
      clean = clean.substring(0, dash).trim();
    }
    if (!clean) {
      return this.gtipCatalog.slice(0, 8).map(({ keywords, ...rest }) => rest);
    }

    const digits = clean.replace(/\D/g, '');
    const tokens = clean.split(/\s+/).filter(t => t.length >= 2);

    return this.gtipCatalog
      .filter(item => {
        if (digits.length >= 2 && item.code.includes(digits)) return true;
        if (item.description.toLowerCase().includes(clean)) return true;
        if ((item.category ?? '').toLowerCase().includes(clean)) return true;
        if (item.keywords.includes(clean)) return true;
        return tokens.some(tok =>
          item.description.toLowerCase().includes(tok) ||
          (item.category ?? '').toLowerCase().includes(tok) ||
          item.keywords.includes(tok)
        );
      })
      .map(({ keywords, ...rest }) => rest);
  }

  public searchGtipRemote(term: string): Observable<GtipCodeItem[]> {
    let clean = (term || '').trim();
    const dash = clean.indexOf(' - ');
    if (dash > 0) {
      clean = clean.substring(0, dash).trim();
    }
    return new Observable<GtipCodeItem[]>(observer => {
      const localMatches = this.searchGtip(clean);
      this.etsyApi.searchHsCodes(clean, 20).subscribe({
        next: (resp) => {
          const apiItems: GtipCodeItem[] = (resp?.results || []).map((r: { code: string; category?: string; description?: string; formattedCode?: string }) => ({
            code: r.code,
            category: r.category || this.t('core.orders.gtipDefaultCategory', 'Gümrük Tarife'),
            description: r.description || this.t('core.orders.gtipDefaultDescription', `${r.formattedCode || r.code} Gümrük Kodu`, { code: r.formattedCode || r.code })
          }));
          const merged = [...localMatches];
          apiItems.forEach(a => {
            if (!merged.some(m => m.code === a.code)) {
              merged.push(a);
            }
          });
          observer.next(merged.slice(0, 20));
          observer.complete();
        },
        error: () => {
          observer.next(localMatches);
          observer.complete();
        }
      });
    });
  }

  public suggestGtipForOrder(order: OrderFulfillmentItem | null): GtipCodeItem {
    if (!order || !order.items || order.items.length === 0) {
      return { code: '3926400000', category: '3D Baskı & Figür', description: 'Plastikten / PLA / Reçineden 3D Baskı Heykelcik, Biblolar ve Süs Eşyası' };
    }
    const combinedTitle = order.items.map(i => i.title || '').join(' ').toLowerCase();
    const match = this.searchGtip(combinedTitle)[0];
    return match || { code: '3926400000', category: '3D Baskı & Figür', description: 'Plastikten / PLA / Reçineden 3D Baskı Heykelcik, Biblolar ve Süs Eşyası' };
  }

  // --- ORDER RETRIEVAL & QUEUE MANAGEMENT ---
  public loadOrders(shopIdOverride?: string): void {
    this.ordersLoading = true;
    this.ordersLoadError = null;
    const shopId = shopIdOverride || this.etsyApi.activeShopId();

    forkJoin({
      open: this.etsyApi.getFulfillmentQueue(shopId, 180, false),
      shipped: this.etsyApi.getFulfillmentQueue(shopId, 30, true).pipe(
        catchError(() => of({ count: 0, results: [] }))
      )
    })
      .subscribe({
        next: ({ open, shipped }) => {
          this.ordersLoading = false;
          const openItems = open?.results || [];
          const shippedItems = shipped?.results || [];

          const dedupedRaw: any[] = [];
          const seenReceiptIds = new Set<string>();
          for (const entry of [...openItems, ...shippedItems]) {
            const key = String(entry?.receiptId ?? '');
            if (!key || seenReceiptIds.has(key)) continue;
            seenReceiptIds.add(key);
            dedupedRaw.push(entry);
          }

          if (dedupedRaw.length === 0) {
            this.publishOrders([]);
            this.selectedOrderSubject.next(null);
            return;
          }

          const liveOrders: OrderFulfillmentItem[] = dedupedRaw
            .filter((item: any) => {
              const st = String(item.status || '').trim().toLowerCase();
              return !item.isCanceled && st !== 'canceled' && st !== 'cancelled';
            })
            .map((item: any) => {
            const hasAddress = Boolean(
              item.streetAddress && item.streetAddress.trim().length > 0 &&
              item.city && item.city.trim().length > 0
            );
            const addressParts = [
              item.streetAddress,
              item.secondAddress,
              item.city,
              item.state,
              item.postalCode,
              item.countryName || item.countryCode
            ].filter((p: unknown) => Boolean(p && String(p).trim().length > 0));

            const total = Number(item.totalPrice || item.totalAmount || 0);
            const pCost = Number(item.productCostUsd ?? item.productCost ?? 0);
            const sCost = Number(item.shippingCostUsd ?? item.shippingCost ?? 0);
            const pkgCost = Number(item.packagingCostUsd ?? item.packagingCost ?? 0);
            const etsyDeduction = item.etsyTotalDeductionUsd !== undefined && item.etsyTotalDeductionUsd !== null
              ? Number(item.etsyTotalDeductionUsd)
              : Number((total * 0.16).toFixed(2));
            const etsyNetPayout = item.etsyNetPayoutUsd !== undefined && item.etsyNetPayoutUsd !== null
              ? Number(item.etsyNetPayoutUsd)
              : Number(Math.max(0, total - etsyDeduction).toFixed(2));
            const netProfit = Number((total - (pCost + sCost + pkgCost + etsyDeduction)).toFixed(2));
            const profitMargin = total > 0 ? Number(((netProfit / total) * 100).toFixed(1)) : 0;

            const orderItems = (item.items || []).map((it: any, idx: number) => ({
              id: it.id || `it-${item.receiptId}-${idx}`,
              title: it.title || this.t('core.orders.defaultProductTitle', 'Etsy Ürünü'),
              quantity: it.quantity || 1,
              price: it.price || 0,
              sku: it.sku || `SKU-${it.listingId || item.receiptId}`,
              imageUrl: it.imageUrl || ''
            }));

            const widthCm = Number(item.widthCm || item.packageSpecs?.widthCm || 15);
            const lengthCm = Number(item.lengthCm || item.packageSpecs?.lengthCm || 20);
            const heightCm = Number(item.heightCm || item.packageSpecs?.heightCm || 10);
            const weightKg = Number(item.weightKg || item.totalWeightKg || item.packageSpecs?.weightKg || 0.4);
            const desi = Number(((widthCm * lengthCm * heightCm) / 5000).toFixed(2));
            const invoicedWeightKg = Number(Math.max(weightKg, desi).toFixed(2));

            const rawGtip = item.gtipCode || (item.items && item.items[0]?.hsCode) || '';
            const gtipMatch = rawGtip ? this.searchGtip(rawGtip)[0] : undefined;

            const rawTracking = (item.trackingCode || item.trackingNumber || '').trim();
            const hasValidTracking = Boolean(rawTracking && !/^no[\s_-]?tracking$/i.test(rawTracking) && rawTracking.toLowerCase() !== 'none');
            const tracking = hasValidTracking ? rawTracking : '';
            const rawStatus = String(item.status || '').trim().toLowerCase();
            const isShipped = (
              rawStatus === 'shipped' ||
              rawStatus === 'fulfilled' ||
              rawStatus === 'completed' ||
              rawStatus === 'delivered' ||
              Boolean(item.wasShipped) ||
              Boolean(item.isShipped) ||
              hasValidTracking
            );
            const rawBuyer = (item.buyerName || '').trim();
            const isInvalidBuyer = !rawBuyer || /^(?:day|days|ago|\d+\s*days?\s*ago|today|yesterday|overdue|select\s*all)$/i.test(rawBuyer) || rawBuyer.length < 2;
            const cleanBuyerName = !isInvalidBuyer ? rawBuyer : this.t('core.orders.defaultBuyerName', 'Etsy Alıcısı');


            const resolvedCode = (item.countryCode || 'US').trim().toUpperCase();
            const matchedCountry = findCountryByCode(resolvedCode);
            const rawCountryName = (item.countryName || '').trim();
            const isStaleUsMismatch = resolvedCode !== 'US' && /^(united states|amerika birleşik devletleri|usa|us)$/i.test(rawCountryName);
            const resolvedCountryName = (isStaleUsMismatch || !rawCountryName)
              ? (matchedCountry?.nameEn || rawCountryName || resolvedCode)
              : rawCountryName;

            return {
              orderId: String(item.receiptId),
              orderNumber: `#${item.receiptId}`,
              rawAddressText: item.rawAddressText || '',
              buyerName: cleanBuyerName,
              buyerEmail: item.buyerEmail || '',
              phone: item.phone || '',
              streetAddress: item.streetAddress || '',
              secondAddress: item.secondAddress || '',
              city: item.city || '',
              state: item.state || '',
              postalCode: item.postalCode || '',
              country: resolvedCountryName || this.t('core.orders.defaultCountryUs', 'Amerika Birleşik Devletleri'),
              countryCode: resolvedCode,
              formattedAddress: addressParts.join(', '),
              addressSnippet: addressParts.join(', '),
              isAddressMissing: !hasAddress,
              addressWarning: !hasAddress ? this.t('core.orders.addressWarningMissing', 'Alıcı sokak veya şehir bilgisi eksik. Lütfen düzenleyin.') : undefined,
              iossNumber: item.iossNumber || '',
              isVatCollected: Boolean(item.isVatCollected || item.iossNumber),
              exportType: item.exportType || (item.countryCode === 'TR'
                ? this.t('core.orders.exportTypeDomestic', 'Yurtiçi')
                : this.t('core.orders.exportTypeMicroExport', 'Mikro İhracat (ETGB)')),
              orderDate: item.orderDate || '',
              status: isShipped ? 'shipped' : 'unfulfilled',
              currency: item.currency || 'USD',
              totalAmount: total,
              productCost: pCost,
              shippingCost: sCost,
              packagingCost: pkgCost,
              isCostMissing: (pCost + sCost + pkgCost) <= 0,
              netProfit: netProfit,
              profitMarginPercent: profitMargin,
              subtotalUsd: Number(item.subtotalUsd ?? 0),
              customerShippingUsd: Number(item.customerShippingUsd ?? 0),
              discountAmtUsd: Number(item.discountAmtUsd ?? 0),
              taxUsd: Number(item.taxUsd ?? 0),
              transactionFeeUsd: Number(item.transactionFeeUsd ?? 0),
              paymentFeeUsd: Number(item.paymentFeeUsd ?? 0),
              regulatoryFeeUsd: Number(item.regulatoryFeeUsd ?? 0),
              listingFeeUsd: Number(item.listingFeeUsd ?? 0),
              vatOnFeesUsd: Number(item.vatOnFeesUsd ?? 0),
              offsiteAdFeeUsd: Number(item.offsiteAdFeeUsd ?? 0),
              etsyTotalDeductionUsd: etsyDeduction,
              etsyNetPayoutUsd: etsyNetPayout,
              feeSource: item.feeSource || 'receipt_formula',
              packageSpecs: { widthCm, lengthCm, heightCm, weightKg, desi },
              invoicedWeightKg,
              gtipCode: rawGtip,
              gtipDescription: item.gtipDescription || gtipMatch?.description || '',
              items: orderItems.length > 0 ? orderItems : [
                {
                  id: `it-${item.receiptId}`,
                  title: this.t('core.orders.defaultOrderTitle', 'Etsy Siparişi'),
                  quantity: 1,
                  price: total,
                  sku: 'LIVE-SKU'
                }
              ],
              selectedCarrier: item.selectedCarrier || '',
              carrier: item.selectedCarrier || '',
              carrierServiceName: item.carrierServiceName || '',
              trackingCode: tracking,
              trackingNumber: tracking,
              barcodeNumber: tracking || String(item.receiptId),
              labelUrl: item.labelUrl || ''
            };
          });

          this.publishOrders(liveOrders);
          const selected = this.selectedOrderSubject.value;
          const firstOpen = liveOrders.find(order => order.status === 'unfulfilled');
          this.selectedOrderSubject.next(
            (selected && liveOrders.find(order => order.orderId === selected.orderId)) ||
            firstOpen ||
            liveOrders[0] ||
            null
          );
          for (const order of liveOrders) {
            if (this.isPlaceholderBuyerName(order.buyerName) || order.isAddressMissing) {
              this.hydrateBuyerInfo(order.orderId, shopId);
            }
          }
        },
        error: (err) => {
          this.ordersLoading = false;
          this.ordersLoadError = err?.error?.message || this.t('core.orders.ordersLoadError', 'Siparişler API’den yüklenemedi.');
          this.publishOrders([]);
          this.selectedOrderSubject.next(null);
        }
      });
  }

  private fallbackToCostAlerts(shopId: string): void {
    this.etsyApi.getUnfulfilledCostAlerts(shopId)
      .subscribe({
        next: (apiAlerts) => {
          this.ordersLoading = false;
          const liveOrders: OrderFulfillmentItem[] = (apiAlerts || []).map(a => ({
            orderId: a.orderId,
            orderNumber: `#${a.orderId}`,
            buyerName: this.t('core.orders.defaultOrderBuyerPrefix', `Etsy Siparişi #${a.orderId}`, { orderId: a.orderId }),
            buyerEmail: '',
            country: this.t('core.orders.defaultCountryUs', 'Amerika Birleşik Devletleri'),
            countryCode: 'US',
            city: '',
            addressSnippet: '',
            isAddressMissing: true,
            addressWarning: this.t('core.orders.addressWarningUseEdit', 'Alıcı teslimat adresi için lütfen Adres Düzenle düğmesini kullanın.'),
            exportType: this.t('core.orders.exportTypeMicroExport', 'Mikro İhracat (ETGB)'),
            orderDate: a.createdAt || '',
            status: 'unfulfilled',
            currency: a.currency || 'USD',
            totalAmount: a.orderTotal || 0,
            productCost: a.productCost || 0,
            shippingCost: a.shippingCost || 0,
            isCostMissing: (a.productCost || 0) <= 0 || (a.shippingCost || 0) <= 0,
            netProfit: Number(((a.orderTotal || 0) - ((a.productCost || 0) + (a.shippingCost || 0) + ((a.orderTotal || 0) * 0.095))).toFixed(2)),
            profitMarginPercent: a.orderTotal > 0 ? Number(((((a.orderTotal || 0) - ((a.productCost || 0) + (a.shippingCost || 0))) / a.orderTotal) * 100).toFixed(1)) : 0,
            packageSpecs: { widthCm: 15, lengthCm: 20, heightCm: 10, weightKg: 0.4, desi: 0.6 },
            invoicedWeightKg: 0.4,
            gtipCode: '',
            gtipDescription: '',
            items: [
              {
                id: `it-${a.orderId}`,
                title: a.reason || this.t('core.orders.defaultOrderDetail', 'Sipariş ayrıntısı'),
                quantity: 1,
                price: a.orderTotal || 0,
                sku: 'LIVE-SKU'
              }
            ]
          }));

          this.publishOrders(liveOrders);
          const selected = this.selectedOrderSubject.value;
          this.selectedOrderSubject.next((selected && liveOrders.find(order => order.orderId === selected.orderId)) || liveOrders[0] || null);
          for (const order of liveOrders) {
            this.hydrateBuyerInfo(order.orderId, shopId);
          }
        },
        error: () => {
          this.ordersLoading = false;
          this.ordersLoadError = this.t('core.orders.ordersLoadError', 'Siparişler API’den yüklenemedi.');
          this.ordersSubject.next([]);
          this.selectedOrderSubject.next(null);
        }
      });
  }

  public hydrateBuyerInfo(orderId: string, shopId?: string): void {
    const sId = shopId || this.etsyApi.activeShopId();
    const rId = Number(orderId);
    if (!rId) return;

    this.etsyApi.getReceiptDetail(rId, sId).subscribe({
      next: (res: OrderReceiptAddressWire) => {
        const data = res?.data || res;
        if (!data || !data.buyerName) return;
        const cleanName = String(data.buyerName).trim();
        if (this.isPlaceholderBuyerName(cleanName)) return;

        const currentList = this.ordersSubject.value;
        const updatedList = currentList.map(order => {
          if (order.orderId === orderId) {
            const hasAddress = Boolean(
              (data.streetAddress && data.streetAddress.trim().length > 0) ||
              (order.streetAddress && order.streetAddress.trim().length > 0)
            );
            const addressParts = [
              data.streetAddress || order.streetAddress,
              data.secondAddress || order.secondAddress,
              data.city || order.city,
              data.state || order.state,
              data.postalCode || order.postalCode,
              data.countryName || order.country
            ].filter(Boolean);

            const hydratedItems = Array.isArray(data.items) && data.items.length > 0
              ? data.items.map((it, idx) => ({
                  id: it.id || `it-${orderId}-${idx}`,
                  title: it.title || order.items[idx]?.title || this.t('core.orders.defaultProductTitle', 'Etsy Ürünü'),
                  quantity: it.quantity || order.items[idx]?.quantity || 1,
                  price: it.price ?? order.items[idx]?.price ?? 0,
                  sku: it.sku || order.items[idx]?.sku || `SKU-${it.listingId || orderId}`,
                  imageUrl: it.imageUrl || order.items[idx]?.imageUrl || ''
                }))
              : order.items;

            const rawHydratedStatus = String(data.status || '').trim().toLowerCase();
            const hydratedStatus = (rawHydratedStatus === 'shipped' || rawHydratedStatus === 'completed' || data.wasShipped)
              ? 'shipped'
              : order.status;

            return {
              ...order,
              buyerName: cleanName,
              buyerEmail: data.buyerEmail || order.buyerEmail,
              phone: data.phone || order.phone,
              streetAddress: data.streetAddress || order.streetAddress,
              secondAddress: data.secondAddress || order.secondAddress,
              city: data.city || order.city,
              state: data.state || order.state,
              postalCode: data.postalCode || order.postalCode,
              country: data.countryName || order.country,
              countryCode: data.countryCode || order.countryCode,
              addressSnippet: addressParts.join(', '),
              isAddressMissing: !hasAddress,
              addressWarning: !hasAddress ? this.t('core.orders.addressWarningMissing', 'Alıcı sokak veya şehir bilgisi eksik. Lütfen düzenleyin.') : undefined,
              items: hydratedItems,
              status: hydratedStatus
            };
          }
          return order;
        });

        this.ordersSubject.next(updatedList);
        const selected = this.selectedOrderSubject.value;
        if (selected && selected.orderId === orderId) {
          const updatedSelected = updatedList.find(o => o.orderId === orderId);
          if (updatedSelected) this.selectedOrderSubject.next(updatedSelected);
        }
      },
      error: () => {
        // İkincil fallback: veritabanı adres servisini dene
        this.etsyApi.getOrderAddress(rId).subscribe({
          next: (addrRes: OrderReceiptAddressWire) => {
            const addr = addrRes?.data || addrRes;
            if (!addr || !addr.buyerName) return;
            const cleanName = String(addr.buyerName).trim();
            if (this.isPlaceholderBuyerName(cleanName)) return;

            const currentList = this.ordersSubject.value;
            const updatedList = currentList.map(order => {
              if (order.orderId === orderId) {
                return {
                  ...order,
                  buyerName: cleanName,
                  streetAddress: addr.streetAddress || order.streetAddress,
                  city: addr.city || order.city,
                  state: addr.state || order.state,
                  postalCode: addr.postalCode || order.postalCode,
                  country: addr.countryName || order.country
                };
              }
              return order;
            });
            this.ordersSubject.next(updatedList);
          }
        });
      }
    });
  }

  public executeCreateShipment(payload: {
    receiptId: number;
    carrierKey: string;
    serviceCode: string;
    serviceType?: string;
    subCarrier?: string;
    weightKg: number;
    widthCm: number;
    lengthCm: number;
    heightCm: number;
    hsCode?: string;
    cargoPrice?: number;
    declaredValueUsd?: number;
    declaredQuantity?: number;
    notifyEtsy?: boolean;
    isDdp?: boolean;
            recipientAddress?: Record<string, unknown>;
  }): Observable<Record<string, unknown>> {
    const shopId = this.etsyApi.activeShopId();
    return this.etsyApi.createCarrierShipment({
      ...payload,
      shopId
    });
  }

  public getOrderAddress(receiptId: number): Observable<Record<string, unknown>> {
    return this.etsyApi.getOrderAddress(receiptId);
  }

  public updateOrderAddress(receiptId: number, address: Partial<OrderFulfillmentItem> & { countryName?: string }): Observable<Record<string, unknown>> {
    const resolvedCountry = (address.country || address.countryName || '').trim();
    const resolvedCountryCode = (address.countryCode || '').trim().toUpperCase();

    const list = this.ordersSubject.value.map(o => {
      if (String(o.orderId) === String(receiptId)) {
        const finalCountry = resolvedCountry || o.country || '';
        const finalCountryCode = resolvedCountryCode || o.countryCode || '';
        const updated: OrderFulfillmentItem & { countryName?: string } = {
          ...o,
          ...address,
          country: finalCountry,
          countryName: finalCountry,
          countryCode: finalCountryCode
        };
        const hasAddress = Boolean(
          updated.streetAddress && updated.streetAddress.trim().length > 0 &&
          updated.city && updated.city.trim().length > 0
        );
        updated.isAddressMissing = !hasAddress;
        if (hasAddress) {
          updated.addressWarning = undefined;
        }
        const addressParts = [
          updated.streetAddress,
          updated.secondAddress,
          updated.city,
          updated.state,
          updated.postalCode,
          finalCountry || finalCountryCode
        ].filter(p => Boolean(p && String(p).trim().length > 0));
        updated.formattedAddress = addressParts.join(', ');
        updated.addressSnippet = addressParts.join(', ');
        return updated;
      }
      return o;
    });

    this.ordersSubject.next(list);
    const selected = list.find(o => String(o.orderId) === String(receiptId));
    if (selected) this.selectedOrderSubject.next(selected);

    const finalCountry = resolvedCountry || selected?.country || '';
    const finalCountryCode = resolvedCountryCode || selected?.countryCode || '';

    const payload = {
      receiptId,
      buyerName: (address.buyerName ?? selected?.buyerName ?? '').trim(),
      buyerEmail: (address.buyerEmail ?? selected?.buyerEmail ?? '').trim(),
      phone: (address.phone ?? selected?.phone ?? '').trim(),
      streetAddress: (address.streetAddress ?? selected?.streetAddress ?? '').trim(),
      secondAddress: (address.secondAddress ?? selected?.secondAddress ?? '').trim(),
      city: (address.city ?? selected?.city ?? '').trim(),
      state: (address.state ?? selected?.state ?? '').trim(),
      postalCode: (address.postalCode ?? selected?.postalCode ?? '').trim(),
      country: finalCountry,
      countryName: finalCountry,
      countryCode: finalCountryCode,
      iossNumber: (address.iossNumber ?? selected?.iossNumber ?? '').trim(),
      gtipCode: selected?.gtipCode || '',
      selectedCarrier: selected?.selectedCarrier || '',
      carrierServiceName: selected?.carrierServiceName || '',
      trackingCode: selected?.trackingCode || '',
      labelUrl: selected?.labelUrl || '',
      productCostUsd: selected?.productCost ?? 0,
      shippingCostUsd: selected?.shippingCost ?? 0,
      weightKg: selected?.packageSpecs?.weightKg ?? 0.4,
      widthCm: selected?.packageSpecs?.widthCm ?? 15,
      lengthCm: selected?.packageSpecs?.lengthCm ?? 20,
      heightCm: selected?.packageSpecs?.heightCm ?? 10
    };

    return this.etsyApi.saveOrderAddress(receiptId, payload);
  }

  public aiParseAddress(rawAddress: string): Observable<Record<string, unknown>> {
    return this.etsyApi.aiParseAddress(rawAddress);
  }

  public uploadOrdersCsv(file: File): Observable<Record<string, unknown>> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    return this.etsyApi.uploadOrdersCsv(formData);
  }

  public selectOrder(order: OrderFulfillmentItem): void {
    this.selectedOrderSubject.next(order);
  }

  public updateOrderGtip(orderId: string, gtipCode: string, gtipDesc?: string): void {
    const list = this.ordersSubject.value.map(o => {
      if (o.orderId === orderId) {
        return { ...o, gtipCode, gtipDescription: gtipDesc || o.gtipDescription };
      }
      return o;
    });
    this.ordersSubject.next(list);
    const updated = list.find(o => o.orderId === orderId);
    if (updated) this.selectedOrderSubject.next(updated);
  }

  public updatePackageSpecs(orderId: string, specs: PackageSpecs): void {
    const desi = Number(((specs.widthCm * specs.lengthCm * specs.heightCm) / 5000).toFixed(2));
    const invoicedWeight = Math.max(desi, specs.weightKg);

    const list = this.ordersSubject.value.map(o => {
      if (o.orderId === orderId) {
        return {
          ...o,
          packageSpecs: { ...specs, desi },
          invoicedWeightKg: Number(invoicedWeight.toFixed(2))
        };
      }
      return o;
    });
    this.ordersSubject.next(list);
    const updated = list.find(o => o.orderId === orderId);
    if (updated) this.selectedOrderSubject.next(updated);
  }

  public updateOrderCosts(orderId: string, productCost: number, shippingCost: number, packagingCost: number = 0): Observable<boolean> {
    const orders = this.ordersSubject.value.map(order => {
      if (order.orderId === orderId) {
        const isCostMissing = (productCost + shippingCost + packagingCost) <= 0;
        const etsyDeduction = order.etsyTotalDeductionUsd !== undefined && order.etsyTotalDeductionUsd !== null
          ? Number(order.etsyTotalDeductionUsd)
          : Number((order.totalAmount * 0.16).toFixed(2));
        const totalCosts = productCost + shippingCost + packagingCost + etsyDeduction;
        const netProfit = Number((order.totalAmount - totalCosts).toFixed(2));
        const profitMarginPercent = order.totalAmount > 0 
          ? Number(((netProfit / order.totalAmount) * 100).toFixed(1)) 
          : 0;

        return {
          ...order,
          productCost,
          shippingCost,
          packagingCost,
          isCostMissing,
          netProfit,
          profitMarginPercent
        };
      }
      return order;
    });

    this.ordersSubject.next(orders);
    const updated = orders.find(o => o.orderId === orderId);
    if (updated) {
      this.selectedOrderSubject.next(updated);
      return new Observable<boolean>(observer => {
        this.persistOrderFulfillmentMeta(updated).subscribe({
          next: () => {
            observer.next(true);
            observer.complete();
          },
          error: () => {
            observer.next(false);
            observer.complete();
          }
        });
      });
    }
    return of(true);
  }

  public persistOrderFulfillmentMeta(order: OrderFulfillmentItem): Observable<Record<string, unknown>> {
    const receiptId = Number(String(order.orderId).replace(/\D/g, ''));
    if (!receiptId || receiptId <= 0) {
      return of({ success: false });
    }
    const payload = {
      receiptId,
      buyerName: order.buyerName || '',
      buyerEmail: order.buyerEmail || '',
      phone: order.phone || '',
      streetAddress: order.streetAddress || '',
      secondAddress: order.secondAddress || '',
      city: order.city || '',
      state: order.state || '',
      postalCode: order.postalCode || '',
      countryCode: order.countryCode || 'US',
      countryName: order.country || '',
      iossNumber: order.iossNumber || '',
      productCostUsd: Number(order.productCost || 0),
      shippingCostUsd: Number(order.shippingCost || 0),
      packagingCostUsd: Number(order.packagingCost || 0),
      weightKg: Number(order.packageSpecs?.weightKg || 0.4),
      widthCm: Number(order.packageSpecs?.widthCm || 15),
      lengthCm: Number(order.packageSpecs?.lengthCm || 20),
      heightCm: Number(order.packageSpecs?.heightCm || 10),
      gtipCode: order.gtipCode || '',
      selectedCarrier: order.selectedCarrier || '',
      carrierServiceName: order.carrierServiceName || '',
      trackingCode: order.trackingNumber || order.trackingCode || '',
      labelUrl: order.labelUrl || ''
    };
    return this.etsyApi.saveOrderFulfillmentMeta(receiptId, payload);
  }

  public fulfillOrder(orderId: string, carrierKey: string, carrierName: string, trackingCode: string, barcodeNumber?: string): Observable<boolean> {
    const orders = this.ordersSubject.value.map(order => {
      if (order.orderId === orderId) {
        return {
          ...order,
          status: 'shipped' as const,
          selectedCarrier: carrierKey,
          carrier: carrierName,
          carrierServiceName: carrierName,
          trackingCode: trackingCode.trim(),
          trackingNumber: trackingCode.trim(),
          barcodeNumber: barcodeNumber || order.barcodeNumber || trackingCode.trim(),
          shippedAt: new Date().toISOString()
        };
      }
      return order;
    });

    this.ordersSubject.next(orders);
    const updated = orders.find(o => o.orderId === orderId);
    if (updated) {
      this.selectedOrderSubject.next(updated);
      this.persistOrderFulfillmentMeta(updated).subscribe({ next: () => {}, error: () => {} });
    }
    return of(true);
  }

  public fetchLiveCarrierQuotes(
    specs: PackageSpecs,
    countryCode: string,
    usdTryRate: number,
    postalCode?: string,
    city?: string,
    state?: string,
    customsOptions?: { hsCode?: string; declaredValueUsd?: number; quantity?: number; iossNumber?: string }
  ): Observable<{ quotes: CarrierQuote[]; warningMessage?: string }> {
    const logoMap: Record<string, string> = {
      aras: 'assets/shipping/aras_global.png',
      shipentegra: 'assets/shipping/shipentegra.jpg',
      navlungo: 'assets/shipping/navlungo.png',
      shiptomore: 'assets/shipping/shiptomore.png'
    };

    const rate = usdTryRate > 0 ? usdTryRate : 36.25;
    const cleanHsCode = (customsOptions?.hsCode || '3926909990').trim();
    const declaredValueUsd = Number(((customsOptions?.declaredValueUsd ?? 1.0) > 0 ? (customsOptions?.declaredValueUsd ?? 1.0) : 1.0).toFixed(2));
    const quantity = Math.max(1, Math.round(customsOptions?.quantity ?? 1));

    return new Observable(observer => {
      this.etsyApi.getCarrierQuotes({
        countryCode: countryCode || 'US',
        postalCode: postalCode || '10001',
        city: city || '',
        state: state || '',
        weightKg: specs.weightKg || 0.4,
        widthCm: specs.widthCm || 15,
        lengthCm: specs.lengthCm || 20,
        heightCm: specs.heightCm || 10,
        usdTryRate: rate,
        hsCode: cleanHsCode || undefined,
        declaredValueUsd,
        quantity,
        iossNumber: customsOptions?.iossNumber?.trim() || undefined
      }).subscribe({
        next: (resp) => {
          const rawQuotes = resp?.quotes || [];
          if (rawQuotes.length === 0) {
            observer.next({
              quotes: this.calculateCarrierQuotes(specs, countryCode, rate, customsOptions),
              warningMessage: resp?.warningMessage
            });
            observer.complete();
            return;
          }

          const mapped: CarrierQuote[] = rawQuotes.map((q: any, idx: number) => {
            const hasBreakdown = Boolean(q.hasDetailedBreakdown) || q.carrierKey === 'shipentegra' || q.carrierKey === 'navlungo';
            const hasCustoms = Boolean(q.hasCustomsBreakdown) || q.fastCustomsPaymentUsd !== undefined || hasBreakdown;
            const priceUsd = Number(q.priceUsd || 0);
            const priceTry = Number(q.priceTry || 0);

            const quote: CarrierQuote = {
              quoteId: q.serviceCode || `${q.carrierKey}-${idx}`,
              carrierKey: q.carrierKey,
              carrierName: q.carrierName,
              serviceType: q.serviceType,
              serviceCode: q.serviceCode,
              subCarrier: q.subCarrier || q.carrierName,
              logoUrl: logoMap[q.carrierKey] || 'assets/shipping/shipentegra.jpg',
              estimatedDays: q.estimatedDays || this.t('core.orders.estimatedDaysBusiness', '3-6 iş günü', { range: '3-6' }),
              priceUsd,
              priceTry,
              isRecommended: Boolean(q.isRecommended),
              isLowestPrice: Boolean(q.isLowestPrice),
              isLive: Boolean(q.isLive),
              quoteSourceBadge: q.quoteSourceBadge || (q.isLive
                ? this.t('core.orders.quoteSourceLive', 'Canlı teklif')
                : this.t('core.orders.quoteSourceEstimated', 'Tahmini tarife')),
              notes: q.notes,
              hasDetailedBreakdown: hasBreakdown,
              hasCustomsBreakdown: hasCustoms,
              customsSourceBadge: q.customsSourceBadge || undefined,
              carrierProcessingFeeLabel: q.carrierProcessingFeeLabel || undefined,
              carrierProcessingFeeListUsd: q.carrierProcessingFeeListUsd != null ? Number(q.carrierProcessingFeeListUsd) : undefined,
              billableWeightKg: q.billableWeightKg != null ? Number(q.billableWeightKg) : undefined,
              unDiscountedPriceUsd: q.unDiscountedPriceUsd != null ? Number(q.unDiscountedPriceUsd) : undefined,
              discountRatePercent: q.discountRatePercent != null ? Number(q.discountRatePercent) : undefined,
              grandTotalUsd: hasCustoms && q.grandTotalUsd != null ? Number(q.grandTotalUsd) : priceUsd,
              grandTotalTry: hasCustoms && q.grandTotalTry != null ? Number(q.grandTotalTry) : priceTry
            };

            if (hasBreakdown) {
              quote.baseCargoPriceUsd = q.baseCargoPriceUsd != null ? Number(q.baseCargoPriceUsd) : undefined;
              quote.fuelCostUsd = q.fuelCostUsd != null ? Number(q.fuelCostUsd) : undefined;
              quote.fuelMultiplierPercent = q.fuelMultiplierPercent != null ? Number(q.fuelMultiplierPercent) : undefined;
              quote.additionalFeeUsd = q.additionalFeeUsd != null ? Number(q.additionalFeeUsd) : undefined;
              quote.additionalFeeDescription = q.additionalFeeDescription || undefined;
              quote.discountedFreightUsd = q.discountedFreightUsd != null ? Number(q.discountedFreightUsd) : undefined;
              quote.pricingTemplate = q.pricingTemplate || undefined;
              quote.returnPolicyNote = q.returnPolicyNote || undefined;
              quote.insuranceNote = q.insuranceNote || undefined;
            }

            if (hasCustoms) {
              quote.declaredValueUsd = q.declaredValueUsd != null ? Number(q.declaredValueUsd) : declaredValueUsd;
              quote.hsCode = q.hsCode || cleanHsCode;
              quote.generalDutyUsd = q.generalDutyUsd != null ? Number(q.generalDutyUsd) : undefined;
              quote.generalDutyRatePercent = q.generalDutyRatePercent != null ? Number(q.generalDutyRatePercent) : undefined;
              quote.additionalDutyUsd = q.additionalDutyUsd != null ? Number(q.additionalDutyUsd) : undefined;
              quote.additionalDutyRatePercent = q.additionalDutyRatePercent != null ? Number(q.additionalDutyRatePercent) : undefined;
              quote.additionalDutyHtsCode = q.additionalDutyHtsCode || undefined;
              quote.taxAndDutySubtotalUsd = q.taxAndDutySubtotalUsd != null ? Number(q.taxAndDutySubtotalUsd) : undefined;
              quote.carrierProcessingFeeUsd = q.carrierProcessingFeeUsd != null ? Number(q.carrierProcessingFeeUsd) : undefined;
              quote.fastCustomsPaymentUsd = q.fastCustomsPaymentUsd != null ? Number(q.fastCustomsPaymentUsd) : undefined;
              quote.fastCustomsPaymentTry = q.fastCustomsPaymentTry != null ? Number(q.fastCustomsPaymentTry) : undefined;
              quote.discountedGrandTotalUsd = q.discountedGrandTotalUsd != null ? Number(q.discountedGrandTotalUsd) : undefined;
            }

            return quote;
          });

          observer.next({
            quotes: mapped,
            warningMessage: resp?.warningMessage
          });
          observer.complete();
        },
        error: () => {
          observer.next({
            quotes: this.calculateCarrierQuotes(specs, countryCode, rate, customsOptions)
          });
          observer.complete();
        }
      });
    });
  }

  private estimateCustomsRates(countryCode: string, hsCode: string): {
    generalRatePercent: number;
    additionalRatePercent: number;
    additionalHtsCode?: string;
  } {
    const cleanCountry = (countryCode || 'US').trim().toUpperCase();
    const digits = (hsCode || '').replace(/\D/g, '');
    const isEuOrUk = ['DE', 'FR', 'IT', 'ES', 'NL', 'BE', 'AT', 'PL', 'SE', 'DK', 'FI', 'GB', 'UK'].includes(cleanCountry);

    if (cleanCountry === 'US') {
      const additionalRatePercent = 12.5;
      const additionalHtsCode = '99030579';
      if (digits.startsWith('3926')) return { generalRatePercent: 5.3, additionalRatePercent, additionalHtsCode };
      if (digits.startsWith('9503')) return { generalRatePercent: 0, additionalRatePercent, additionalHtsCode };
      if (digits.startsWith('7117')) return { generalRatePercent: 11.0, additionalRatePercent, additionalHtsCode };
      if (digits.startsWith('6109') || digits.startsWith('61') || digits.startsWith('62') || digits.startsWith('63')) return { generalRatePercent: 16.5, additionalRatePercent, additionalHtsCode };
      if (digits.startsWith('6912')) return { generalRatePercent: 9.8, additionalRatePercent, additionalHtsCode };
      if (digits.startsWith('4420')) return { generalRatePercent: 3.2, additionalRatePercent, additionalHtsCode };
      if (digits.startsWith('4202')) return { generalRatePercent: 17.6, additionalRatePercent, additionalHtsCode };
      return { generalRatePercent: 5.3, additionalRatePercent, additionalHtsCode };
    }

    if (isEuOrUk) {
      return { generalRatePercent: 20.0, additionalRatePercent: 0 };
    }
    return { generalRatePercent: 10.0, additionalRatePercent: 0 };
  }

  /**
   * Taşıyıcı fark etmeksizin sadece gümrük vergisi + taşıyıcı DDP işlem bedeli alanlarını hesaplar.
   */
  private withCustomsOnlyBreakdown(
    quote: CarrierQuote,
    usdTryRate: number,
    countryCode: string,
    hsCode: string,
    declaredValueUsd: number,
    carrierProcessingFeeUsd: number,
    carrierProcessingFeeLabel?: string,
    carrierProcessingFeeListUsd?: number,
    customsSourceBadge?: string
  ): CarrierQuote {
    const resolvedProcessingLabel = carrierProcessingFeeLabel ?? this.t('core.orders.carrierProcessingFee', 'Taşıyıcı İşlem Bedeli');
    const resolvedCustomsBadge = customsSourceBadge ?? this.t('core.orders.ddpCustomsTariff', 'DDP Gümrük Tarifesi');
    const round2 = (n: number) => Number(n.toFixed(2));
    const rates = this.estimateCustomsRates(countryCode, hsCode);
    const generalDutyUsd = round2(declaredValueUsd * (rates.generalRatePercent / 100));
    const additionalDutyUsd = round2(declaredValueUsd * (rates.additionalRatePercent / 100));
    const taxAndDutySubtotalUsd = round2(generalDutyUsd + additionalDutyUsd);
    const fastCustomsPaymentUsd = round2(taxAndDutySubtotalUsd + carrierProcessingFeeUsd);
    const fastCustomsPaymentTry = round2(fastCustomsPaymentUsd * usdTryRate);
    const grandTotalUsd = round2(quote.priceUsd + fastCustomsPaymentUsd);
    const grandTotalTry = round2(grandTotalUsd * usdTryRate);

    return {
      ...quote,
      hasCustomsBreakdown: true,
      customsSourceBadge: resolvedCustomsBadge,
      carrierProcessingFeeLabel: resolvedProcessingLabel,
      carrierProcessingFeeListUsd,
      declaredValueUsd,
      hsCode,
      generalDutyUsd,
      generalDutyRatePercent: rates.generalRatePercent,
      additionalDutyUsd,
      additionalDutyRatePercent: rates.additionalRatePercent,
      additionalDutyHtsCode: rates.additionalHtsCode,
      taxAndDutySubtotalUsd,
      carrierProcessingFeeUsd: round2(carrierProcessingFeeUsd),
      fastCustomsPaymentUsd,
      fastCustomsPaymentTry,
      grandTotalUsd,
      grandTotalTry
    };
  }

  private withEstimatedBreakdowns(
    quote: CarrierQuote,
    usdTryRate: number,
    countryCode: string,
    hsCode: string,
    declaredValueUsd: number,
    fuelRate: number,
    additionalFeeUsd: number,
    carrierProcessingFeeUsd: number,
    additionalFeeDescription?: string,
    returnPolicyNote?: string,
    insuranceNote?: string
  ): CarrierQuote {
    const round2 = (n: number) => Number(n.toFixed(2));
    const clampedAdditional = Math.min(round2(additionalFeeUsd), round2(quote.priceUsd * 0.25));
    const freightMinusExtra = Math.max(0.01, round2(quote.priceUsd - clampedAdditional));
    const baseCargo = round2(freightMinusExtra / (1 + fuelRate));
    const fuelCost = round2(freightMinusExtra - baseCargo);
    const baseDiscount = round2(baseCargo * 0.04);
    const discountedFreight = round2(Math.max(0, quote.priceUsd - baseDiscount));

    const withCustoms = this.withCustomsOnlyBreakdown(
      quote,
      usdTryRate,
      countryCode,
      hsCode,
      declaredValueUsd,
      carrierProcessingFeeUsd,
      this.t('core.orders.carrierProcessingFee', 'Taşıyıcı İşlem Bedeli'),
      undefined,
      this.t('core.orders.estimatedCustomsTariff', 'Tahmini Gümrük Tarifesi')
    );
    const discountedGrandTotalUsd = round2(discountedFreight + (withCustoms.fastCustomsPaymentUsd ?? 0));

    return {
      ...withCustoms,
      hasDetailedBreakdown: true,
      baseCargoPriceUsd: baseCargo,
      fuelCostUsd: fuelCost,
      fuelMultiplierPercent: round2(fuelRate * 100),
      additionalFeeUsd: clampedAdditional > 0 ? clampedAdditional : 0,
      additionalFeeDescription: clampedAdditional > 0
        ? (additionalFeeDescription || this.t('core.orders.peakSeasonSurcharge', 'Yoğun sezon ek ücreti'))
        : undefined,
      discountedFreightUsd: discountedFreight,
      returnPolicyNote,
      insuranceNote,
      discountedGrandTotalUsd
    };
  }

  public calculateCarrierQuotes(
    specs: PackageSpecs,
    countryCode: string,
    usdTryRate: number,
    customsOptions?: { hsCode?: string; declaredValueUsd?: number; quantity?: number; iossNumber?: string }
  ): CarrierQuote[] {
    const rate = usdTryRate > 0 ? usdTryRate : 36.25;
    const desi = Number(((specs.widthCm * specs.lengthCm * specs.heightCm) / 5000).toFixed(2));
    const billable = Math.max(desi, specs.weightKg || 0.40);
    const weightStep = Math.max(1.0, Math.ceil(billable * 2.0) / 2.0);
    const extraUnits = Math.max(0, (weightStep - 1.0) / 0.5);
    const cleanCountry = (countryCode || 'US').trim().toUpperCase();
    const isEu = ['DE', 'FR', 'IT', 'ES', 'NL', 'BE', 'AT', 'PL', 'SE', 'DK', 'FI', 'GB', 'UK'].includes(cleanCountry);
    const hsCode = (customsOptions?.hsCode || '3926909990').trim();
    const unitDeclaredUsd = (customsOptions?.declaredValueUsd ?? 1.0) > 0 ? (customsOptions?.declaredValueUsd ?? 1.0) : 1.0;
    const quantity = Math.max(1, Math.round(customsOptions?.quantity ?? 1));
    const declaredValueUsd = Number((unitDeclaredUsd * quantity).toFixed(2));
    const standardDdpBadge = cleanCountry === 'US'
      ? this.t('core.orders.usTariffPlusDdp', 'ABD Tarife + Taşıyıcı DDP Ücreti')
      : this.t('core.orders.estimatedCustomsTariff', 'Tahmini Gümrük Tarifesi');
    const liveBadge = this.t('core.orders.quoteSourceLive', 'Canlı teklif');
    const estBadge = this.t('core.orders.quoteSourceEstimated', 'Tahmini tarife');
    const peakSurcharge = this.t('core.orders.peakSeasonSurcharge', 'Yoğun sezon ek ücreti');
    const peakSurchargeFull = this.t('core.orders.peakSeasonSurchargeFull', 'Yoğun Sezon Ek Ücreti (Peak Season Surcharge)');
    const ddpFeeWidect = this.t('core.orders.ddpFeeWidect', 'DDP Ücreti (Widect)');
    const ddpFeeExpress = this.t('core.orders.ddpFeeExpress', 'DDP Taşıyıcı İşlem Bedeli (Express)');
    const ddpFeeFedex = this.t('core.orders.ddpFeeFedex', 'DDP Taşıyıcı İşlem Bedeli (FedEx)');
    const navDdpWidect = this.t('core.orders.navlungoDdpWidect', 'Navlungo DDP Hizmeti (Widect)');
    const navDdpExpress = this.t('core.orders.navlungoDdpExpress', 'Navlungo DDP Hizmeti (Express)');
    const stmDdpTariff = this.t('core.orders.shiptomoreDdpTariff', 'Shiptomore DDP Tarife');

    const quotes: CarrierQuote[] = [];

    // ==========================================
    // 1. ARAS GLOBAL (2 TEKLİF)
    // ==========================================
    const isArasLive = this.isCarrierSessionLive('aras');
    let arasWidectUsd = Number((13.13 + (extraUnits * 2.40)).toFixed(2));
    let arasUpsUsd = Number((21.16 + (extraUnits * 3.80)).toFixed(2));
    if (isEu) {
      arasWidectUsd = Number((arasWidectUsd * 0.85).toFixed(2));
      arasUpsUsd = Number((arasUpsUsd * 0.90).toFixed(2));
    }

    quotes.push(this.withCustomsOnlyBreakdown({
      quoteId: 'aras-widect-eco',
      carrierKey: 'aras',
      carrierName: 'Aras Global',
      serviceType: 'Widect Eco Express',
      subCarrier: 'Widect',
      logoUrl: 'assets/shipping/aras_global.png',
      estimatedDays: this.t('core.orders.estimatedDaysCalendar', '7-10 Gün', { range: '7-10' }),
      priceUsd: arasWidectUsd,
      priceTry: Number((arasWidectUsd * rate).toFixed(2)),
      isRecommended: false,
      isLive: isArasLive,
      quoteSourceBadge: isArasLive ? liveBadge : estBadge,
      notes: isArasLive
        ? this.t('core.orders.arasWidectLiveNote', 'Canlı Aras Global API Fiyatlandırması (Widect Eco Express)')
        : this.t('core.orders.arasWidectEstNote', 'Tahmini tarife (Sözleşmeli Aras Hub)'),
      hasDetailedBreakdown: false,
      billableWeightKg: billable
    }, rate, cleanCountry, hsCode, declaredValueUsd, 0.45, ddpFeeWidect, undefined, standardDdpBadge));

    quotes.push(this.withCustomsOnlyBreakdown({
      quoteId: 'aras-ups-express',
      carrierKey: 'aras',
      carrierName: 'Aras Global',
      serviceType: 'UPS Express',
      subCarrier: 'UPS',
      logoUrl: 'assets/shipping/aras_global.png',
      estimatedDays: this.t('core.orders.estimatedDaysCalendar', '2-4 Gün', { range: '2-4' }),
      priceUsd: arasUpsUsd,
      priceTry: Number((arasUpsUsd * rate).toFixed(2)),
      isRecommended: false,
      isLive: isArasLive,
      quoteSourceBadge: isArasLive ? liveBadge : estBadge,
      notes: isArasLive
        ? this.t('core.orders.arasUpsLiveNote', 'Canlı Aras Global API Fiyatlandırması (UPS Express)')
        : this.t('core.orders.arasUpsEstNote', 'Hızlı UPS Hattı & Doğrudan Teslimat'),
      hasDetailedBreakdown: false,
      billableWeightKg: billable
    }, rate, cleanCountry, hsCode, declaredValueUsd, 1.45, ddpFeeExpress, undefined, standardDdpBadge));

    // ==========================================
    // 2. SHIPENTEGRA (6 TEKLİF)
    // ==========================================
    const isShipEntegraLive = this.isCarrierSessionLive('shipentegra');
    let seEkoPlus = Number((12.96 + (extraUnits * 2.10)).toFixed(2));
    let seSmartExpress = Number((19.01 + (extraUnits * 2.80)).toFixed(2));
    const seWidect = Number((19.55 + (extraUnits * 2.90)).toFixed(2));
    const seExpedited = Number((22.40 + (extraUnits * 3.10)).toFixed(2));
    const seExpress = Number((24.80 + (extraUnits * 3.30)).toFixed(2));
    const seUpsExpress = Number((28.50 + (extraUnits * 3.60)).toFixed(2));

    if (isEu) {
      seEkoPlus = Number((seEkoPlus * 0.90).toFixed(2));
      seSmartExpress = Number((seSmartExpress * 0.90).toFixed(2));
    }

    const freeUsReturn = this.t('core.orders.freeUsReturn', 'Amerika içi geri iade ücretsiz');
    const insuredUpTo100 = this.t('core.orders.insuredUpTo100', "100 $'a kadar sigortalı");

    quotes.push(this.withEstimatedBreakdowns({
      quoteId: 'se-eko-plus',
      carrierKey: 'shipentegra',
      carrierName: 'ShipEntegra',
      serviceCode: 'shipentegra-amerika-eko-plus',
      serviceType: 'Amerika Eko Plus',
      subCarrier: 'ShipEntegra',
      logoUrl: 'assets/shipping/shipentegra.jpg',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '3-6 iş günü', { range: '3-6' }),
      priceUsd: seEkoPlus,
      priceTry: Number((seEkoPlus * rate).toFixed(2)),
      isRecommended: false,
      isLowestPrice: true,
      isLive: isShipEntegraLive,
      quoteSourceBadge: isShipEntegraLive ? liveBadge : estBadge,
      notes: freeUsReturn
    }, rate, cleanCountry, hsCode, declaredValueUsd, 0.25, 0.65, 1.45, peakSurcharge, freeUsReturn));

    quotes.push(this.withEstimatedBreakdowns({
      quoteId: 'se-smart-express',
      carrierKey: 'shipentegra',
      carrierName: 'ShipEntegra',
      serviceCode: 'shipentegra-smart-express',
      serviceType: 'Smart Express',
      subCarrier: 'ShipEntegra',
      logoUrl: 'assets/shipping/shipentegra.jpg',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '2-5 iş günü', { range: '2-5' }),
      priceUsd: seSmartExpress,
      priceTry: Number((seSmartExpress * rate).toFixed(2)),
      isRecommended: false,
      isLive: isShipEntegraLive,
      quoteSourceBadge: isShipEntegraLive ? liveBadge : estBadge,
      notes: insuredUpTo100
    }, rate, cleanCountry, hsCode, declaredValueUsd, 0.28, 0.85, 0.50, peakSurcharge, undefined, insuredUpTo100));

    quotes.push(this.withEstimatedBreakdowns({
      quoteId: 'se-widect',
      carrierKey: 'shipentegra',
      carrierName: 'ShipEntegra',
      serviceCode: 'shipentegra-widect',
      serviceType: 'Widect',
      subCarrier: 'ShipEntegra',
      logoUrl: 'assets/shipping/shipentegra.jpg',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '4-9 iş günü', { range: '4-9' }),
      priceUsd: seWidect,
      priceTry: Number((seWidect * rate).toFixed(2)),
      isRecommended: false,
      isLive: isShipEntegraLive,
      quoteSourceBadge: isShipEntegraLive ? liveBadge : estBadge
    }, rate, cleanCountry, hsCode, declaredValueUsd, 0.24, 0.50, 1.45, peakSurcharge));

    quotes.push(this.withEstimatedBreakdowns({
      quoteId: 'se-expedited',
      carrierKey: 'shipentegra',
      carrierName: 'ShipEntegra',
      serviceCode: 'shipentegra-expedited',
      serviceType: 'Expedited',
      subCarrier: 'ShipEntegra',
      logoUrl: 'assets/shipping/shipentegra.jpg',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '3-5 iş günü', { range: '3-5' }),
      priceUsd: seExpedited,
      priceTry: Number((seExpedited * rate).toFixed(2)),
      isRecommended: false,
      isLive: isShipEntegraLive,
      quoteSourceBadge: isShipEntegraLive ? liveBadge : estBadge
    }, rate, cleanCountry, hsCode, declaredValueUsd, 0.29, 0.95, 0.50, peakSurcharge));

    quotes.push(this.withEstimatedBreakdowns({
      quoteId: 'se-express',
      carrierKey: 'shipentegra',
      carrierName: 'ShipEntegra',
      serviceCode: 'shipentegra-express',
      serviceType: 'Express',
      subCarrier: 'ShipEntegra',
      logoUrl: 'assets/shipping/shipentegra.jpg',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '2-4 iş günü', { range: '2-4' }),
      priceUsd: seExpress,
      priceTry: Number((seExpress * rate).toFixed(2)),
      isRecommended: false,
      isLive: isShipEntegraLive,
      quoteSourceBadge: isShipEntegraLive ? liveBadge : estBadge
    }, rate, cleanCountry, hsCode, declaredValueUsd, 0.30, 1.05, 0.50, peakSurcharge));

    quotes.push(this.withEstimatedBreakdowns({
      quoteId: 'se-ups-express',
      carrierKey: 'shipentegra',
      carrierName: 'ShipEntegra',
      serviceCode: 'shipentegra-ups-express',
      serviceType: 'Ups Express',
      subCarrier: 'ShipEntegra',
      logoUrl: 'assets/shipping/shipentegra.jpg',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '1-4 iş günü', { range: '1-4' }),
      priceUsd: seUpsExpress,
      priceTry: Number((seUpsExpress * rate).toFixed(2)),
      isRecommended: false,
      isLive: isShipEntegraLive,
      quoteSourceBadge: isShipEntegraLive ? liveBadge : estBadge
    }, rate, cleanCountry, hsCode, declaredValueUsd, 0.30, 1.05, 0.50, peakSurcharge));

    // ==========================================
    // 3. NAVLUNGO (4 TEKLİF — ÜYE PORTALI KALİBRASYONLU KIRILIM + DDP ÜCRETİ)
    // ==========================================
    const isNavlungoLive = this.isCarrierSessionLive('navlungo');
    const b = billable;
    const navCountryMult = cleanCountry === 'CA' ? 1.08 : (isEu ? 0.92 : 1.00);
    const navWidect = Number(((11.728 + (b * 7.17)) * navCountryMult).toFixed(2));
    const navFedEx = Number(((18.616 + (b * 4.39)) * navCountryMult).toFixed(2));
    const navUpsExpress = Number(((29.068 + (b * 9.62)) * navCountryMult).toFixed(2));
    const navUpsSaver = Number(((34.48 + (b * 8.75)) * navCountryMult).toFixed(2));
    const navWidectPeak = 2.00;
    const navExpPeak = 1.00;
    const navWidectBase = Number(Math.max(0, navWidect - navWidectPeak).toFixed(2));
    const navFedExBase = Number(Math.max(0, navFedEx - navExpPeak).toFixed(2));
    const navUpsExpressFuel = Number(Math.min(Math.max(0, navUpsExpress - navExpPeak), (9.922 + (b * 3.13)) * navCountryMult).toFixed(2));
    const navUpsExpressBase = Number(Math.max(0, navUpsExpress - navExpPeak - navUpsExpressFuel).toFixed(2));
    const navUpsSaverFuel = Number(Math.min(Math.max(0, navUpsSaver - navExpPeak), (11.776 + (b * 2.84)) * navCountryMult).toFixed(2));
    const navUpsSaverBase = Number(Math.max(0, navUpsSaver - navExpPeak - navUpsSaverFuel).toFixed(2));
    const navWidectDdpFee = b < 1.0 ? 0.49 : 1.50;
    const navExpressDdpFee = 4.50;
    const navDdpBadge = 'Navlungo valueAddedServices (DDP)';
    const navReturnNote = this.t('core.orders.navlungoReturnNote', 'DDP/DDU Seçilebilir · ABD & AB gönderilerinde gümrük peşin ödenebilir');
    const navEarlyTracking = this.t('core.orders.navlungoEarlyTracking', 'Erken Takip No Aktif (Navlungo)');
    const navOptInsurance = this.t('core.orders.navlungoOptInsurance', 'Opsiyonel Sigorta: $3.00');
    const navPremiumTracking = this.t('core.orders.navlungoPremiumTracking', 'Premium Takip: $5.00 · İmzalı Teslimat: $5.00');

    quotes.push(this.withCustomsOnlyBreakdown({
      quoteId: 'nav-widect',
      carrierKey: 'navlungo',
      carrierName: 'Navlungo',
      serviceCode: 'nav-widect',
      serviceType: 'Widect',
      subCarrier: 'Widect',
      logoUrl: 'assets/shipping/navlungo.png',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '3-7 iş günü', { range: '3-7' }),
      priceUsd: navWidect,
      priceTry: Number((navWidect * rate).toFixed(2)),
      isRecommended: false,
      isLive: isNavlungoLive,
      quoteSourceBadge: isNavlungoLive ? liveBadge : estBadge,
      hasDetailedBreakdown: true,
      billableWeightKg: billable,
      baseCargoPriceUsd: navWidectBase,
      fuelCostUsd: 0,
      fuelMultiplierPercent: 0,
      additionalFeeUsd: navWidectPeak,
      additionalFeeDescription: peakSurchargeFull,
      pricingTemplate: navEarlyTracking,
      insuranceNote: navOptInsurance,
      returnPolicyNote: navReturnNote
    }, rate, cleanCountry, hsCode, declaredValueUsd, navWidectDdpFee, navDdpWidect, undefined, navDdpBadge));

    quotes.push(this.withCustomsOnlyBreakdown({
      quoteId: 'nav-fedex',
      carrierKey: 'navlungo',
      carrierName: 'Navlungo',
      serviceCode: 'nav-fedex',
      serviceType: 'FedEx Express',
      subCarrier: 'FedEx',
      logoUrl: 'assets/shipping/navlungo.png',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '1-3 iş günü', { range: '1-3' }),
      priceUsd: navFedEx,
      priceTry: Number((navFedEx * rate).toFixed(2)),
      isRecommended: false,
      isLive: isNavlungoLive,
      quoteSourceBadge: isNavlungoLive ? liveBadge : estBadge,
      hasDetailedBreakdown: true,
      billableWeightKg: billable,
      baseCargoPriceUsd: navFedExBase,
      fuelCostUsd: 0,
      fuelMultiplierPercent: 0,
      additionalFeeUsd: navExpPeak,
      additionalFeeDescription: peakSurchargeFull,
      pricingTemplate: navEarlyTracking,
      insuranceNote: navPremiumTracking,
      returnPolicyNote: navReturnNote
    }, rate, cleanCountry, hsCode, declaredValueUsd, navExpressDdpFee, navDdpExpress, undefined, navDdpBadge));

    quotes.push(this.withCustomsOnlyBreakdown({
      quoteId: 'nav-ups-express',
      carrierKey: 'navlungo',
      carrierName: 'Navlungo',
      serviceCode: 'nav-ups-express',
      serviceType: 'UPS Express',
      subCarrier: 'UPS',
      logoUrl: 'assets/shipping/navlungo.png',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '1-3 iş günü', { range: '1-3' }),
      priceUsd: navUpsExpress,
      priceTry: Number((navUpsExpress * rate).toFixed(2)),
      isRecommended: false,
      isLive: isNavlungoLive,
      quoteSourceBadge: isNavlungoLive ? liveBadge : estBadge,
      hasDetailedBreakdown: true,
      billableWeightKg: billable,
      baseCargoPriceUsd: navUpsExpressBase,
      fuelCostUsd: navUpsExpressFuel,
      fuelMultiplierPercent: navUpsExpressBase > 0 ? Number(((navUpsExpressFuel / navUpsExpressBase) * 100).toFixed(2)) : 0,
      additionalFeeUsd: navExpPeak,
      additionalFeeDescription: peakSurchargeFull,
      pricingTemplate: navEarlyTracking,
      insuranceNote: navPremiumTracking,
      returnPolicyNote: navReturnNote
    }, rate, cleanCountry, hsCode, declaredValueUsd, navExpressDdpFee, navDdpExpress, undefined, navDdpBadge));

    quotes.push(this.withCustomsOnlyBreakdown({
      quoteId: 'nav-ups-saver',
      carrierKey: 'navlungo',
      carrierName: 'Navlungo',
      serviceCode: 'nav-ups-saver',
      serviceType: 'UPS Expedited',
      subCarrier: 'UPS',
      logoUrl: 'assets/shipping/navlungo.png',
      estimatedDays: this.t('core.orders.estimatedDaysBusiness', '1-3 iş günü', { range: '1-3' }),
      priceUsd: navUpsSaver,
      priceTry: Number((navUpsSaver * rate).toFixed(2)),
      isRecommended: false,
      isLive: isNavlungoLive,
      quoteSourceBadge: isNavlungoLive ? liveBadge : estBadge,
      hasDetailedBreakdown: true,
      billableWeightKg: billable,
      baseCargoPriceUsd: navUpsSaverBase,
      fuelCostUsd: navUpsSaverFuel,
      fuelMultiplierPercent: navUpsSaverBase > 0 ? Number(((navUpsSaverFuel / navUpsSaverBase) * 100).toFixed(2)) : 0,
      additionalFeeUsd: navExpPeak,
      additionalFeeDescription: peakSurchargeFull,
      pricingTemplate: navEarlyTracking,
      insuranceNote: navPremiumTracking,
      returnPolicyNote: navReturnNote
    }, rate, cleanCountry, hsCode, declaredValueUsd, navExpressDdpFee, navDdpExpress, undefined, navDdpBadge));

    // ==========================================
    // 4. SHIPTOMORE (2 TEKLİF: 1 CANLI, 1 TAHMİNİ)
    // ==========================================
    const isShiptomoreLive = this.isCarrierSessionLive('shiptomore');
    const stmDdp = Number((11.81 + (extraUnits * 1.50)).toFixed(2));
    const stmFedEx = Number((18.55 + (extraUnits * 2.20)).toFixed(2));

    quotes.push(this.withCustomsOnlyBreakdown({
      quoteId: 'stm-air-priority',
      carrierKey: 'shiptomore',
      carrierName: 'Shiptomore',
      serviceCode: 'widect:widect_standard',
      serviceType: 'Air Priority',
      subCarrier: 'Widect',
      logoUrl: 'assets/shipping/shiptomore.png',
      estimatedDays: this.t('core.orders.estimatedDaysCalendar', '2-4 Gün', { range: '2-4' }),
      priceUsd: stmDdp,
      priceTry: Number((stmDdp * rate).toFixed(2)),
      isRecommended: true,
      isLive: isShiptomoreLive,
      quoteSourceBadge: isShiptomoreLive ? liveBadge : estBadge,
      notes: this.t('core.orders.stmDoorDelivery', 'Hızlı Kapıdan Teslimat'),
      hasDetailedBreakdown: false,
      billableWeightKg: billable
    }, rate, cleanCountry, hsCode, declaredValueUsd, 0.45, ddpFeeWidect, undefined, stmDdpTariff));

    quotes.push(this.withCustomsOnlyBreakdown({
      quoteId: 'stm-fedex-priority',
      carrierKey: 'shiptomore',
      carrierName: 'Shiptomore',
      serviceCode: 'fedex:fedex_express_3day',
      serviceType: 'FedEx Priority Express',
      subCarrier: 'FedEx',
      logoUrl: 'assets/shipping/shiptomore.png',
      estimatedDays: this.t('core.orders.estimatedDaysCalendar', '2-4 Gün', { range: '2-4' }),
      priceUsd: stmFedEx,
      priceTry: Number((stmFedEx * rate).toFixed(2)),
      isRecommended: false,
      isLive: isShiptomoreLive,
      quoteSourceBadge: isShiptomoreLive ? liveBadge : estBadge,
      notes: this.t('core.orders.stmDirectFedex', 'Doğrudan FedEx Entegrasyonu'),
      hasDetailedBreakdown: false,
      billableWeightKg: billable
    }, rate, cleanCountry, hsCode, declaredValueUsd, 2.50, ddpFeeFedex, 4.50, stmDdpTariff));

    // Identify lowest price
    const minPrice = Math.min(...quotes.map(q => q.priceUsd));
    quotes.forEach(q => {
      if (q.priceUsd === minPrice) {
        q.isLowestPrice = true;
      }
    });

    return quotes.sort((a, b) => a.priceUsd - b.priceUsd);
  }
}
