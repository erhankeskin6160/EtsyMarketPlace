import { ChangeDetectionStrategy, ChangeDetectorRef, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TranslocoDirective } from '@jsverse/transloco';
import { TagleroLogoComponent } from '../../core/components/taglero-logo.component';
import { LanguageSwitcherComponent } from '../../core/components/language-switcher.component';
import { UiThemeToggleComponent } from '../../shared/ui/ui-theme-toggle.component';
import { LandingSeoSandboxComponent } from './components/landing-seo-sandbox.component';
import { AuthService } from '../../core/services/auth.service';
import { FEATURE_DISPLAY_NAMES, SubscriptionService } from '../../core/services/subscription.service';
import { BillingCycle, SubscriptionPlan } from '../../core/models/subscription.models';
import { markForCheckOnEmit } from '../../core/utils/onpush-rx.util';

type PillarId = 'seo' | 'finance' | 'research' | 'logistics';
type PlansLoadState = 'loading' | 'ready' | 'error' | 'empty';

interface PillarDescriptor {
  id: PillarId;
  icon: string;
}

interface BentoDescriptor {
  id: string;
  icon: string;
  titleKey: string;
  descKey: string;
}

interface ComparisonDescriptor {
  id: string;
  featureKey: string;
  tagleroKey: string;
  classicKey: string;
}

interface FaqDescriptor {
  id: string;
  qKey: string;
  aKey: string;
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-landing',
  standalone: true,
  imports: [
    CommonModule,
    RouterModule,
    TranslocoDirective,
    TagleroLogoComponent,
    LanguageSwitcherComponent,
    UiThemeToggleComponent,
    LandingSeoSandboxComponent
  ],
  templateUrl: './landing.component.html',
  styleUrls: ['./landing.component.css']
})
export class LandingComponent implements OnInit {
  private readonly cdr = inject(ChangeDetectorRef);
  private readonly destroyRef = inject(DestroyRef);
  readonly authService = inject(AuthService);
  readonly subscriptionService = inject(SubscriptionService);

  readonly isMobileMenuOpen = signal(false);
  readonly activePillarId = signal<PillarId>('seo');
  readonly billingCycle = signal<BillingCycle>('Monthly');
  readonly currency = signal<'TRY' | 'USD'>('TRY');
  readonly isLoggedIn = signal(false);
  readonly plansState = signal<PlansLoadState>('loading');

  readonly skeletonSlots = [1, 2, 3, 4];

  readonly pillars: PillarDescriptor[] = [
    { id: 'seo', icon: 'fa-wand-magic-sparkles' },
    { id: 'finance', icon: 'fa-chart-line' },
    { id: 'research', icon: 'fa-magnifying-glass-chart' },
    { id: 'logistics', icon: 'fa-shield-halved' }
  ];

  readonly activePillar = computed<PillarDescriptor>(
    () => this.pillars.find(p => p.id === this.activePillarId()) ?? this.pillars[0]
  );

  readonly bentoFeatures: BentoDescriptor[] = [
    { id: 'b1', icon: 'fa-bolt', titleKey: 'features.bento.b1Title', descKey: 'features.bento.b1Desc' },
    { id: 'b2', icon: 'fa-robot', titleKey: 'features.bento.b2Title', descKey: 'features.bento.b2Desc' },
    { id: 'b3', icon: 'fa-coins', titleKey: 'features.bento.b3Title', descKey: 'features.bento.b3Desc' },
    { id: 'b4', icon: 'fa-truck-fast', titleKey: 'features.bento.b4Title', descKey: 'features.bento.b4Desc' },
    { id: 'b5', icon: 'fa-vault', titleKey: 'features.bento.b5Title', descKey: 'features.bento.b5Desc' },
    { id: 'b6', icon: 'fa-layer-group', titleKey: 'features.bento.b6Title', descKey: 'features.bento.b6Desc' }
  ];

  readonly comparisonRows: ComparisonDescriptor[] = [
    { id: 'r1', featureKey: 'compare.r1Feature', tagleroKey: 'compare.r1Taglero', classicKey: 'compare.r1Classic' },
    { id: 'r2', featureKey: 'compare.r2Feature', tagleroKey: 'compare.r2Taglero', classicKey: 'compare.r2Classic' },
    { id: 'r3', featureKey: 'compare.r3Feature', tagleroKey: 'compare.r3Taglero', classicKey: 'compare.r3Classic' },
    { id: 'r4', featureKey: 'compare.r4Feature', tagleroKey: 'compare.r4Taglero', classicKey: 'compare.r4Classic' },
    { id: 'r5', featureKey: 'compare.r5Feature', tagleroKey: 'compare.r5Taglero', classicKey: 'compare.r5Classic' }
  ];

  readonly faqs: FaqDescriptor[] = [
    { id: 'q1', qKey: 'faq.q1', aKey: 'faq.a1' },
    { id: 'q2', qKey: 'faq.q2', aKey: 'faq.a2' },
    { id: 'q3', qKey: 'faq.q3', aKey: 'faq.a3' },
    { id: 'q4', qKey: 'faq.q4', aKey: 'faq.a4' },
    { id: 'q5', qKey: 'faq.q5', aKey: 'faq.a5' }
  ];

  ngOnInit(): void {
    this.fetchPlans();

    this.authService
      .fetchCurrentUser()
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this.cdr))
      .subscribe(user => {
        this.isLoggedIn.set(user !== null);
      });
  }

  fetchPlans(): void {
    this.plansState.set('loading');
    this.subscriptionService
      .loadPlans()
      .pipe(takeUntilDestroyed(this.destroyRef), markForCheckOnEmit(this.cdr))
      .subscribe({
        next: plans => {
          const active = (plans ?? []).filter(p => p.isActive);
          this.plansState.set(active.length > 0 ? 'ready' : 'empty');
        },
        error: () => {
          this.plansState.set('error');
        }
      });
  }

  selectPillar(id: PillarId): void {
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
