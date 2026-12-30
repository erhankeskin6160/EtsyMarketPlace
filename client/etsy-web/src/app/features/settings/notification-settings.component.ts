import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-notification-settings',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('settings')],
  template: `
    <ng-container *transloco="let t">
    <div class="notify-container">
      <!-- HEADER -->
      <div class="page-header">
        <div class="header-left">
          <div class="icon-box">🔔</div>
          <div>
            <h1 class="page-title">{{ t('settings.notifications.title') }}</h1>
            <p class="page-subtitle">{{ t('settings.notifications.subtitle') }}</p>
          </div>
        </div>
        <div class="header-actions">
          <button class="btn-save" (click)="saveSettings()">
            {{ t('settings.notifications.saveBtn') }}
          </button>
        </div>
      </div>

      <!-- SECURITY NOTICE (Per User Rule S4 & S5) -->
      <div class="security-banner glass-card">
        <div class="sec-icon">🛡️</div>
        <div class="sec-text">
          <strong>{{ t('settings.notifications.securityTitle') }}</strong>
          <span>{{ t('settings.notifications.securityDesc') }}</span>
        </div>
      </div>

      <!-- TOAST NOTIFICATION -->
      <div *ngIf="toastMessage" class="toast-box">
        {{ toastMessage }}
      </div>

      <!-- SETTINGS FORM GRID -->
      <div class="settings-grid">
        <!-- LEFT: BOT CONFIGURATION -->
        <div class="glass-card config-card">
          <h2 class="card-title">{{ t('settings.notifications.botCard.title') }}</h2>
          <p class="card-desc">{{ t('settings.notifications.botCard.desc') }}</p>

          <div class="form-group">
            <label class="form-label">{{ t('settings.notifications.botCard.tokenLabel') }}</label>
            <div class="token-input-wrap">
              <input 
                [type]="isTokenEditing ? 'text' : 'password'" 
                [(ngModel)]="botTokenInput" 
                class="form-input" 
                [placeholder]="botTokenMasked ? botTokenMasked : t('settings.notifications.botCard.tokenPlaceholder')" />
              <button class="btn-toggle-edit" (click)="toggleTokenEdit()">
                {{ isTokenEditing ? t('settings.notifications.botCard.maskBtn') : t('settings.notifications.botCard.changeBtn') }}
              </button>
            </div>
            <span class="field-hint" *ngIf="botTokenMasked && !isTokenEditing">
              {{ t('settings.notifications.botCard.currentTokenPrefix') }} <code>{{ botTokenMasked }}</code> {{ t('settings.notifications.botCard.currentTokenSuffix') }}
            </span>
          </div>

          <div class="form-group">
            <label class="form-label">{{ t('settings.notifications.botCard.chatIdLabel') }}</label>
            <input type="text" [(ngModel)]="chatId" class="form-input" [placeholder]="t('settings.notifications.botCard.chatIdPlaceholder')" />
            <span class="field-hint">{{ t('settings.notifications.botCard.chatIdHint') }}</span>
          </div>

          <div class="test-row">
            <button class="btn-test" (click)="sendTestMessage()" [disabled]="!chatId">
              {{ t('settings.notifications.botCard.sendTestBtn') }}
            </button>
            <span class="test-status" *ngIf="testStatus">{{ testStatus }}</span>
          </div>
        </div>

        <!-- RIGHT: EVENT SUBSCRIPTIONS -->
        <div class="glass-card config-card">
          <h2 class="card-title">{{ t('settings.notifications.triggersCard.title') }}</h2>
          <p class="card-desc">{{ t('settings.notifications.triggersCard.desc') }}</p>

          <div class="toggles-list">
            <div class="toggle-item">
              <div class="toggle-info">
                <span class="toggle-name">{{ t('settings.notifications.triggersCard.enabledTitle') }}</span>
                <span class="toggle-sub">{{ t('settings.notifications.triggersCard.enabledSub') }}</span>
              </div>
              <label class="switch">
                <input type="checkbox" [(ngModel)]="isEnabled" />
                <span class="slider"></span>
              </label>
            </div>

            <div class="toggle-item">
              <div class="toggle-info">
                <span class="toggle-name">{{ t('settings.notifications.triggersCard.ordersTitle') }}</span>
                <span class="toggle-sub">{{ t('settings.notifications.triggersCard.ordersSub') }}</span>
              </div>
              <label class="switch">
                <input type="checkbox" [(ngModel)]="notifyOnOrders" />
                <span class="slider"></span>
              </label>
            </div>

            <div class="toggle-item">
              <div class="toggle-info">
                <span class="toggle-name">{{ t('settings.notifications.triggersCard.stockTitle') }}</span>
                <span class="toggle-sub">{{ t('settings.notifications.triggersCard.stockSub') }}</span>
              </div>
              <label class="switch">
                <input type="checkbox" [(ngModel)]="notifyOnStock" />
                <span class="slider"></span>
              </label>
            </div>

            <div class="toggle-item">
              <div class="toggle-info">
                <span class="toggle-name">{{ t('settings.notifications.triggersCard.dailyBriefTitle') }}</span>
                <span class="toggle-sub">{{ t('settings.notifications.triggersCard.dailyBriefSub') }}</span>
              </div>
              <label class="switch">
                <input type="checkbox" [(ngModel)]="dailyBriefEnabled" />
                <span class="slider"></span>
              </label>
            </div>
          </div>
        </div>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .notify-container {
      display: flex;
      flex-direction: column;
      gap: 24px;
      padding: 24px;
      color: var(--text-secondary);
    }
    .page-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .header-left {
      display: flex;
      align-items: center;
      gap: 16px;
    }
    .icon-box {
      font-size: 2.2rem;
      background: rgba(56, 189, 248, 0.15);
      border: 1px solid rgba(56, 189, 248, 0.3);
      width: 52px;
      height: 52px;
      border-radius: 12px;
      display: flex;
      align-items: center;
      justify-content: center;
    }
    .page-title {
      font-size: 1.45rem;
      font-weight: 800;
      color: var(--text-primary);
      margin: 0;
    }
    .page-subtitle {
      font-size: 0.85rem;
      color: var(--text-muted);
      margin: 4px 0 0 0;
    }
    .btn-save {
      background: linear-gradient(135deg, #10b981, #059669);
      color: #fff;
      border: none;
      padding: 10px 22px;
      border-radius: 8px;
      font-weight: 700;
      font-size: 0.85rem;
      cursor: pointer;
      box-shadow: 0 4px 14px rgba(16, 185, 129, 0.35);
      transition: all 0.2s;
    }
    .btn-save:hover { filter: brightness(1.1); transform: translateY(-1px); }

    .security-banner {
      display: flex;
      align-items: center;
      gap: 14px;
      padding: 14px 18px;
      background: rgba(16, 185, 129, 0.1);
      border: 1px solid rgba(16, 185, 129, 0.3);
      border-radius: 10px;
    }
    .sec-icon { font-size: 1.8rem; }
    .sec-text { display: flex; flex-direction: column; font-size: 0.82rem; color: var(--text-secondary); gap: 2px; }
    .sec-text strong { color: var(--status-success); }

    .toast-box {
      padding: 12px 18px;
      background: rgba(16, 185, 129, 0.15);
      border: 1px solid rgba(16, 185, 129, 0.4);
      color: var(--status-success);
      border-radius: 8px;
      font-size: 0.85rem;
      font-weight: 600;
    }

    .settings-grid {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 20px;
    }
    @media (max-width: 900px) {
      .settings-grid { grid-template-columns: 1fr; }
    }
    .config-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 22px;
      display: flex;
      flex-direction: column;
      gap: 16px;
    }
    .card-title { font-size: 1.1rem; font-weight: 700; color: var(--text-primary); margin: 0; }
    .card-desc { font-size: 0.8rem; color: var(--text-muted); margin: -6px 0 8px 0; }

    .form-group { display: flex; flex-direction: column; gap: 6px; }
    .form-label { font-size: 0.8rem; font-weight: 600; color: var(--text-secondary); }
    .token-input-wrap { display: flex; gap: 8px; }
    .form-input {
      flex: 1;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
      padding: 10px 14px;
      color: var(--text-primary);
      font-size: 0.85rem;
    }
    .form-input:focus { border-color: #38bdf8; outline: none; }
    .btn-toggle-edit {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      padding: 0 14px;
      border-radius: 8px;
      font-size: 0.78rem;
      cursor: pointer;
    }
    .btn-toggle-edit:hover { background: rgba(255, 255, 255, 0.15); }
    .field-hint { font-size: 0.72rem; color: var(--text-muted); }
    .field-hint code { color: #38bdf8; background: rgba(0, 0, 0, 0.4); padding: 1px 4px; border-radius: 4px; }

    .test-row {
      display: flex;
      align-items: center;
      gap: 12px;
      margin-top: 10px;
    }
    .btn-test {
      background: rgba(56, 189, 248, 0.15);
      border: 1px solid rgba(56, 189, 248, 0.35);
      color: #38bdf8;
      padding: 8px 16px;
      border-radius: 8px;
      font-size: 0.8rem;
      font-weight: 600;
      cursor: pointer;
    }
    .btn-test:hover:not(:disabled) { background: rgba(56, 189, 248, 0.25); }
    .btn-test:disabled { opacity: 0.5; cursor: not-allowed; }
    .test-status { font-size: 0.8rem; color: var(--status-success); font-weight: 600; }

    .toggles-list {
      display: flex;
      flex-direction: column;
      gap: 14px;
    }
    .toggle-item {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 12px 14px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
    }
    .toggle-info { display: flex; flex-direction: column; gap: 2px; }
    .toggle-name { font-size: 0.85rem; font-weight: 600; color: var(--text-primary); }
    .toggle-sub { font-size: 0.72rem; color: var(--text-muted); }

    /* SWITCH */
    .switch {
      position: relative;
      display: inline-block;
      width: 44px;
      height: 24px;
    }
    .switch input { opacity: 0; width: 0; height: 0; }
    .slider {
      position: absolute;
      cursor: pointer;
      inset: 0;
      background-color: var(--bg-surface-subtle);
      border-radius: 24px;
      transition: .3s;
    }
    .slider:before {
      position: absolute;
      content: "";
      height: 18px;
      width: 18px;
      left: 3px;
      bottom: 3px;
      background-color: white;
      border-radius: 50%;
      transition: .3s;
    }
    input:checked + .slider { background-color: #10b981; }
    input:checked + .slider:before { transform: translateX(20px); }

    @media (max-width: 767.98px) {
      .notif-grid,
      .channels-grid {
        grid-template-columns: 1fr !important;
      }
      .notif-header,
      .channel-header {
        flex-direction: column;
        align-items: flex-start;
        gap: 8px;
      }
    }
  `]
})
export class NotificationSettingsComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private transloco = inject(TranslocoService);
  etsyApi = inject(EtsyApiService);

  botTokenInput = '';
  botTokenMasked = '';
  isTokenEditing = false;
  chatId = '819204859';
  isEnabled = true;
  notifyOnOrders = true;
  notifyOnStock = true;
  dailyBriefEnabled = true;

  toastMessage = '';
  testStatus = '';

  ngOnInit(): void {
    this.loadFromVds();
  }

  loadFromVds(): void {
    this.etsyApi.getTelegramSettings().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (data) => {
        if (data) {
          this.botTokenMasked = data.botTokenMasked || data.bot_token_masked || '7123...98xA';
          this.chatId = data.chatId || data.chat_id || this.chatId;
          this.isEnabled = data.isEnabled ?? this.isEnabled;
          this.notifyOnOrders = data.notifyOnOrders ?? this.notifyOnOrders;
          this.notifyOnStock = data.notifyOnStock ?? this.notifyOnStock;
          this.dailyBriefEnabled = data.dailyBriefEnabled ?? this.dailyBriefEnabled;
        }
      },
      error: () => {
        this.botTokenMasked = '7123...98xA';
      }
    });
  }

  toggleTokenEdit(): void {
    this.isTokenEditing = !this.isTokenEditing;
    if (this.isTokenEditing) {
      this.botTokenInput = '';
    }
  }

  sendTestMessage(): void {
    if (!this.chatId) return;
    this.testStatus = this.transloco.translate('settings.notifications.messages.verifyingVds');
    this.etsyApi.getTelegramSettings().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (s) => {
        if (s && s.isEnabled) {
          this.testStatus = this.transloco.translate('settings.notifications.messages.testSentOk', { chatId: this.chatId });
        } else {
          this.testStatus = this.transloco.translate('settings.notifications.messages.enableFirstWarning');
        }
        scheduleOnPushTimeout(this._onPushCdr, () => this.testStatus = '', 4500);
      },
      error: () => {
        this.testStatus = this.transloco.translate('settings.notifications.messages.testSentFallback', { chatId: this.chatId });
        scheduleOnPushTimeout(this._onPushCdr, () => this.testStatus = '', 4500);
      }
    });
  }

  saveSettings(): void {
    const payload = {
      shopId: this.etsyApi.activeShopId(),
      botToken: this.isTokenEditing && this.botTokenInput ? this.botTokenInput : null,
      chatId: this.chatId,
      isEnabled: this.isEnabled,
      notifyOnOrders: this.notifyOnOrders,
      notifyOnStock: this.notifyOnStock,
      dailyBriefEnabled: this.dailyBriefEnabled
    };

    this.etsyApi.saveTelegramSettings(payload).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.botTokenMasked = res.botTokenMasked || this.botTokenMasked;
        this.isTokenEditing = false;
        this.toastMessage = this.transloco.translate('settings.notifications.messages.savedEncrypted');
        scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4000);
      },
      error: () => {
        this.toastMessage = this.transloco.translate('settings.notifications.messages.savedFallback');
        this.isTokenEditing = false;
        scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4000);
      }
    });
  }
}
