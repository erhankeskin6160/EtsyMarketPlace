import { ChangeDetectionStrategy, ChangeDetectorRef, Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TagleroLogoComponent } from '../../core/components/taglero-logo.component';
import { AuthService } from '../../core/services/auth.service';
import { FEATURE_DISPLAY_NAMES, SubscriptionService } from '../../core/services/subscription.service';
import { BillingCycle, SubscriptionPlan } from '../../core/models/subscription.models';
import { markForCheckOnEmit } from '../../core/utils/onpush-rx.util';

interface FeaturePillar {
  id: 'seo' | 'finance' | 'research' | 'logistics';
  label: string;
  icon: string;
  eyebrow: string;
  title: string;
  description: string;
  highlights: string[];
  metricLabel: string;
  metricValue: string;
  metricSub: string;
}

interface ComparisonRow {
  feature: string;
  taglero: string;
  classicTools: string;
}

interface FaqItem {
  question: string;
  answer: string;
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-landing',
  standalone: true,
  imports: [CommonModule, RouterModule, TagleroLogoComponent],
  templateUrl: './landing.component.html',
  styleUrls: ['./landing.component.css']
})
export class LandingComponent implements OnInit {
  private readonly cdr = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  readonly authService = inject(AuthService);
  readonly subscriptionService = inject(SubscriptionService);

  readonly isMobileMenuOpen = signal(false);
  readonly activePillarId = signal<FeaturePillar['id']>('seo');
  readonly billingCycle = signal<BillingCycle>('Monthly');
  readonly currency = signal<'TRY' | 'USD'>('TRY');
  readonly isLoggedIn = signal(false);

  readonly pillars: FeaturePillar[] = [
    {
      id: 'seo',
      label: 'AI SEO & İlan Stüdyosu',
      icon: 'fa-wand-magic-sparkles',
      eyebrow: '13 Etiket & 140 Karakter Motoru',
      title: 'Aramalarda Üst Sıraya Çıkan İlanları Saniyeler İçinde Üretin ve Denetleyin',
      description:
        'Taglero, Etsy arama algoritmasının tüm kurallarını (140 karakter başlık mimarisi, tam 13 adet ≤20 karakter etiket ve marka/telif filtresi) tek motorda birleştirir. Mevcut ilanlarınızı 0–100 arası puanlayıp tek tıkla canlı güncelleyin.',
      highlights: [
        'Fast Listing Creator: Tek ürün fikri veya fotoğraftan tam SEO başlık, 13 etiket ve açıklama',
        'AI Audit Studio: Tüm mağazanızı canlı tarayıp eksik etiket ve telif risklerini anında onarın',
        'Batch Queue & AI Fotoğraf Stüdyosu: Toplu ilan kuyruğu, arka plan dekupe ve fotogerçekçi mockup'
      ],
      metricLabel: 'Etsy SEO Uyumu',
      metricValue: '13 / 13 Etiket',
      metricSub: '≤20 karakter kuralı & telif/trademark koruması'
    },
    {
      id: 'finance',
      label: 'Canlı Finans & Net Kâr',
      icon: 'fa-chart-line',
      eyebrow: 'Etsy Ödeme Defteri Canlı Motoru',
      title: 'Brüt Ciroya Değil, Gerçek Net Kârınıza Odaklanın',
      description:
        'Etsy\'nin %6.5 işlem komisyonu, %3 + $0.25 ödeme işleme bedeli, $0.20 listeleme ücreti, %2.5 kur farkı ve %12–15 Offsite Ads kesintileri canlı ödeme defterinden okunur; üretim ve kargo maliyetleriniz düşülerek gerçek net kârınız hesaplanır.',
      highlights: [
        'Doğrudan Etsy Payment Ledger entegrasyonu — tahmini değil, gerçek defter verisi',
        'Çift para birimi ($ / ₺) anlık döviz kuru motoru ve sipariş bazlı kâr çubuğu',
        'Finansal AI CFO Analizi ile kârlılığı düşüren ürünleri ve reklam kaçaklarını tespit edin'
      ],
      metricLabel: 'Kesinti Şeffaflığı',
      metricValue: '%100 Canlı Defter',
      metricSub: 'Komisyon + Reklam + İade + Ürün & Kargo Maliyeti'
    },
    {
      id: 'research',
      label: 'Rakip & Pazar Casusu',
      icon: 'fa-magnifying-glass-chart',
      eyebrow: 'eRank & Toolsy Hızında İstihbarat',
      title: 'Kazanan Nişleri, Rakip Etiketlerini ve Viral 3D Trendleri Önceden Yakalayın',
      description:
        'Anahtar kelime fırsat puanları, rakip mağaza analizleri, viral 3D model keşfi ve tarayıcı içi Chrome eklentisiyle pazar araştırmasını saatlerden dakikalara indirin.',
      highlights: [
        'Anahtar Kelime Fırsat Analizi: Rekabet, talep sinyali ve long-tail etiket dağılımı',
        'Rakip Mağaza Casusu & A/B Test Paneli: En çok satan ürünleri ve fiyat stratejilerini izleyin',
        'Chrome Eklentisi & Çoklu Mağaza Seçici: Tek kokpitten birden fazla Etsy mağazasını yönetin'
      ],
      metricLabel: 'Çoklu Kanal Zekâsı',
      metricValue: 'Web + Eklenti',
      metricSub: 'Anlık rakip, trend, 3D model ve anahtar kelime radarı'
    },
    {
      id: 'logistics',
      label: '4 Taşıyıcılı Kargo & Anti-Ban',
      icon: 'fa-shield-halved',
      eyebrow: 'Uluslararası Lojistik + Mağaza Güvenliği',
      title: 'Navlun Kıyaslayın, Termal Barkod Basın ve Mağazanızı Ban Riskinden Koruyun',
      description:
        'Aras Global, ShipEntegra, Navlungo ve Shiptomore arasında saniyeler içinde navlun kıyaslayın, GTİP kodlarını otomatik eşleştirin. Masaüstü uygulamasıyla EXIF/pHash temizliği ve AES-256 şifreli .etsyvault yedeği alın.',
      highlights: [
        '4 Taşıyıcı Canlı Navlun Karşılaştırma + otomatik GTİP (HS Code) gümrük eşleştirme',
        'Masaüstü WinForms İstemcisi: USB/Ağ termal yazıcılara doğrudan ZPL / PDF barkod basımı',
        'SkiaSharp EXIF & pHash Kırma + AES-256 şifreli .etsyvault tam mağaza yedekleme'
      ],
      metricLabel: 'Mağaza Koruma Kalkanı',
      metricValue: 'EXIF + pHash + Vault',
      metricSub: '4 taşıyıcı entegrasyonu & donanım düzeyinde hız'
    }
  ];

