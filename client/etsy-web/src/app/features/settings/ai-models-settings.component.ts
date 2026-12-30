import { scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, EventEmitter, Input, OnInit, Output, effect, inject, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { AiSettingsService, AiOptimizationSettings, AiKeyStatusDto } from '../../core/services/ai-settings.service';
import { AuthService } from '../../core/services/auth.service';
import { AiLogoComponent } from '../../core/components/ai-logo.component';

interface TerminalLogEntry {
  time: string;
  key?: string;
  params?: Record<string, unknown>;
  rawMessage?: string;
  level?: 'success' | 'error' | 'info';
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-ai-models-settings',
  standalone: true,
  imports: [CommonModule, FormsModule, AiLogoComponent, TranslocoDirective],
  providers: [provideTranslocoScope('settings')],
  template: `
    <ng-container *transloco="let t">
    <div class="ai-hub-container" [class.is-modal-view]="isModal">
      <!-- HEADER -->
      <div class="hub-header">
        <div class="header-titles">
          <h2 class="hub-title">{{ t('settings.aiModels.title') }}</h2>
          <p class="hub-subtitle">
            {{ t('settings.aiModels.subtitle') }}
          </p>
          <div class="user-isolation-pill" *ngIf="currentUsername">
            <span>🔐</span>
            <span>{{ t('settings.aiModels.userIsolationBadge', { username: currentUsername }) }}</span>
          </div>
        </div>
        <button *ngIf="isModal" class="btn-close-modal" (click)="closeModal()" [title]="t('settings.aiModels.closeTitle')">✕</button>
      </div>

      <!-- SCROLLABLE BODY -->
      <div class="hub-body">
        
        <!-- CARD 1: BİRİNCİL METİN / AKIL YÜRÜTME MOTORU (LLM) -->
        <div class="hub-card">
          <div class="card-head">
            <h3 class="card-title">{{ t('settings.aiModels.llmCard.title') }}</h3>
            <p class="card-desc">{{ t('settings.aiModels.llmCard.desc') }}</p>
          </div>

          <!-- Aktif Sağlayıcı Seçimi (Buttons Bar) -->
          <div class="form-row">
            <label class="row-label">{{ t('settings.aiModels.llmCard.activeProvider') }}</label>
            <div class="provider-pill-grid">
              <button 
                type="button"
                class="provider-pill gemini" 
                [class.active]="formSettings.provider === 'Gemini'"
                (click)="selectProvider('Gemini')">
                <app-ai-logo provider="Gemini" [size]="18"></app-ai-logo>
                <span class="pill-name">Google Gemini</span>
                <span class="pill-check" *ngIf="formSettings.provider === 'Gemini'">✓</span>
              </button>

              <button 
                type="button"
                class="provider-pill openai" 
                [class.active]="formSettings.provider === 'OpenAI'"
                (click)="selectProvider('OpenAI')">
                <app-ai-logo provider="OpenAI" [size]="18"></app-ai-logo>
                <span class="pill-name">OpenAI (GPT)</span>
                <span class="pill-check" *ngIf="formSettings.provider === 'OpenAI'">✓</span>
              </button>

              <button 
                type="button"
                class="provider-pill deepseek" 
                [class.active]="formSettings.provider === 'DeepSeek'"
                (click)="selectProvider('DeepSeek')">
                <app-ai-logo provider="DeepSeek" [size]="18"></app-ai-logo>
                <span class="pill-name">DeepSeek</span>
                <span class="pill-check" *ngIf="formSettings.provider === 'DeepSeek'">✓</span>
              </button>

              <button 
                type="button"
                class="provider-pill evren" 
                [class.active]="formSettings.provider === 'Evren'"
                (click)="selectProvider('Evren')">
                <app-ai-logo provider="Evren" [size]="18"></app-ai-logo>
                <span class="pill-name">EVREN (SSB)</span>
                <span class="pill-check" *ngIf="formSettings.provider === 'Evren'">✓</span>
              </button>

              <button 
                type="button"
                class="provider-pill claude" 
                [class.active]="formSettings.provider === 'Claude'"
                (click)="selectProvider('Claude')">
                <app-ai-logo provider="Claude" [size]="18"></app-ai-logo>
                <span class="pill-name">Claude</span>
                <span class="pill-check" *ngIf="formSettings.provider === 'Claude'">✓</span>
              </button>

              <button 
                type="button"
                class="provider-pill grok" 
                [class.active]="formSettings.provider === 'Grok'"
                (click)="selectProvider('Grok')">
                <app-ai-logo provider="Grok" [size]="18"></app-ai-logo>
                <span class="pill-name">xAI Grok</span>
                <span class="pill-check" *ngIf="formSettings.provider === 'Grok'">✓</span>
              </button>

              <button 
                type="button"
                class="provider-pill offline" 
                [class.active]="formSettings.provider === 'Offline'"
                (click)="selectProvider('Offline')">
                <app-ai-logo provider="Offline" [size]="18"></app-ai-logo>
                <span class="pill-name">{{ t('settings.aiModels.llmCard.offlineProvider') }}</span>
                <span class="pill-check" *ngIf="formSettings.provider === 'Offline'">✓</span>
              </button>
            </div>
          </div>

          <!-- Model & Özel Model Girişi -->
          <div class="form-row model-row" *ngIf="formSettings.provider !== 'Offline'">
            <div class="field-group">
              <label class="row-label">{{ t('settings.aiModels.llmCard.llmModel') }}</label>
              <select [(ngModel)]="currentSelectedModel" (change)="onModelDropdownChange()" class="hub-select">
                <option *ngFor="let m of getAvailableModels()" [value]="m">{{ m }}</option>
              </select>
            </div>

            <div class="field-group custom-field">
              <label class="row-label">{{ t('settings.aiModels.llmCard.customModel') }}</label>
              <input 
                type="text" 
                [(ngModel)]="formSettings.customModel" 
                [placeholder]="t('settings.aiModels.llmCard.customModelPlaceholder')" 
                class="hub-input" />
            </div>
          </div>

          <!-- Görsel Modeli -->
          <div class="form-row" *ngIf="formSettings.provider !== 'Offline'">
            <div class="field-group">
              <label class="row-label">{{ t('settings.aiModels.llmCard.imageModel') }}</label>
              <select [(ngModel)]="currentSelectedImageModel" class="hub-select">
                <option *ngFor="let im of getAvailableImageModels()" [value]="im">{{ im }}</option>
              </select>
            </div>
          </div>

          <!-- API Anahtarı -->
          <div class="form-row" *ngIf="formSettings.provider !== 'Offline'">
            <div class="key-header-row">
              <label class="row-label">{{ t('settings.aiModels.llmCard.apiKey') }}</label>
              <div class="key-status-actions">
                <span class="db-persisted-badge" *ngIf="activeServerKeyStatus?.hasKey && !isFieldMarkedForClear(activeSecretFieldName)">
                  🔒 {{ activeServerKeyStatus?.maskedKey ? t('settings.aiModels.llmCard.maskedKeyActive', { maskedKey: activeServerKeyStatus?.maskedKey }) : t('settings.aiModels.llmCard.dbPersistedBadge') }}
                </span>
                <span class="db-clear-badge" *ngIf="isFieldMarkedForClear(activeSecretFieldName)">
                  🗑️ {{ t('settings.aiModels.llmCard.keyMarkedForClear') }}
                </span>
                <button
                  type="button"
                  class="btn-clear-key"
                  *ngIf="activeServerKeyStatus?.hasKey && !isFieldMarkedForClear(activeSecretFieldName)"
                  (click)="markKeyForClear(activeSecretFieldName, formSettings.provider)"
                  [title]="t('settings.aiModels.llmCard.clearKeyTitle')">
                  🗑️ {{ t('settings.aiModels.llmCard.clearKeyBtn') }}
                </button>
              </div>
            </div>
            <div class="input-with-toggle">
              <input 
                [type]="showKey ? 'text' : 'password'" 
                [(ngModel)]="currentSelectedApiKey"
                autocomplete="new-password"
                data-lpignore="true"
                name="ai_model_api_key_input"
                [placeholder]="activeServerKeyStatus?.hasKey ? t('settings.aiModels.llmCard.replaceKeyPlaceholder') : t('settings.aiModels.llmCard.apiKeyPlaceholder')"
                class="hub-input key-input" />
              <button type="button" class="btn-eye" (click)="showKey = !showKey" [title]="showKey ? t('settings.aiModels.llmCard.hideKey') : t('settings.aiModels.llmCard.showKey')">
                {{ showKey ? '🙈' : '👁️' }}
              </button>
            </div>
            <div class="db-info-subtext" *ngIf="hasActiveKeySaved">
              {{ t('settings.aiModels.llmCard.dbInfoPrefix') }} <code>ng serve</code> {{ t('settings.aiModels.llmCard.dbInfoSuffix') }}
            </div>
            <div class="key-hint-box deepseek-hint" *ngIf="formSettings.provider === 'DeepSeek'">
              <span class="hint-icon">💡</span>
              <span class="hint-text">
                {{ t('settings.aiModels.llmCard.deepseekHintPrefix') }} <code>sk-</code> {{ t('settings.aiModels.llmCard.deepseekHintMiddle') }}
                <a href="https://platform.deepseek.com/api_keys" target="_blank" rel="noopener noreferrer">platform.deepseek.com/api_keys</a>
                {{ t('settings.aiModels.llmCard.deepseekHintSuffix') }}
              </span>
            </div>
            <div class="key-hint-box evren-hint" *ngIf="formSettings.provider === 'Evren'">
              <span class="hint-icon">🇹🇷</span>
              <span class="hint-text">
                {{ t('settings.aiModels.llmCard.evrenHintPrefix') }} <code>evren_llm_</code> {{ t('settings.aiModels.llmCard.evrenHintMiddle') }}
                <a href="https://evren.ssyz.org.tr" target="_blank" rel="noopener noreferrer">evren.ssyz.org.tr</a>
                {{ t('settings.aiModels.llmCard.evrenHintSuffix') }}
              </span>
            </div>
          </div>
        </div>

        <!-- CARD 2: GÖRSEL ÜRETİM & ARKA PLAN AI MOTORLARI (VISION STUDIO) -->
        <div class="hub-card">
          <div class="card-head">
            <h3 class="card-title">{{ t('settings.aiModels.visionCard.title') }}</h3>
            <p class="card-desc">{{ t('settings.aiModels.visionCard.desc') }}</p>
          </div>

          <div class="vision-grid">
            <div class="vision-field">
              <div class="key-header-row">
                <label class="vision-label">{{ t('settings.aiModels.visionCard.photoRoomLabel') }}</label>
                <button
                  type="button"
                  class="btn-clear-key compact"
                  *ngIf="getServerKeyStatus('photoRoom')?.hasKey && !isFieldMarkedForClear('photoRoomApiKey')"
                  (click)="markKeyForClear('photoRoomApiKey', 'PhotoRoom')"
                  [title]="t('settings.aiModels.llmCard.clearKeyTitle')">
                  🗑️
                </button>
              </div>
              <div class="input-with-toggle">
                <input 
                  [type]="showPhotoRoomKey ? 'text' : 'password'" 
                  [(ngModel)]="photoRoomDraftKey" 
                  autocomplete="new-password"
                  data-lpignore="true"
                  name="photoroom_api_key_input"
                  [placeholder]="getServerKeyStatus('photoRoom')?.hasKey ? t('settings.aiModels.visionCard.serverSavedBadge', { maskedKey: getServerKeyStatus('photoRoom')?.maskedKey || '***' }) : t('settings.aiModels.visionCard.photoRoomPlaceholder')"
                  class="hub-input" />
                <button type="button" class="btn-eye" (click)="showPhotoRoomKey = !showPhotoRoomKey">
                  {{ showPhotoRoomKey ? '🙈' : '👁️' }}
                </button>
              </div>
            </div>

            <div class="vision-field">
              <div class="key-header-row">
                <label class="vision-label">{{ t('settings.aiModels.visionCard.bflLabel') }}</label>
                <button
                  type="button"
                  class="btn-clear-key compact"
                  *ngIf="getServerKeyStatus('bfl')?.hasKey && !isFieldMarkedForClear('bflApiKey')"
                  (click)="markKeyForClear('bflApiKey', 'BFL')"
                  [title]="t('settings.aiModels.llmCard.clearKeyTitle')">
                  🗑️
                </button>
              </div>
              <div class="input-with-toggle">
                <input 
                  [type]="showBflKey ? 'text' : 'password'" 
                  [(ngModel)]="bflDraftKey" 
                  autocomplete="new-password"
                  data-lpignore="true"
                  name="bfl_api_key_input"
                  [placeholder]="getServerKeyStatus('bfl')?.hasKey ? t('settings.aiModels.visionCard.serverSavedBadge', { maskedKey: getServerKeyStatus('bfl')?.maskedKey || '***' }) : t('settings.aiModels.visionCard.bflPlaceholder')"
                  class="hub-input" />
                <button type="button" class="btn-eye" (click)="showBflKey = !showBflKey">
                  {{ showBflKey ? '🙈' : '👁️' }}
                </button>
              </div>
            </div>

            <div class="vision-field">
              <div class="key-header-row">
                <label class="vision-label">{{ t('settings.aiModels.visionCard.ideogramLabel') }}</label>
                <button
                  type="button"
                  class="btn-clear-key compact"
                  *ngIf="getServerKeyStatus('ideogram')?.hasKey && !isFieldMarkedForClear('ideogramApiKey')"
                  (click)="markKeyForClear('ideogramApiKey', 'Ideogram')"
                  [title]="t('settings.aiModels.llmCard.clearKeyTitle')">
                  🗑️
                </button>
              </div>
              <div class="input-with-toggle">
                <input 
                  [type]="showIdeogramKey ? 'text' : 'password'" 
                  [(ngModel)]="ideogramDraftKey" 
                  autocomplete="new-password"
                  data-lpignore="true"
                  name="ideogram_api_key_input"
                  [placeholder]="getServerKeyStatus('ideogram')?.hasKey ? t('settings.aiModels.visionCard.serverSavedBadge', { maskedKey: getServerKeyStatus('ideogram')?.maskedKey || '***' }) : t('settings.aiModels.visionCard.ideogramPlaceholder')"
                  class="hub-input" />
                <button type="button" class="btn-eye" (click)="showIdeogramKey = !showIdeogramKey">
                  {{ showIdeogramKey ? '🙈' : '👁️' }}
                </button>
              </div>
            </div>
          </div>
        </div>

        <!-- CARD 3: SİSTEM GÜVENLİĞİ & FALLBACK DAVRANIŞI -->
        <div class="hub-card">
          <div class="card-head">
            <h3 class="card-title">{{ t('settings.aiModels.fallbackCard.title') }}</h3>
            <p class="card-desc">{{ t('settings.aiModels.fallbackCard.desc') }}</p>
          </div>

          <div class="checkbox-group">
            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="formSettings.allowSilentOfflineFallback" (change)="onAllowSilentFallbackChange()" />
              <span class="checkbox-text">
                <strong>{{ t('settings.aiModels.fallbackCard.silentFallbackTitle') }}</strong>
                <small>{{ t('settings.aiModels.fallbackCard.silentFallbackDesc') }}</small>
              </span>
            </label>

            <label class="checkbox-label">
              <input type="checkbox" [(ngModel)]="formSettings.strictNeverOffline" (change)="onStrictNeverOfflineChange()" />
              <span class="checkbox-text">
                <strong>{{ t('settings.aiModels.fallbackCard.strictTitle') }}</strong>
                <small>{{ t('settings.aiModels.fallbackCard.strictDesc') }}</small>
              </span>
            </label>
          </div>
        </div>
      </div>

      <!-- FOOTER: EYLEMLER & TERMİNAL LOG KUTUSU -->
      <div class="hub-footer">
        <div class="footer-left-buttons">
          <button type="button" class="btn-save-ai" [disabled]="isSaving" (click)="saveAndActivate()">
            <span *ngIf="!isSaving">{{ t('settings.aiModels.actions.saveAndActivate') }}</span>
            <span *ngIf="isSaving">{{ t('settings.aiModels.actions.saving') }}</span>
          </button>
          
          <button type="button" class="btn-test-ai" [disabled]="isTesting || isSaving" (click)="runQuickApiTest()">
            <span>{{ isTesting ? t('settings.aiModels.actions.testing') : t('settings.aiModels.actions.quickTest') }}</span>
          </button>

          <span class="save-toast" *ngIf="showToast">
            {{ t('settings.aiModels.actions.saveSuccessToast') }}
          </span>

          <span class="save-toast error-toast" *ngIf="saveErrorMessage">
            ❌ {{ saveErrorMessage }}
          </span>
        </div>

        <!-- Terminal Log Box (Matching Desktop Green Monospace Console) -->
        <div class="terminal-log-box">
          <div class="terminal-header">
            <span class="terminal-title">{{ t('settings.aiModels.terminal.title') }}</span>
            <span class="terminal-dot green"></span>
          </div>
          <div class="terminal-content">
            <div *ngFor="let log of terminalLogs" class="terminal-line" [class.success]="log.level === 'success'" [class.error]="log.level === 'error'">
              {{ log.time }} - {{ log.key ? t(log.key, log.params) : log.rawMessage }}
            </div>
          </div>
        </div>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .ai-hub-container {
      background: var(--bg-canvas);
      color: var(--text-primary);
      min-height: calc(100dvh - 70px);
      padding: 24px 32px;
      font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
      box-sizing: border-box;
      display: flex;
      flex-direction: column;
      gap: 18px;
    }

    .ai-hub-container.is-modal-view {
      min-height: auto;
      padding: 20px 24px;
      max-height: 88vh;
      overflow-y: auto;
      background: var(--bg-surface);
      border-radius: 16px;
    }

    .hub-header {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      border-bottom: 1px solid var(--border-subtle);
      padding-bottom: 14px;
    }
    .hub-title {
      font-size: 1.35rem;
      font-weight: 800;
      color: var(--text-primary);
      margin: 0 0 4px 0;
      letter-spacing: -0.3px;
    }
    .hub-subtitle {
      font-size: 0.82rem;
      color: var(--text-muted);
      margin: 0;
    }
    .user-isolation-pill {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      margin-top: 8px;
      padding: 4px 10px;
      border-radius: 999px;
      font-size: 0.74rem;
      font-weight: 600;
      color: #38bdf8;
      background: rgba(56, 189, 248, 0.1);
      border: 1px solid rgba(56, 189, 248, 0.25);
    }
    .btn-close-modal {
      background: transparent;
      border: none;
      color: var(--text-muted);
      font-size: 1.2rem;
      cursor: pointer;
      padding: 4px 8px;
      border-radius: 6px;
      transition: all 0.15s;
    }
    .btn-close-modal:hover {
      background: var(--bg-surface-hover);
      color: var(--text-primary);
    }

    .hub-body {
      display: flex;
      flex-direction: column;
      gap: 16px;
    }

    .hub-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 12px;
      padding: 18px 20px;
      display: flex;
      flex-direction: column;
      gap: 14px;
    }

    .card-head {
      border-bottom: 1px solid var(--border-subtle);
      padding-bottom: 8px;
    }
    .card-title {
      font-size: 0.96rem;
      font-weight: 700;
      color: #38bdf8;
      margin: 0 0 4px 0;
    }
    .card-desc {
      font-size: 0.78rem;
      color: var(--text-muted);
      margin: 0;
    }

    .form-row {
      display: flex;
      flex-direction: column;
      gap: 8px;
    }
    .row-label {
      font-size: 0.8rem;
      font-weight: 700;
      color: var(--text-secondary);
    }

    .provider-pill-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(118px, 1fr));
      gap: 10px;
    }
    .provider-pill {
      background: var(--bg-surface);
      border: 1px solid #26334d;
      border-radius: 8px;
      padding: 10px 8px;
      color: var(--text-secondary);
      font-size: 0.8rem;
      font-weight: 700;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      gap: 6px;
      transition: all 0.15s;
    }
    .provider-pill:hover {
      background: var(--bg-surface-hover);
      border-color: #3b82f6;
    }
    .provider-pill.active {
      border-color: #38bdf8;
      box-shadow: 0 0 12px rgba(56, 189, 248, 0.3);
    }
    .provider-pill.active.gemini { background: rgba(59, 130, 246, 0.2); border-color: #3b82f6; color: #60a5fa; }
    .provider-pill.active.openai { background: rgba(16, 185, 129, 0.2); border-color: #10b981; color: var(--status-success); }
    .provider-pill.active.deepseek { background: rgba(239, 68, 68, 0.2); border-color: #ef4444; color: var(--status-danger); }
    .provider-pill.active.evren {
      background: linear-gradient(135deg, rgba(225, 29, 72, 0.24), rgba(6, 182, 212, 0.18));
      border-color: #f43f5e;
      color: #fda4af;
      box-shadow: 0 0 14px rgba(244, 63, 94, 0.35);
    }
    .key-hint-box.evren-hint {
      background: rgba(225, 29, 72, 0.1);
      border: 1px solid rgba(244, 63, 94, 0.35);
      color: #fecdd3;
    }
    .key-hint-box.evren-hint a {
      color: #38bdf8;
      text-decoration: underline;
    }
    .provider-pill.active.claude { background: rgba(168, 85, 247, 0.2); border-color: #a855f7; color: #c084fc; }
    .provider-pill.active.grok { background: rgba(249, 115, 22, 0.2); border-color: #f97316; color: var(--accent-brand); }
    .provider-pill.active.offline { background: rgba(100, 116, 139, 0.2); border-color: #64748b; color: var(--text-muted); }

    .pill-check {
      font-size: 0.85rem;
      font-weight: 900;
    }

    .model-row {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 16px;
    }
    .field-group {
      display: flex;
      flex-direction: column;
      gap: 6px;
    }

    .hub-select, .hub-input {
      background: var(--bg-input);
      border: 1px solid #26334d;
      border-radius: 8px;
      padding: 9px 12px;
      color: var(--text-primary);
      font-size: 0.82rem;
      outline: none;
      transition: border-color 0.15s;
      width: 100%;
      box-sizing: border-box;
    }
    .hub-select:focus, .hub-input:focus {
      border-color: #38bdf8;
      box-shadow: 0 0 8px rgba(56, 189, 248, 0.25);
    }

    .key-header-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
      margin-bottom: 2px;
      gap: 8px;
      flex-wrap: wrap;
    }
    .key-status-actions {
      display: inline-flex;
      align-items: center;
      gap: 6px;
    }
    .db-persisted-badge {
      font-size: 0.72rem;
      font-weight: 700;
      color: var(--status-success);
      background: rgba(16, 185, 129, 0.15);
      border: 1px solid rgba(16, 185, 129, 0.35);
      border-radius: 6px;
      padding: 2px 8px;
      display: inline-flex;
      align-items: center;
      gap: 4px;
    }
    .db-clear-badge {
      font-size: 0.72rem;
      font-weight: 700;
      color: #fca5a5;
      background: rgba(239, 68, 68, 0.15);
      border: 1px solid rgba(239, 68, 68, 0.35);
      border-radius: 6px;
      padding: 2px 8px;
      display: inline-flex;
      align-items: center;
      gap: 4px;
    }
    .btn-clear-key {
      background: rgba(239, 68, 68, 0.12);
      border: 1px solid rgba(248, 113, 113, 0.35);
      color: #fca5a5;
      font-size: 0.7rem;
      font-weight: 600;
      border-radius: 6px;
      padding: 2px 8px;
      cursor: pointer;
      transition: all 0.15s;
    }
    .btn-clear-key:hover {
      background: rgba(239, 68, 68, 0.25);
      color: var(--text-primary);
    }
    .btn-clear-key.compact {
      padding: 1px 6px;
      font-size: 0.68rem;
    }
    .db-info-subtext {
      font-size: 0.75rem;
      color: var(--status-success);
      margin-top: 4px;
      display: flex;
      align-items: center;
      gap: 4px;
    }
    .db-info-subtext code {
      color: #38bdf8;
      background: var(--bg-surface);
      padding: 1px 4px;
      border-radius: 3px;
    }

    .input-with-toggle {
      display: flex;
      position: relative;
    }
    .key-input {
      padding-right: 40px;
    }
    .btn-eye {
      position: absolute;
      right: 8px;
      top: 50%;
      transform: translateY(-50%);
      background: transparent;
      border: none;
      cursor: pointer;
      font-size: 1rem;
      padding: 4px;
    }

    .vision-grid {
      display: grid;
      grid-template-columns: 1fr 1fr 1fr;
      gap: 16px;
    }
    .vision-field {
      display: flex;
      flex-direction: column;
      gap: 6px;
    }
    .vision-label {
      font-size: 0.76rem;
      font-weight: 700;
      color: var(--text-secondary);
    }

    .checkbox-group {
      display: flex;
      flex-direction: column;
      gap: 12px;
    }
    .checkbox-label {
      display: flex;
      align-items: flex-start;
      gap: 10px;
      cursor: pointer;
    }
    .checkbox-label input {
      margin-top: 3px;
      accent-color: #38bdf8;
      cursor: pointer;
    }
    .checkbox-text {
      display: flex;
      flex-direction: column;
      gap: 2px;
    }
    .checkbox-text strong {
      font-size: 0.82rem;
      color: var(--text-primary);
    }
    .checkbox-text small {
      font-size: 0.74rem;
      color: var(--text-muted);
    }

    /* FOOTER */
    .hub-footer {
      display: grid;
      grid-template-columns: 1fr 1.2fr;
      gap: 20px;
      margin-top: 6px;
      padding-top: 14px;
      border-top: 1px solid var(--border-subtle);
      align-items: flex-start;
    }

    .footer-left-buttons {
      display: flex;
      flex-direction: column;
      gap: 10px;
    }

    .btn-save-ai {
      background: #10b981;
      border: none;
      border-radius: 8px;
      padding: 12px 20px;
      color: #fff;
      font-weight: 700;
      font-size: 0.88rem;
      cursor: pointer;
      transition: all 0.15s;
      box-shadow: 0 4px 14px rgba(16, 185, 129, 0.3);
    }
    .btn-save-ai:hover {
      background: #059669;
      transform: translateY(-1px);
    }

    .btn-test-ai {
      background: #3b82f6;
      border: none;
      border-radius: 8px;
      padding: 10px 18px;
      color: #fff;
      font-weight: 700;
      font-size: 0.84rem;
      cursor: pointer;
      transition: all 0.15s;
    }
    .btn-test-ai:hover {
      background: #2563eb;
    }
    .btn-test-ai:disabled {
      opacity: 0.6;
      cursor: not-allowed;
    }

    .save-toast {
      font-size: 0.78rem;
      color: var(--status-success);
      background: rgba(16, 185, 129, 0.15);
      border: 1px solid rgba(16, 185, 129, 0.3);
      padding: 8px 12px;
      border-radius: 6px;
      animation: fade-in 0.2s;
    }
    .save-toast.error-toast {
      color: var(--status-danger);
      background: rgba(239, 68, 68, 0.15);
      border-color: rgba(239, 68, 68, 0.35);
    }

    .key-hint-box {
      margin-top: 6px;
      font-size: 0.76rem;
      color: var(--text-muted);
      background: var(--bg-surface-subtle);
      border: 1px solid rgba(59, 130, 246, 0.25);
      border-radius: 6px;
      padding: 6px 10px;
      display: flex;
      align-items: center;
      gap: 6px;
    }
    .key-hint-box code {
      color: #38bdf8;
      background: var(--bg-surface);
      padding: 1px 4px;
      border-radius: 3px;
      font-weight: 600;
    }
    .key-hint-box a {
      color: #60a5fa;
      text-decoration: underline;
    }

    /* TERMINAL */
    .terminal-log-box {
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
      padding: 10px 14px;
      font-family: Consolas, "Courier New", monospace;
      font-size: 0.75rem;
      display: flex;
      flex-direction: column;
      gap: 6px;
      min-height: 95px;
    }
    .terminal-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      border-bottom: 1px solid var(--border-subtle);
      padding-bottom: 4px;
    }
    .terminal-title {
      color: var(--text-muted);
      font-weight: 700;
      font-size: 0.7rem;
    }
    .terminal-dot.green {
      width: 8px;
      height: 8px;
      border-radius: 50%;
      background: #10b981;
      box-shadow: 0 0 6px #10b981;
    }
    .terminal-content {
      max-height: 90px;
      overflow-y: auto;
      display: flex;
      flex-direction: column;
      gap: 3px;
    }
    .terminal-line {
      color: #a7f3d0;
      white-space: pre-wrap;
      word-break: break-all;
    }
    .terminal-line.error {
      color: var(--status-danger);
    }

    @keyframes fade-in {
      from { opacity: 0; transform: translateY(-4px); }
      to { opacity: 1; transform: translateY(0); }
    }

    @media (max-width: 767.98px) {
      .providers-grid,
      .models-grid,
      .settings-grid {
        grid-template-columns: 1fr !important;
      }
      .modal-header,
      .modal-footer,
      .settings-header {
        flex-direction: column;
        align-items: stretch;
        gap: 8px;
      }
    }
  `]
})
export class AiModelsSettingsComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  @Input() isModal = false;
  @Output() modalClosed = new EventEmitter<void>();

  private aiService = inject(AiSettingsService);
  private authService = inject(AuthService);
  private transloco = inject(TranslocoService);

  formSettings: AiOptimizationSettings = this.createBlankKeySettings(this.aiService.settings());
  private draftKeys: Record<string, string> = {};
  private pendingClearKeys = new Set<string>();

  get currentUsername(): string {
    return this.authService.currentUser()?.username || '';
  }

  constructor() {
    effect(() => {
      const latest = this.aiService.settings();
      if (!this.isSaving) {
        this.formSettings = this.createBlankKeySettings(latest);
      }
    });
  }

  private createBlankKeySettings(source: AiOptimizationSettings): AiOptimizationSettings {
    return {
      ...source,
      geminiApiKey: '',
      openAiApiKey: '',
      claudeApiKey: '',
      deepSeekApiKey: '',
      evrenApiKey: '',
      grokApiKey: '',
      photoRoomApiKey: '',
      bflApiKey: '',
      ideogramApiKey: ''
    };
  }

  showKey = false;
  showPhotoRoomKey = false;
  showBflKey = false;
  showIdeogramKey = false;
  isTesting = false;
  showToast = false;
  isSaving = false;
  saveErrorMessage = '';

  terminalLogs: TerminalLogEntry[] = [];

  private getCurrentTime(): string {
    const locale = this.transloco.getActiveLang() === 'tr' ? 'tr-TR' : 'en-US';
    return new Date().toLocaleTimeString(locale);
  }

  readonly geminiModels = ['gemini-2.5-flash', 'gemini-2.5-pro', 'gemini-2.0-flash', 'gemini-1.5-flash-latest', 'gemini-1.5-pro-latest'];
  readonly openAiModels = ['gpt-4o', 'gpt-4o-mini', 'o1-preview', 'o3-mini', 'gpt-4-turbo'];
  readonly claudeModels = ['claude-3-7-sonnet-20250219', 'claude-3-5-sonnet-20241022', 'claude-3-5-haiku-20241022'];
  readonly deepSeekModels = ['DeepSeek-V4.1-Flash-1214', 'DeepSeek-V4-Flash', 'DeepSeek-V4-Pro', 'deepseek-chat', 'deepseek-reasoner'];
  readonly evrenModels = ['deepseek-v4.1-flash', 'qwen3.8-flash-next', 'glm-5.3', 'gemma-4-31b', 'qwen3-vl-30b'];
  readonly grokModels = ['grok-3', 'grok-2', 'grok-beta'];

  readonly geminiImageModels = ['gemini-2.5-flash-image', 'imagen-3.0-generate-002'];
  readonly openAiImageModels = ['gpt-image-2.5-flare', 'dall-e-3', 'dall-e-2'];
  readonly generalImageModels = ['flux-pro-1.1', 'ideogram-v4'];

  get activeSummaryKey(): string {
    switch (this.formSettings.provider) {
      case 'Gemini': return 'gemini';
      case 'OpenAI': return 'openAi';
      case 'Claude': return 'claude';
      case 'DeepSeek': return 'deepSeek';
      case 'Evren': return 'evren';
      case 'Grok': return 'grok';
      default: return '';
    }
  }

  get activeSecretFieldName(): string {
    switch (this.formSettings.provider) {
      case 'Gemini': return 'geminiApiKey';
      case 'OpenAI': return 'openAiApiKey';
      case 'Claude': return 'claudeApiKey';
      case 'DeepSeek': return 'deepSeekApiKey';
      case 'Evren': return 'evrenApiKey';
      case 'Grok': return 'grokApiKey';
      default: return '';
    }
  }

  get activeServerKeyStatus(): AiKeyStatusDto | null {
    const key = this.activeSummaryKey;
    if (!key) return null;
    return this.getServerKeyStatus(key);
  }

  getServerKeyStatus(summaryKey: string): AiKeyStatusDto | null {
    const statusMap = this.aiService.keyStatus();
    return statusMap[summaryKey] ?? null;
  }

  isFieldMarkedForClear(fieldName: string): boolean {
    return !!fieldName && this.pendingClearKeys.has(fieldName);
  }

  markKeyForClear(fieldName: string, providerLabel: string): void {
    if (!fieldName) return;
    this.pendingClearKeys.add(fieldName);
    delete this.draftKeys[fieldName];
    const now = this.getCurrentTime();
    this.terminalLogs.push({
      time: now,
      key: 'settings.aiModels.logs.keyCleared',
      params: { provider: providerLabel }
    });
  }

  get hasActiveKeySaved(): boolean {
    const draft = this.currentSelectedApiKey;
    if (draft && draft.trim().length > 6) {
      return true;
    }
    const serverStatus = this.activeServerKeyStatus;
    if (serverStatus?.hasKey && !this.isFieldMarkedForClear(this.activeSecretFieldName)) {
      return true;
    }
    const inMemoryKey = this.aiService.getActiveApiKey(this.formSettings.provider);
    return !!inMemoryKey && inMemoryKey.trim().length > 6 && !this.isFieldMarkedForClear(this.activeSecretFieldName);
  }

  ngOnInit(): void {
    this.formSettings = this.createBlankKeySettings(this.aiService.settings());
    if (!this.formSettings.deepSeekModel || this.formSettings.deepSeekModel === 'deepseek-reasoner') {
      this.formSettings.deepSeekModel = 'DeepSeek-V4-Flash';
    }
    const now = this.getCurrentTime();
    this.terminalLogs.push({ time: now, key: 'settings.aiModels.logs.dbConnected' });
    if (this.aiService.migratedLegacyKeys()) {
      this.terminalLogs.push({ time: now, key: 'settings.aiModels.logs.legacyMigrated', level: 'success' });
    }
    this.terminalLogs.push({
      time: now,
      key: 'settings.aiModels.logs.activeProvider',
      params: { provider: this.formSettings.provider, model: this.aiService.activeModelName() }
    });
    if (this.hasActiveKeySaved) {
      this.terminalLogs.push({ time: now, key: 'settings.aiModels.logs.activeKeyReady' });
    }
  }

  selectProvider(prov: AiOptimizationSettings['provider']): void {
    this.formSettings.provider = prov;
    if (prov === 'DeepSeek' && (!this.formSettings.deepSeekModel || this.formSettings.deepSeekModel === 'deepseek-reasoner')) {
      this.formSettings.deepSeekModel = 'DeepSeek-V4-Flash';
    }
    if (prov === 'Evren' && !this.formSettings.evrenModel) {
      this.formSettings.evrenModel = 'deepseek-v4.1-flash';
    }
    const now = this.getCurrentTime();
    this.terminalLogs.push({
      time: now,
      key: 'settings.aiModels.logs.providerSelected',
      params: { provider: prov }
    });
  }

  get currentSelectedModel(): string {
    switch (this.formSettings.provider) {
      case 'Gemini': return this.formSettings.geminiModel;
      case 'OpenAI': return this.formSettings.openAiModel;
      case 'Claude': return this.formSettings.claudeModel;
      case 'DeepSeek': return this.formSettings.deepSeekModel;
      case 'Evren': return this.formSettings.evrenModel || 'deepseek-v4.1-flash';
      case 'Grok': return this.formSettings.grokModel;
      default: return 'offline';
    }
  }

  set currentSelectedModel(val: string) {
    switch (this.formSettings.provider) {
      case 'Gemini': this.formSettings.geminiModel = val; break;
      case 'OpenAI': this.formSettings.openAiModel = val; break;
      case 'Claude': this.formSettings.claudeModel = val; break;
      case 'DeepSeek': this.formSettings.deepSeekModel = val; break;
      case 'Evren': this.formSettings.evrenModel = val; break;
      case 'Grok': this.formSettings.grokModel = val; break;
    }
  }

  get currentSelectedImageModel(): string {
    switch (this.formSettings.provider) {
      case 'Gemini': return this.formSettings.geminiImageModel;
      case 'OpenAI': return this.formSettings.openAiImageModel;
      default: return 'flux-pro-1.1';
    }
  }

  set currentSelectedImageModel(val: string) {
    switch (this.formSettings.provider) {
      case 'Gemini': this.formSettings.geminiImageModel = val; break;
      case 'OpenAI': this.formSettings.openAiImageModel = val; break;
    }
  }

  get currentSelectedApiKey(): string {
    const field = this.activeSecretFieldName;
    return field ? (this.draftKeys[field] || '') : '';
  }

  set currentSelectedApiKey(val: string) {
    const field = this.activeSecretFieldName;
    if (!field) return;
    this.draftKeys[field] = val;
    if (val && val.trim().length > 0) {
      this.pendingClearKeys.delete(field);
    }
  }

  get photoRoomDraftKey(): string {
    return this.draftKeys['photoRoomApiKey'] || '';
  }

  set photoRoomDraftKey(val: string) {
    this.draftKeys['photoRoomApiKey'] = val;
    if (val && val.trim().length > 0) {
      this.pendingClearKeys.delete('photoRoomApiKey');
    }
  }

  get bflDraftKey(): string {
    return this.draftKeys['bflApiKey'] || '';
  }

  set bflDraftKey(val: string) {
    this.draftKeys['bflApiKey'] = val;
    if (val && val.trim().length > 0) {
      this.pendingClearKeys.delete('bflApiKey');
    }
  }

  get ideogramDraftKey(): string {
    return this.draftKeys['ideogramApiKey'] || '';
  }

  set ideogramDraftKey(val: string) {
    this.draftKeys['ideogramApiKey'] = val;
    if (val && val.trim().length > 0) {
      this.pendingClearKeys.delete('ideogramApiKey');
    }
  }

  getAvailableModels(): string[] {
    switch (this.formSettings.provider) {
      case 'Gemini': return this.geminiModels;
      case 'OpenAI': return this.openAiModels;
      case 'Claude': return this.claudeModels;
      case 'DeepSeek': return this.deepSeekModels;
      case 'Evren': return this.evrenModels;
      case 'Grok': return this.grokModels;
      default: return ['offline-heuristic'];
    }
  }

  getAvailableImageModels(): string[] {
    switch (this.formSettings.provider) {
      case 'Gemini': return this.geminiImageModels;
      case 'OpenAI': return this.openAiImageModels;
      default: return this.generalImageModels;
    }
  }

  onModelDropdownChange(): void {
    const now = this.getCurrentTime();
    this.terminalLogs.push({
      time: now,
      key: 'settings.aiModels.logs.modelSelected',
      params: { model: this.currentSelectedModel }
    });
  }

  async runQuickApiTest(): Promise<void> {
    this.isTesting = true;
    const now = this.getCurrentTime();
    const prov = this.formSettings.provider;
    const key = this.currentSelectedApiKey;
    const model = this.formSettings.customModel || this.currentSelectedModel;

    this.terminalLogs.push({
      time: now,
      key: 'settings.aiModels.logs.testStarted',
      params: { provider: prov, model }
    });

    const result = await this.aiService.testApiConnection(prov, key, model);
    const endNow = this.getCurrentTime();
    this.terminalLogs.push({
      time: endNow,
      rawMessage: result.message,
      level: result.success ? 'success' : 'error'
    });
    this.isTesting = false;
    this._onPushCdr.markForCheck();
  }

  onAllowSilentFallbackChange(): void {
    if (this.formSettings.allowSilentOfflineFallback) {
      this.formSettings.strictNeverOffline = false;
      const now = this.getCurrentTime();
      this.terminalLogs.push({
        time: now,
        key: 'settings.aiModels.logs.policySilentFallback'
      });
    }
  }

  onStrictNeverOfflineChange(): void {
    if (this.formSettings.strictNeverOffline) {
      this.formSettings.allowSilentOfflineFallback = false;
      const now = this.getCurrentTime();
      this.terminalLogs.push({
        time: now,
        key: 'settings.aiModels.logs.policyStrictLive'
      });
    }
  }

  async saveAndActivate(): Promise<void> {
    if (this.isSaving) return;
    this.isSaving = true;
    this.saveErrorMessage = '';
    const now = this.getCurrentTime();
    this.terminalLogs.push({
      time: now,
      key: 'settings.aiModels.logs.savingToDb'
    });

    const payloadToSave: AiOptimizationSettings = {
      ...this.formSettings,
      geminiApiKey: (this.draftKeys['geminiApiKey'] || '').trim(),
      openAiApiKey: (this.draftKeys['openAiApiKey'] || '').trim(),
      claudeApiKey: (this.draftKeys['claudeApiKey'] || '').trim(),
      deepSeekApiKey: (this.draftKeys['deepSeekApiKey'] || '').trim(),
      evrenApiKey: (this.draftKeys['evrenApiKey'] || '').trim(),
      grokApiKey: (this.draftKeys['grokApiKey'] || '').trim(),
      photoRoomApiKey: (this.draftKeys['photoRoomApiKey'] || '').trim(),
      bflApiKey: (this.draftKeys['bflApiKey'] || '').trim(),
      ideogramApiKey: (this.draftKeys['ideogramApiKey'] || '').trim()
    };
    const clearKeys = Array.from(this.pendingClearKeys);

    const result = await this.aiService.saveSettings(payloadToSave, clearKeys);
    const endNow = this.getCurrentTime();

    if (result.success) {
      this.draftKeys = {};
      this.pendingClearKeys.clear();
      this.terminalLogs.push({
        time: endNow,
        key: 'settings.aiModels.logs.saveSuccess',
        level: 'success'
      });
      this.terminalLogs.push({
        time: endNow,
        key: 'settings.aiModels.logs.newActiveBadge',
        params: { badge: this.aiService.activeBadgeText() }
      });
      if (this.formSettings.strictNeverOffline) {
        this.terminalLogs.push({
          time: endNow,
          key: 'settings.aiModels.logs.activeRuleStrict'
        });
      } else if (this.formSettings.allowSilentOfflineFallback) {
        this.terminalLogs.push({
          time: endNow,
          key: 'settings.aiModels.logs.activeRuleSilent'
        });
      }
      if (this.hasActiveKeySaved) {
        this.terminalLogs.push({
          time: endNow,
          key: 'settings.aiModels.logs.keyVerified',
          level: 'success'
        });
      }

      this.showToast = true;
      this.isSaving = false;
      this._onPushCdr.markForCheck();
      scheduleOnPushTimeout(this._onPushCdr, () => {
        this.showToast = false;
        if (this.isModal) {
          this.closeModal();
        }
      }, 1500);
    } else {
      this.isSaving = false;
      this.saveErrorMessage = result.message || this.transloco.translate('settings.aiModels.errors.saveFailed');
      this.terminalLogs.push({
        time: endNow,
        key: 'settings.aiModels.logs.saveError',
        params: { message: this.saveErrorMessage },
        level: 'error'
      });
      this._onPushCdr.markForCheck();
    }
  }

  closeModal(): void {
    this.aiService.closeAiSettingsModal();
    this.modalClosed.emit();
  }
}
