import { markForCheckOnEmit } from '../../core/utils/onpush-rx.util';
import { Component, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterModule } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { AuthService } from '../../core/services/auth.service';
import { LanguageService } from '../../core/i18n/language.service';
import { LanguageSwitcherComponent } from '../../core/components/language-switcher.component';
import { TagleroLogoComponent } from '../../core/components/taglero-logo.component';
import { UiThemeToggleComponent } from '../../shared/ui/ui-theme-toggle.component';
import { extractHttpErrorText } from '../../core/utils/http-error.util';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-register',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterModule,
    TranslocoDirective,
    LanguageSwitcherComponent,
    TagleroLogoComponent,
    UiThemeToggleComponent
  ],
  template: `
    <div class="auth-container" *transloco="let t">
      <div class="auth-card">
        <div class="auth-top-bar">
          <a routerLink="/" class="auth-brand-link" aria-label="Taglero">
            <app-taglero-logo [size]="30" [showWordmark]="true"></app-taglero-logo>
          </a>
          <div class="auth-controls">
            <app-ui-theme-toggle [compact]="true"></app-ui-theme-toggle>
            <app-language-switcher></app-language-switcher>
          </div>
        </div>

        <div class="auth-header">
          <h2>{{ t('auth.register.title') }}</h2>
          <p class="auth-subtitle">{{ t('auth.register.subtitle') }}</p>
        </div>

        @if (errorMessage) {
          <div class="alert-error" role="alert">
            <i class="fa-solid fa-circle-exclamation" aria-hidden="true"></i>
            <span>{{ errorMessage }}</span>
          </div>
        }

        <form (ngSubmit)="onRegister()" class="auth-form">
          <div class="form-group">
            <label for="reg-username">{{ t('auth.register.usernameLabel') }}</label>
            <input
              id="reg-username"
              type="text"
              [(ngModel)]="username"
              name="username"
              autocomplete="username"
              class="form-input"
              [placeholder]="t('auth.register.usernamePlaceholder')"
              required
              minlength="3" />
          </div>

          <div class="form-group">
            <label for="reg-email">{{ t('auth.register.emailLabel') }}</label>
            <input
              id="reg-email"
              type="email"
              [(ngModel)]="email"
              name="email"
              autocomplete="email"
              class="form-input"
              [placeholder]="t('auth.register.emailPlaceholder')"
              required />
          </div>

          <div class="form-group">
            <label for="reg-shop">{{ t('auth.register.shopIdLabel') }}</label>
            <input
              id="reg-shop"
              type="text"
              [(ngModel)]="shopId"
              name="shopId"
              class="form-input"
              [placeholder]="t('auth.register.shopIdPlaceholder')" />
          </div>

          <div class="form-group">
            <label for="reg-password">{{ t('auth.register.passwordLabel') }}</label>
            <input
              id="reg-password"
              type="password"
              [(ngModel)]="password"
              name="password"
              autocomplete="new-password"
              class="form-input"
              [placeholder]="t('auth.register.passwordPlaceholder')"
              required
              minlength="6" />
          </div>

          <button type="submit" class="btn btn-orange w-full auth-submit" [disabled]="loading">
            @if (loading) {
              <i class="fa-solid fa-spinner fa-spin" aria-hidden="true"></i>
            }
            <span>{{ loading ? t('auth.register.submittingBtn') : t('auth.register.submitBtn') }}</span>
          </button>
        </form>

        <div class="auth-footer">
          <span>{{ t('auth.register.hasAccount') }}</span>
          <a routerLink="/auth/login" class="link-orange">{{ t('auth.register.signInLink') }}</a>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .auth-container {
      min-height: 100dvh;
      display: flex;
      align-items: center;
      justify-content: center;
      background-color: var(--bg-canvas);
      padding: clamp(16px, 3vw, 24px);
    }
    .auth-card {
      width: 100%;
      max-width: 420px;
      background-color: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: var(--radius-lg);
      padding: clamp(22px, 4vw, 32px);
      box-shadow: var(--shadow-md);
    }
    .auth-top-bar {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      margin-bottom: 20px;
      padding-bottom: 16px;
      border-bottom: 1px solid var(--border-subtle);
    }
    .auth-brand-link {
      text-decoration: none;
    }
    .auth-controls {
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .auth-header h2 {
      font-size: 1.35rem;
      font-weight: 700;
      color: var(--text-primary);
    }
    .auth-subtitle {
      font-size: 0.84rem;
      color: var(--text-muted);
      margin-top: 4px;
    }
    .auth-form {
      display: flex;
      flex-direction: column;
      gap: 14px;
      margin: 20px 0 16px;
    }
    .form-group {
      display: flex;
      flex-direction: column;
      gap: 6px;
    }
    .form-group label {
      font-size: 0.78rem;
      font-weight: 600;
      color: var(--text-secondary);
    }
    .auth-submit {
      width: 100%;
      padding: 11px 16px;
      font-size: 0.9rem;
      margin-top: 4px;
    }
    .alert-error {
      display: flex;
      align-items: flex-start;
      gap: 8px;
      background: var(--status-danger-soft);
      border: 1px solid var(--status-danger-border);
      color: var(--status-danger-text);
      padding: 10px 12px;
      border-radius: var(--radius-sm);
      font-size: 0.82rem;
      margin-top: 14px;
    }
    .auth-footer {
      display: flex;
      align-items: center;
      justify-content: center;
      gap: 6px;
      margin-top: 18px;
      padding-top: 14px;
      border-top: 1px solid var(--border-subtle);
      font-size: 0.82rem;
      color: var(--text-muted);
    }
    .link-orange {
      color: var(--accent-brand);
      font-weight: 600;
      text-decoration: none;
    }
    .link-orange:hover {
      text-decoration: underline;
    }
  `]
})
export class RegisterComponent {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private languageService = inject(LanguageService);
  authService = inject(AuthService);
  router = inject(Router);

  username = '';
  email = '';
  shopId = '';
  password = '';
  loading = false;
  errorMessage = '';

  onRegister(): void {
    if (!this.username || !this.email || !this.password) return;
    this.loading = true;
    this.errorMessage = '';

    const trimmedShopId = this.shopId.trim();
    this.authService.register({
      username: this.username.trim(),
      email: this.email.trim(),
      shopId: trimmedShopId || undefined,
      password: this.password
    }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: res => {
        this.loading = false;
        if (res.success) {
          this.router.navigate(['/dashboard']);
        } else {
          this.errorMessage = res.message || this.languageService.translate('auth.register.errorDefault');
        }
      },
      error: err => {
        this.loading = false;
        this.errorMessage = this.resolveRegisterError(err);
      }
    });
  }

  private resolveRegisterError(err: unknown): string {
    const validationErrors = (err as { error?: { errors?: Record<string, string[]> } } | null)?.error?.errors;
    if (validationErrors && typeof validationErrors === 'object') {
      const firstMessage = Object.values(validationErrors)
        .flat()
        .find((msg): msg is string => typeof msg === 'string' && msg.trim().length > 0);
      if (firstMessage) {
        return firstMessage;
      }
    }
    return extractHttpErrorText(err, this.languageService.translate('auth.register.errorGeneric'));
  }
}