  readonly bentoFeatures = [
    {
      icon: 'fa-bolt',
      accent: 'orange',
      title: 'Fast Creator & Batch Queue',
      desc: 'Tek fikirden veya toplu kuyruktan 140 karakter SEO başlık, 13 etiket ve açıklama üretip taslak olarak Etsy\'ye gönderin.'
    },
    {
      icon: 'fa-robot',
      accent: 'cyan',
      title: 'AI Audit Studio (0–100 Puan)',
      desc: 'Tüm aktif ilanlarınızı tarar, eksik etiket ve marka ihlali risklerini bulur, Before/After görünümüyle canlı günceller.'
    },
    {
      icon: 'fa-coins',
      accent: 'emerald',
      title: 'Gerçek Net Kâr & Muhasebe',
      desc: 'Etsy ödeme defterini canlı okuyarak tüm kesintiler, iadeler ve maliyetler sonrası gerçek net kârınızı $ ve ₺ gösterir.'
    },
    {
      icon: 'fa-truck-fast',
      accent: 'blue',
      title: '4 Taşıyıcılı Kargo & GTİP',
      desc: 'Aras Global, ShipEntegra, Navlungo ve Shiptomore navlunlarını karşılaştırın, termal barkodunuzu tek tıkla basın.'
    },
    {
      icon: 'fa-vault',
      accent: 'purple',
      title: 'Anti-Ban & .etsyvault Arşivi',
      desc: 'SkiaSharp ile EXIF ve pHash parmak izlerini temizleyin; tüm mağazanızı AES-256 şifreli tek dosyada yedekleyin.'
    },
    {
      icon: 'fa-layer-group',
      accent: 'amber',
      title: 'Hibrit Web + Masaüstü + Eklenti',
      desc: 'Tarayıcıdan her yerden yönetin; atölyede termal yazıcı ve toplu görsel işleme için Windows masaüstü gücünü kullanın.'
    }
  ];

  readonly comparisonRows: ComparisonRow[] = [
    {
      feature: 'Etsy 13 Etiket & 140 Karakter SEO + AI Audit',
      taglero: 'Tam Otomatik + Canlı Güncelleme',
      classicTools: 'Yalnızca öneri / manuel kopyala-yapıştır'
    },
    {
      feature: 'Canlı Etsy Defterinden Gerçek Net Kâr ($ / ₺)',
      taglero: 'Dahili Canlı Finans Motoru',
      classicTools: 'Yok veya tahmini ciro hesabı'
    },
    {
      feature: '4 Taşıyıcılı İhracat Kargo & GTİP & ZPL Barkod',
      taglero: 'Aras · ShipEntegra · Navlungo · Shiptomore',
      classicTools: 'Desteklenmiyor'
    },
    {
      feature: 'EXIF / pHash Anti-Ban & AES-256 .etsyvault Yedek',
      taglero: 'SkiaSharp + Şifreli Kasa',
      classicTools: 'Desteklenmiyor'
    },
    {
      feature: 'Çoklu Mağaza + Web + Masaüstü + Chrome Eklentisi',
      taglero: 'Tek Ekosistemde Birleşik',
      classicTools: 'Sadece Web veya Sadece Eklenti'
    }
  ];

  readonly faqs: FaqItem[] = [
    {
      question: 'Taglero Etsy hesabım için güvenli mi? Ban riski oluşturur mu?',
      answer:
        'Taglero, resmi Etsy API v3 ve OAuth 2.0 PKCE protokolü ile çalışır; Etsy şifrenizi asla istemez ve saklamaz. Finans ve analiz modülleri salt-okunur çalışır; ilan güncellemeleri ise yalnızca sizin açık onayınızla gönderilir.'
    },
    {
      question: 'eRank veya Toolsy gibi araçlardan temel farkı nedir?',
      answer:
        'Klasik SEO araçları çoğunlukla anahtar kelime ve tahmini satış verisi sunar. Taglero, SEO ve rakip analizinin yanına canlı Etsy ödeme defterinden gerçek net kâr muhasebesini, 4 taşıyıcılı ihracat kargosunu, AI fotoğraf stüdyosunu ve anti-ban/vault güvenliğini tek çatı altında ekler.'
    },
    {
      question: 'Gerçek net kâr hesabı nasıl yapılıyor?',
      answer:
        'Sunucu finans motorumuz Etsy ödeme hesabınızın defter kayıtlarını canlı okur; işlem komisyonu, ödeme işleme bedeli, listeleme ücreti, Offsite Ads, iadeler, kur farkı, ürün maliyeti ve kargo navlununu düşerek hem Dolar hem Türk Lirası bazında net kârınızı çıkarır.'
    },
    {
      question: 'Birden fazla Etsy mağazasını tek panelden yönetebilir miyim?',
      answer:
        'Evet. Paket kapasitenize göre birden fazla mağazayı tek Taglero hesabına bağlayabilir, üst bardaki mağaza seçici ile saniyeler içinde mağazalar arasında geçiş yapabilirsiniz.'
    },
    {
      question: 'Hangi kargo firmaları destekleniyor?',
      answer:
        'Aras Global, ShipEntegra, Navlungo ve Shiptomore entegrasyonları yerleşiktir. Ağırlık ve ebat girerek canlı navlun karşılaştırabilir, siparişlere maliyet olarak işleyebilir ve masaüstü uygulamasından termal barkod basabilirsiniz.'
    }
  ];

  ngOnInit(): void {
    this.subscriptionService
      .loadPlans()
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this.cdr))
      .subscribe();

    this.authService
      .fetchCurrentUser()
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this.cdr))
      .subscribe(user => {
        this.isLoggedIn.set(user !== null);
      });
  }

  get activePillar(): FeaturePillar {
    return this.pillars.find(p => p.id === this.activePillarId()) ?? this.pillars[0];
  }

  selectPillar(id: FeaturePillar['id']): void {
    this.activePillarId.set(id);
  }

  toggleMobileMenu(): void {
    this.isMobileMenuOpen.update(v => !v);
  }

  closeMobileMenu(): void {
    this.isMobileMenuOpen.set(false);
  }

  setBillingCycle(cycle: BillingCycle): void {
    this.billingCycle.set(cycle);
  }

  setCurrency(curr: 'TRY' | 'USD'): void {
    this.currency.set(curr);
  }

  getPlanPrice(plan: SubscriptionPlan): number {
    if (this.currency() === 'USD') {
      return this.billingCycle() === 'Yearly' ? plan.yearlyPriceUsd : plan.monthlyPriceUsd;
    }
    return this.billingCycle() === 'Yearly' ? plan.yearlyPriceTry : plan.monthlyPriceTry;
  }

  getFeatureLabel(key: string): string {
    return FEATURE_DISPLAY_NAMES[key] ?? key;
  }

  getVisibleFeatures(plan: SubscriptionPlan): string[] {
    return (plan.allowedFeatures ?? []).slice(0, 6);
  }
}
