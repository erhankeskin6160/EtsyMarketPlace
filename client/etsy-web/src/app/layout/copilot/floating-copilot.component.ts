import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, ElementRef, ViewChild, HostListener, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef, effect } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { StoreAiAssistantService, AssistantChatMessage, ChatAttachment } from '../../core/services/store-ai-assistant.service';
import { CopilotSessionStorageService, CopilotChatSession } from '../../core/services/copilot-session-storage.service';
import { AiSettingsService } from '../../core/services/ai-settings.service';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import { Router } from '@angular/router';
import { AiLogoComponent } from '../../core/components/ai-logo.component';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-floating-copilot',
  standalone: true,
  imports: [CommonModule, FormsModule, AiLogoComponent, TranslocoDirective],
  providers: [provideTranslocoScope('copilot')],
  template: `
    <ng-container *transloco="let t">
    <!-- FLOATING BUTTON -->
    <div class="floating-btn-wrap" *ngIf="!isOpen" (click)="toggleOpen()">
      <button class="copilot-fab" [title]="t('copilot.fab.title', { provider: activeProvider })">
        <app-ai-logo [provider]="activeProvider" [size]="20"></app-ai-logo>
        <span class="fab-label">{{ t('copilot.fab.label', { provider: activeProvider }) }}</span>
      </button>
    </div>

    <!-- EXPANDED CHAT WINDOW -->
    <div 
      class="copilot-window" 
      *ngIf="isOpen"
      (dragover)="onDragOver($event)"
      (dragleave)="onDragLeave($event)"
      (drop)="onDrop($event)">

      <!-- DRAG OVERLAY -->
      <div class="drag-drop-overlay" *ngIf="isDraggingOver">
        <div class="drop-card">
          <span class="drop-icon">📂</span>
          <h4>{{ t('copilot.dragDrop.title') }}</h4>
          <p>{{ t('copilot.dragDrop.subtitle') }}</p>
        </div>
      </div>

      <div class="window-header">
        <div class="header-info">
          <app-ai-logo [provider]="activeProvider" [size]="22"></app-ai-logo>
          <div class="header-titles">
            <h4 class="copilot-title" [title]="activeSession?.title || t('copilot.header.defaultTitle', { provider: activeProvider })">
              {{ activeSession?.title || t('copilot.header.defaultTitle', { provider: activeProvider }) }}
            </h4>
            <span class="copilot-sub">
              {{ activeModel }} • 1$ = {{ (etsyApi.exchangeRate() || 49.73).toFixed(2) }} ₺
            </span>
          </div>
        </div>
        <div class="header-actions">
          <button class="btn-new-chat" (click)="startNewChat()" [title]="t('copilot.header.newChatTitle')">
            <span class="btn-plus">＋</span>
            <span class="btn-text">{{ t('copilot.header.newChatBtn') }}</span>
          </button>
          <button class="btn-icon" [class.active]="isHistoryOpen" (click)="toggleHistoryDrawer()" [title]="t('copilot.header.historyTitle')">
            📜<span *ngIf="savedSessions.length > 0" class="history-count-badge">{{ savedSessions.length }}</span>
          </button>
          <button class="btn-icon" (click)="openAiSettingsModal()" [title]="t('copilot.header.settingsTitle')">⚙️</button>
          <button class="btn-icon" (click)="clearChat()" [title]="t('copilot.header.clearTitle')">🗑️</button>
          <button class="btn-close" (click)="toggleOpen()" [title]="t('copilot.header.closeTitle')">×</button>
        </div>
      </div>

      <!-- SOHBET GEÇMİŞİ ÇEKMECESİ (HISTORY DRAWER) -->
      <div class="history-drawer" *ngIf="isHistoryOpen">
        <div class="history-drawer-header">
          <span class="history-drawer-title">{{ t('copilot.history.title', { count: savedSessions.length }) }}</span>
          <button class="btn-close-drawer" (click)="toggleHistoryDrawer()" [title]="t('copilot.header.closeTitle')">✕</button>
        </div>
        <div class="history-list">
          <div *ngIf="savedSessions.length === 0" class="history-empty">
            {{ t('copilot.history.empty') }}
          </div>
          <div 
            *ngFor="let s of savedSessions" 
            class="history-card"
            [class.active]="s.id === activeSession?.id"
            (click)="selectSession(s)">
            <div class="history-card-body">
              <div class="history-card-title">{{ s.title }}</div>
              <div *ngIf="getLastUserQuery(s)" class="history-card-preview">
                ❓ {{ getLastUserQuery(s) }}
              </div>
              <div class="history-card-sub">
                <span>{{ t('copilot.history.messageCount', { count: s.messages.length }) }}</span>
                <span>•</span>
                <span>{{ formatSessionDate(s.updatedAt) }}</span>
                <span *ngIf="isGeneratingSession(s.id)" class="session-running-badge">
                  <span class="pulsing-dot"></span> {{ t('copilot.history.generating') }}
                </span>
              </div>
            </div>
            <button class="btn-del-session" (click)="deleteSession($event, s.id)" [title]="t('copilot.history.deleteTitle')">🗑️</button>
          </div>
        </div>
      </div>

      <!-- MESSAGES STREAM -->
      <div class="messages-container" #scrollArea>
        <div *ngFor="let msg of messages" class="msg-bubble" [ngClass]="msg.sender">
          <div class="msg-author">{{ msg.sender === 'user' ? t('copilot.messages.authorUser') : t('copilot.messages.authorAssistant', { provider: activeProvider }) }}</div>

          <!-- ATTACHMENTS IN USER MESSAGE -->
          <div *ngIf="msg.attachments && msg.attachments.length > 0" class="msg-attachments-wrap">
            <div *ngFor="let att of msg.attachments" class="att-card" [ngClass]="att.type">
              <div *ngIf="att.type === 'image' && att.dataUrl" class="att-img-card" (click)="openImageModal(att.dataUrl)" [title]="t('copilot.messages.zoomTitle')">
                <div class="att-img-viewport">
                  <img [src]="att.dataUrl" class="att-thumb-contain" [alt]="t('copilot.messages.attachedImageAlt')" />
                  <span class="att-zoom-badge">{{ t('copilot.messages.zoomBadge') }}</span>
                </div>
                <div class="att-card-footer">
                  <span class="att-name-label" [title]="att.name">{{ att.name || t('copilot.messages.defaultImageName') }}</span>
                  <span class="att-size-label">{{ (att.size / 1024).toFixed(0) }} KB</span>
                </div>
              </div>

              <div *ngIf="att.type !== 'image'" class="msg-att-doc">
                <span class="doc-icon">{{ att.type === 'excel' ? '📊' : (att.type === 'pdf' ? '📄' : '📝') }}</span>
                <span class="doc-name">{{ att.name }}</span>
                <span class="doc-size">({{ (att.size / 1024).toFixed(0) }} KB)</span>
              </div>
            </div>
          </div>

          <div class="msg-text" [innerHTML]="msg.text"></div>
          <span class="msg-time">{{ msg.time }}</span>
        </div>

        <div *ngIf="isThinking && activeStreamingHtml" class="msg-bubble assistant streaming">
          <div class="msg-author">
            {{ t('copilot.messages.authorAssistant', { provider: activeProvider }) }}
            <span class="streaming-badge">{{ t('copilot.messages.streamingLabel') }}</span>
          </div>
          <div *ngIf="assistantAi.liveToolStatus()" class="streaming-status-pill">{{ assistantAi.liveToolStatus() }}</div>
          <div class="msg-text" [innerHTML]="activeStreamingHtml"></div>
        </div>

        <div *ngIf="isThinking && !activeStreamingHtml" class="msg-bubble assistant thinking">
          <div class="typing-dots">
            <span></span><span></span><span></span>
          </div>
          <span class="thinking-text">{{ assistantAi.liveToolStatus() || t('copilot.messages.thinkingFallback', { provider: activeProvider }) }}</span>
        </div>
      </div>

      <!-- QUICK ACTION CHIPS -->
      <div class="quick-prompts">
        <button class="q-chip" (click)="askLiveMarketAnalysis()">{{ t('copilot.quickChips.liveMarket') }}</button>
        <button class="q-chip" (click)="askNetProfit()">{{ t('copilot.quickChips.netProfit') }}</button>
        <button class="q-chip" (click)="askMissingCosts()">{{ t('copilot.quickChips.missingCosts') }}</button>
        <button class="q-chip" (click)="askProductViability()">{{ t('copilot.quickChips.productViability') }}</button>
        <button class="q-chip" (click)="askPricingAdvice()">{{ t('copilot.quickChips.pricingAdvice') }}</button>
        <button class="q-chip" (click)="askTrendingModels()">{{ t('copilot.quickChips.trendingModels') }}</button>
      </div>

      <!-- ATTACHMENT STAGING BAR (ABOVE INPUT) -->
      <div class="attachment-staging-bar" *ngIf="pendingAttachments.length > 0">
        <div class="staging-list">
          <div *ngFor="let att of pendingAttachments; let i = index" class="staging-item">
            <img *ngIf="att.type === 'image' && att.dataUrl" [src]="att.dataUrl" class="staging-thumb" />
            <span *ngIf="att.type === 'excel'" class="staging-badge excel">📊</span>
            <span *ngIf="att.type === 'pdf'" class="staging-badge pdf">📄</span>
            <span *ngIf="att.type === 'text'" class="staging-badge text">📝</span>
            <span class="staging-info">
              <span class="staging-name" [title]="att.name">{{ att.name }}</span>
              <span class="staging-size">{{ (att.size / 1024).toFixed(0) }} KB</span>
            </span>
            <button type="button" class="btn-remove-att" (click)="removeAttachment(i)" [title]="t('copilot.attachments.removeTitle')">✕</button>
          </div>
        </div>
        <button type="button" class="btn-clear-all-att" (click)="clearAttachments()" [title]="t('copilot.attachments.clearAllTitle')">{{ t('copilot.attachments.clearAllBtn') }}</button>
      </div>

      <!-- INPUT BAR -->
      <div class="input-bar">
        <!-- HIDDEN FILE INPUT -->
        <input 
          type="file" 
          #fileInput 
          multiple 
          (change)="onFileSelected($event)" 
          accept="image/*,.pdf,.xlsx,.xls,.csv,.tsv,.txt,.json,.log,.md" 
          style="display: none" />

        <button 
          type="button" 
          class="btn-attach" 
          (click)="triggerFileInput()" 
          [title]="t('copilot.input.attachTitle')">
          📎
        </button>

        <input 
          type="text" 
          [(ngModel)]="userInput" 
          (keyup.enter)="sendMessage()"
          [placeholder]="t('copilot.input.placeholder')" 
          class="chat-input" />

        <button 
          class="btn-send" 
          [disabled]="(!userInput.trim() && pendingAttachments.length === 0) || isThinking" 
          (click)="sendMessage()">
          ➤
        </button>
      </div>
    </div>

    <!-- IMAGE PREVIEW MODAL -->
    <div class="image-modal-overlay" *ngIf="previewImageUrl" (click)="previewImageUrl = null">
      <div class="image-modal-content" (click)="$event.stopPropagation()">
        <img [src]="previewImageUrl" class="modal-large-img" />
        <button class="btn-close-modal" (click)="previewImageUrl = null">✕</button>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .floating-btn-wrap {
      position: fixed;
      bottom: 66px;
      right: 18px;
      z-index: var(--z-copilot);
    }
    .copilot-fab {
      display: flex;
      align-items: center;
      gap: 8px;
      padding: 9px 15px;
      background: var(--bg-surface-elevated);
      border: 1px solid var(--accent-brand-border);
      border-radius: 999px;
      color: var(--text-primary);
      font-weight: 600;
      font-size: 0.8rem;
      cursor: pointer;
      box-shadow: var(--shadow-md);
      transition: transform 150ms ease-out, border-color 150ms ease-out, background-color 150ms ease-out;
    }
    .copilot-fab:hover {
      transform: translateY(-2px);
      border-color: var(--accent-brand);
      background: var(--bg-surface-hover);
    }

    .copilot-window {
      position: fixed;
      bottom: 24px;
      right: 24px;
      width: 460px;
      height: min(640px, calc(100dvh - 48px));
      background: var(--bg-surface);
      border: 1px solid var(--border-strong);
      border-radius: var(--radius-lg);
      display: flex;
      flex-direction: column;
      box-shadow: var(--shadow-lg);
      z-index: var(--z-copilot);
      overflow: hidden;
      animation: slide-up 180ms ease-out;
    }
    @keyframes slide-up {
      from { transform: translateY(12px); opacity: 0; }
      to { transform: translateY(0); opacity: 1; }
    }

    /* DRAG DROP OVERLAY */
    .drag-drop-overlay {
      position: absolute;
      inset: 0;
      background: var(--bg-backdrop);
      z-index: 50;
      display: flex;
      align-items: center;
      justify-content: center;
      pointer-events: none;
      border: 2px dashed var(--accent-brand);
      border-radius: var(--radius-lg);
    }
    .drop-card {
      text-align: center;
      color: var(--text-primary);
      background: var(--bg-surface-elevated);
      padding: 20px 28px;
      border-radius: var(--radius-md);
      border: 1px solid var(--border-subtle);
    }
    .drop-icon {
      font-size: 2rem;
      display: block;
      margin-bottom: 8px;
    }
    .drop-card h4 {
      margin: 0 0 4px 0;
      font-size: 1rem;
      font-weight: 700;
      color: var(--accent-brand);
    }
    .drop-card p {
      margin: 0;
      font-size: 0.8rem;
      color: var(--text-muted);
    }

    .window-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 12px 14px;
      background: var(--bg-surface-subtle);
      border-bottom: 1px solid var(--border-subtle);
    }
    .header-info {
      display: flex;
      align-items: center;
      gap: 10px;
      overflow: hidden;
      max-width: 58%;
    }
    .header-titles {
      overflow: hidden;
    }
    .copilot-title {
      margin: 0;
      font-size: 0.88rem;
      font-weight: 700;
      color: var(--text-primary);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .copilot-sub {
      display: block;
      font-size: 0.7rem;
      color: var(--text-muted);
      margin-top: 1px;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
      font-variant-numeric: tabular-nums;
    }
    .header-actions {
      display: flex;
      align-items: center;
      gap: 4px;
    }
    .btn-new-chat {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      background: var(--accent-brand-soft);
      border: 1px solid var(--accent-brand-border);
      color: var(--accent-brand);
      border-radius: var(--radius-sm);
      padding: 4px 8px;
      font-size: 0.72rem;
      font-weight: 600;
      cursor: pointer;
      transition: background-color 150ms ease-out, color 150ms ease-out;
    }
    .btn-new-chat:hover {
      background: var(--accent-brand);
      color: var(--accent-brand-foreground);
    }
    .btn-icon, .btn-close {
      background: transparent;
      border: none;
      color: var(--text-muted);
      font-size: 0.95rem;
      cursor: pointer;
      padding: 4px 6px;
      border-radius: var(--radius-sm);
      transition: background-color 150ms ease-out, color 150ms ease-out;
    }
    .btn-icon:hover, .btn-close:hover {
      color: var(--text-primary);
      background: var(--bg-surface-hover);
    }
    .btn-icon.active {
      background: var(--accent-brand-soft);
      color: var(--accent-brand);
      border: 1px solid var(--accent-brand-border);
    }

    /* History Drawer */
    .history-drawer {
      position: absolute;
      top: 57px;
      left: 0;
      right: 0;
      bottom: 0;
      background: var(--bg-surface);
      z-index: 100;
      display: flex;
      flex-direction: column;
      border-bottom-left-radius: var(--radius-lg);
      border-bottom-right-radius: var(--radius-lg);
    }
    .history-drawer-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 10px 14px;
      border-bottom: 1px solid var(--border-subtle);
      background: var(--bg-surface-subtle);
    }
    .history-drawer-title {
      font-size: 0.82rem;
      font-weight: 700;
      color: var(--text-primary);
    }
    .btn-close-drawer {
      background: transparent;
      border: none;
      color: var(--text-muted);
      font-size: 0.88rem;
      cursor: pointer;
      padding: 2px 6px;
      border-radius: 4px;
    }
    .btn-close-drawer:hover {
      color: var(--text-primary);
      background: var(--bg-surface-hover);
    }
    .history-list {
      flex: 1;
      overflow-y: auto;
      padding: 10px;
      display: flex;
      flex-direction: column;
      gap: 6px;
    }
    .history-empty {
      padding: 28px 16px;
      text-align: center;
      color: var(--text-muted);
      font-size: 0.8rem;
    }
    .history-card {
      display: flex;
      align-items: center;
      justify-content: space-between;
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      border-radius: var(--radius-sm);
      padding: 9px 11px;
      cursor: pointer;
      transition: background-color 150ms ease-out, border-color 150ms ease-out;
    }
    .history-card:hover {
      background: var(--bg-surface-hover);
      border-color: var(--border-strong);
    }
    .history-card.active {
      border-color: var(--accent-brand-border);
      background: var(--accent-brand-soft);
    }
    .history-card-body {
      flex: 1;
      overflow: hidden;
      margin-right: 8px;
    }
    .history-card-title {
      font-size: 0.8rem;
      font-weight: 600;
      color: var(--text-primary);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
      display: block;
    }
    .history-card-preview {
      font-size: 0.72rem;
      color: var(--text-secondary);
      margin-top: 2px;
      margin-bottom: 3px;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .history-count-badge {
      display: inline-block;
      margin-left: 3px;
      font-size: 0.65rem;
      font-weight: 700;
      color: var(--accent-brand);
      background: var(--accent-brand-soft);
      border-radius: 10px;
      padding: 0 4px;
    }
    .history-card-sub {
      display: flex;
      align-items: center;
      gap: 6px;
      font-size: 0.68rem;
      color: var(--text-muted);
      margin-top: 3px;
      flex-wrap: wrap;
    }
    .session-running-badge {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      color: var(--accent-brand);
      font-weight: 600;
      font-size: 0.68rem;
      background: var(--accent-brand-soft);
      padding: 1px 6px;
      border-radius: 4px;
    }
    .session-running-badge .pulsing-dot {
      width: 5px;
      height: 5px;
      border-radius: 50%;
      background-color: var(--accent-brand);
    }
    .btn-del-session {
      background: transparent;
      border: none;
      color: var(--text-muted);
      font-size: 0.82rem;
      cursor: pointer;
      padding: 4px 6px;
      border-radius: 4px;
    }
    .btn-del-session:hover {
      color: var(--status-danger);
      background: var(--status-danger-soft);
    }

    .messages-container {
      flex: 1;
      overflow-y: auto;
      padding: 14px;
      display: flex;
      flex-direction: column;
      gap: 12px;
      background: var(--bg-canvas);
    }
    .msg-bubble {
      max-width: 88%;
      padding: 10px 14px;
      border-radius: var(--radius-md);
      font-size: 0.83rem;
      line-height: 1.5;
      word-break: break-word;
    }
    .msg-bubble.user {
      align-self: flex-end;
      background: var(--accent-brand);
      color: var(--accent-brand-foreground);
      border-bottom-right-radius: 3px;
    }
    .msg-bubble.assistant {
      align-self: flex-start;
      background: var(--bg-surface);
      color: var(--text-primary);
      border-bottom-left-radius: 3px;
      border: 1px solid var(--border-subtle);
      box-shadow: var(--shadow-xs);
    }
    .msg-author {
      font-size: 0.68rem;
      font-weight: 700;
      opacity: 0.72;
      margin-bottom: 4px;
    }
    .msg-time {
      display: block;
      font-size: 0.64rem;
      opacity: 0.6;
      margin-top: 5px;
      text-align: right;
    }

    /* Table & Formatting Enhancements */
    .copilot-table-wrap {
      width: 100%;
      overflow-x: auto;
      margin: 8px 0;
      border-radius: var(--radius-sm);
      border: 1px solid var(--border-subtle);
      background: var(--bg-surface-subtle);
    }
    .copilot-table {
      width: 100%;
      border-collapse: collapse;
      font-size: 0.75rem;
      color: var(--text-primary);
      white-space: nowrap;
    }
    .copilot-table th {
      background: var(--bg-surface-hover);
      color: var(--text-primary);
      font-weight: 700;
      padding: 7px 10px;
      text-align: left;
      border-bottom: 1px solid var(--border-subtle);
    }
    .copilot-table td {
      padding: 6px 10px;
      border-bottom: 1px solid var(--border-subtle);
    }
    .copilot-table tr:last-child td {
      border-bottom: none;
    }
    .copilot-h2 {
      font-size: 1rem;
      font-weight: 700;
      color: var(--text-primary);
      margin: 10px 0 5px 0;
    }
    .copilot-h3 {
      font-size: 0.9rem;
      font-weight: 700;
      color: var(--text-primary);
      margin: 9px 0 4px 0;
      border-bottom: 1px solid var(--border-subtle);
      padding-bottom: 3px;
    }
    .copilot-h4 {
      font-size: 0.84rem;
      font-weight: 700;
      color: var(--text-secondary);
      margin: 8px 0 3px 0;
    }
    .copilot-quote {
      border-left: 3px solid var(--accent-brand);
      background: var(--accent-brand-soft);
      margin: 8px 0;
      padding: 6px 10px;
      border-radius: 0 6px 6px 0;
      font-style: italic;
      color: var(--text-secondary);
    }
    .copilot-list {
      margin: 4px 0;
      padding-left: 18px;
    }
    .copilot-list li {
      margin-bottom: 3px;
      color: var(--text-primary);
    }
    .copilot-hr {
      border: none;
      border-top: 1px solid var(--border-subtle);
      margin: 10px 0;
    }
    .copilot-inline-code {
      background: var(--bg-surface-subtle);
      color: var(--accent-brand);
      padding: 1px 5px;
      border-radius: 4px;
      font-size: 0.74rem;
      font-family: 'JetBrains Mono', monospace;
    }

    /* Message Attachments */
    .msg-attachments-wrap {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
      margin-bottom: 8px;
    }
    .att-card {
      max-width: 100%;
    }
    .att-img-card {
      display: flex;
      flex-direction: column;
      width: 180px;
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      border-radius: var(--radius-sm);
      overflow: hidden;
      cursor: pointer;
    }
    .att-img-card:hover {
      border-color: var(--accent-brand);
    }
    .att-img-viewport {
      width: 100%;
      height: 112px;
      position: relative;
      background: var(--bg-canvas);
      display: flex;
      align-items: center;
      justify-content: center;
      overflow: hidden;
      padding: 4px;
    }
    .att-thumb-contain {
      max-width: 100%;
      max-height: 100%;
      width: auto;
      height: auto;
      object-fit: contain;
      display: block;
      border-radius: 4px;
    }
    .att-zoom-badge {
      position: absolute;
      bottom: 6px;
      right: 6px;
      background: var(--bg-surface-elevated);
      color: var(--text-primary);
      font-size: 0.65rem;
      font-weight: 600;
      padding: 2px 6px;
      border-radius: 4px;
      border: 1px solid var(--border-subtle);
      opacity: 0;
      transition: opacity 150ms ease-out;
    }
    .att-img-card:hover .att-zoom-badge {
      opacity: 1;
    }
    .att-card-footer {
      display: flex;
      align-items: center;
      justify-content: space-between;
      padding: 5px 8px;
      background: var(--bg-surface);
      border-top: 1px solid var(--border-subtle);
      font-size: 0.68rem;
    }
    .att-name-label {
      max-width: 115px;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      color: var(--text-primary);
      font-weight: 500;
    }
    .att-size-label {
      color: var(--text-muted);
    }
    .msg-att-doc {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      padding: 4px 8px;
      border-radius: var(--radius-sm);
      font-size: 0.72rem;
    }
    .doc-name {
      max-width: 160px;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .doc-size {
      opacity: 0.7;
    }

    .thinking {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .typing-dots span {
      display: inline-block;
      width: 6px;
      height: 6px;
      background: var(--accent-brand);
      border-radius: 50%;
      margin-right: 3px;
      animation: bounce 1.4s infinite both;
    }
    .typing-dots span:nth-child(1) { animation-delay: -0.32s; }
    .typing-dots span:nth-child(2) { animation-delay: -0.16s; }
    @keyframes bounce {
      0%, 80%, 100% { transform: scale(0); }
      40% { transform: scale(1); }
    }
    .thinking-text {
      font-size: 0.78rem;
      color: var(--text-muted);
      font-style: italic;
    }
    .streaming-badge {
      display: inline-block;
      margin-left: 6px;
      padding: 1px 6px;
      border-radius: 999px;
      font-size: 0.65rem;
      font-weight: 600;
      color: var(--accent-brand);
      background: var(--accent-brand-soft);
      border: 1px solid var(--accent-brand-border);
    }
    .streaming-status-pill {
      font-size: 0.72rem;
      color: var(--text-muted);
      margin-bottom: 6px;
    }

    .quick-prompts {
      display: flex;
      gap: 6px;
      padding: 8px 12px;
      background: var(--bg-surface);
      border-top: 1px solid var(--border-subtle);
      overflow-x: auto;
      scrollbar-width: none;
    }
    .quick-prompts::-webkit-scrollbar { display: none; }
    .q-chip {
      white-space: nowrap;
      padding: 5px 10px;
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      border-radius: 999px;
      color: var(--text-secondary);
      font-size: 0.72rem;
      font-weight: 600;
      cursor: pointer;
      transition: background-color 150ms ease-out, border-color 150ms ease-out, color 150ms ease-out;
    }
    .q-chip:hover {
      background: var(--accent-brand-soft);
      border-color: var(--accent-brand-border);
      color: var(--accent-brand);
    }

    /* ATTACHMENT STAGING BAR */
    .attachment-staging-bar {
      display: flex;
      align-items: center;
      justify-content: space-between;
      padding: 8px 12px;
      background: var(--bg-surface-subtle);
      border-top: 1px solid var(--border-subtle);
      gap: 8px;
      overflow-x: auto;
    }
    .staging-list {
      display: flex;
      align-items: center;
      gap: 8px;
      overflow-x: auto;
      scrollbar-width: none;
    }
    .staging-list::-webkit-scrollbar { display: none; }
    .staging-item {
      display: flex;
      align-items: center;
      gap: 6px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: var(--radius-sm);
      padding: 4px 8px;
      font-size: 0.72rem;
      white-space: nowrap;
    }
    .staging-thumb {
      width: 24px;
      height: 24px;
      object-fit: cover;
      border-radius: 4px;
    }
    .staging-badge {
      font-size: 0.9rem;
    }
    .staging-info {
      display: flex;
      flex-direction: column;
      line-height: 1.2;
    }
    .staging-name {
      max-width: 110px;
      overflow: hidden;
      text-overflow: ellipsis;
      color: var(--text-primary);
      font-weight: 600;
    }
    .staging-size {
      color: var(--text-muted);
      font-size: 0.65rem;
    }
    .btn-remove-att {
      background: transparent;
      border: none;
      color: var(--status-danger);
      font-size: 0.75rem;
      cursor: pointer;
      padding: 2px 4px;
      border-radius: 4px;
    }
    .btn-clear-all-att {
      background: transparent;
      border: none;
      color: var(--text-muted);
      font-size: 0.7rem;
      cursor: pointer;
      white-space: nowrap;
      padding: 4px 6px;
      border-radius: 6px;
    }
    .btn-clear-all-att:hover {
      color: var(--status-danger);
      background: var(--status-danger-soft);
    }

    .input-bar {
      display: flex;
      align-items: center;
      padding: 10px 12px;
      background: var(--bg-surface-subtle);
      border-top: 1px solid var(--border-subtle);
      gap: 8px;
    }
    .btn-attach {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: var(--radius-sm);
      width: 36px;
      height: 36px;
      color: var(--text-secondary);
      font-size: 1rem;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      flex-shrink: 0;
    }
    .btn-attach:hover {
      border-color: var(--accent-brand);
      color: var(--accent-brand);
    }
    .chat-input {
      flex: 1;
      background: var(--bg-input);
      border: 1px solid var(--border-subtle);
      border-radius: var(--radius-sm);
      padding: 8px 12px;
      color: var(--text-primary);
      font-size: 0.84rem;
      outline: none;
    }
    .chat-input:focus {
      border-color: var(--border-focus);
    }
    .btn-send {
      width: 36px;
      height: 36px;
      background: var(--accent-brand);
      border: none;
      border-radius: var(--radius-sm);
      color: var(--accent-brand-foreground);
      font-size: 1rem;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      flex-shrink: 0;
    }
    .btn-send:hover:not(:disabled) {
      background: var(--accent-brand-hover);
    }
    .btn-send:disabled {
      opacity: 0.45;
      cursor: not-allowed;
    }

    /* IMAGE MODAL */
    .image-modal-overlay {
      position: fixed;
      inset: 0;
      background: var(--bg-backdrop);
      z-index: var(--z-ai-hub-modal);
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 24px;
    }
    .image-modal-content {
      position: relative;
      max-width: 90vw;
      max-height: 90dvh;
    }
    .modal-large-img {
      max-width: 100%;
      max-height: 85dvh;
      border-radius: var(--radius-md);
      box-shadow: var(--shadow-lg);
      border: 1px solid var(--border-strong);
    }
    .btn-close-modal {
      position: absolute;
      top: -14px;
      right: -14px;
      width: 34px;
      height: 34px;
      border-radius: 50%;
      background: var(--status-danger);
      border: 2px solid var(--bg-surface);
      color: #ffffff;
      font-size: 1rem;
      font-weight: 700;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
    }

    @media (max-width: 767.98px) {
      .floating-btn-wrap {
        bottom: calc(var(--bottom-nav-height, 62px) + var(--safe-bottom, 0px) + 12px);
        right: 12px;
      }
      .copilot-fab {
        padding: 8px 12px;
        font-size: 0.78rem;
        min-height: 40px;
        gap: 6px;
      }
      .copilot-window {
        bottom: calc(var(--bottom-nav-height, 62px) + var(--safe-bottom, 0px) + 8px);
        right: 12px;
        width: calc(100vw - 24px);
        height: min(600px, calc(100dvh - var(--bottom-nav-height, 62px) - 80px));
      }
    }

    @media (max-width: 639.98px) {
      .copilot-window {
        inset: 0;
        width: 100%;
        height: 100dvh;
        max-height: 100dvh;
        border-radius: 0;
        border: none;
        padding-bottom: var(--safe-bottom, 0px);
      }
      .btn-close-modal {
        top: 10px;
        right: 10px;
      }
    }
  `]
})
export class FloatingCopilotComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private transloco = inject(TranslocoService);
  @ViewChild('scrollArea') scrollArea!: ElementRef;
  @ViewChild('fileInput') fileInputRef!: ElementRef<HTMLInputElement>;

  isOpen = false;
  generatingSessionIds = new Set<string>();

  get isThinking(): boolean {
    return this.activeSession ? this.generatingSessionIds.has(this.activeSession.id) : false;
  }

  isGeneratingSession(sessionId: string): boolean {
    return this.generatingSessionIds.has(sessionId);
  }
  isDraggingOver = false;
  userInput = '';
  previewImageUrl: string | null = null;

  pendingAttachments: ChatAttachment[] = [];

  public assistantAi = inject(StoreAiAssistantService);
  public aiSettings = inject(AiSettingsService);
  public etsyApi = inject(EtsyApiService);
  public sessionStorage = inject(CopilotSessionStorageService);
  public router = inject(Router);

  activeSession: CopilotChatSession | null = null;
  savedSessions: CopilotChatSession[] = [];
  isHistoryOpen = false;
  messages: AssistantChatMessage[] = [];

  get activeProvider(): string {
    return this.assistantAi.getActiveProvider();
  }

  get activeModel(): string {
    return this.assistantAi.getActiveModel();
  }

  get activeStreamingHtml(): string {
    const id = this.activeSession?.id;
    if (!id) return '';
    return this.assistantAi.streamingReplyHtmlBySession()[id] || '';
  }

  constructor() {
    effect(() => {
      const streamMap = this.assistantAi.streamingReplyHtmlBySession();
      const activeId = this.activeSession?.id;
      if (activeId && streamMap[activeId]) {
        this._onPushCdr.markForCheck();
        this.scrollToBottom();
      }
    });
  }

  async ngOnInit(): Promise<void> {
    if (typeof window !== 'undefined') {
      (window as Window & { __copilotNavigate?: (route: string) => void }).__copilotNavigate = (route: string) => {
        this.router.navigateByUrl(route);
      };
    }
    await firstValueFrom(this.transloco.selectTranslate('fab.label', { provider: '' }, 'copilot')).catch(() => {});
    await this.loadActiveSession();
    await this.refreshSavedSessionsList();
    this._onPushCdr.markForCheck();
  }

  private getDateLocale(): string {
    return this.transloco.getActiveLang() === 'tr' ? 'tr-TR' : 'en-US';
  }

  /**
   * Listen to global paste event (Ctrl + V)
   */
  @HostListener('window:paste', ['$event'])
  onPaste(event: ClipboardEvent): void {
    if (!this.isOpen) return;

    const items = event.clipboardData?.items;
    if (!items || items.length === 0) return;

    let hasHandledMedia = false;
    for (let i = 0; i < items.length; i++) {
      const item = items[i];
      if (item.type.indexOf('image') !== -1) {
        const file = item.getAsFile();
        if (file) {
          this.processSingleFile(file);
          hasHandledMedia = true;
        }
      }
    }

    if (hasHandledMedia) {
      event.preventDefault();
      return;
    }

    // Check if pasted content is tabular text (from Excel / Google Sheets)
    const textData = event.clipboardData?.getData('text/plain');
    if (textData && textData.includes('\t') && textData.includes('\n')) {
      const tableMarkdown = this.convertTsvToMarkdownTable(textData);
      if (tableMarkdown) {
        this.pendingAttachments.push({
          id: 'att_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
          name: this.transloco.translate('copilot.attachments.clipboardTableName'),
          type: 'excel',
          mimeType: 'text/tab-separated-values',
          size: new Blob([textData]).size,
          extractedText: tableMarkdown
        });
        event.preventDefault();
      }
    }
  }

  onDragOver(e: DragEvent): void {
    e.preventDefault();
    e.stopPropagation();
    this.isDraggingOver = true;
  }

  onDragLeave(e: DragEvent): void {
    e.preventDefault();
    e.stopPropagation();
    this.isDraggingOver = false;
  }

  onDrop(e: DragEvent): void {
    e.preventDefault();
    e.stopPropagation();
    this.isDraggingOver = false;

    const files = e.dataTransfer?.files;
    if (files && files.length > 0) {
      this.processFiles(files);
    }
  }

  triggerFileInput(): void {
    if (this.fileInputRef) {
      this.fileInputRef.nativeElement.value = '';
      this.fileInputRef.nativeElement.click();
    }
  }

  onFileSelected(e: Event): void {
    const input = e.target as HTMLInputElement | null;
    const files = input?.files;
    if (files && files.length > 0) {
      this.processFiles(files);
    }
  }

  processFiles(fileList: FileList | File[]): void {
    const arr = Array.from(fileList);
    for (const file of arr) {
      this.processSingleFile(file);
    }
  }

  processSingleFile(file: File): void {
    const mime = file.type.toLowerCase();
    const name = file.name.toLowerCase();

    // 1. IMAGES (png, jpg, jpeg, webp, gif)
    if (mime.startsWith('image/')) {
      const reader = new FileReader();
      reader.onload = (e: ProgressEvent<FileReader>) => {
        const result = typeof e.target?.result === 'string' ? e.target.result : '';
        this.pendingAttachments.push({
          id: 'att_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
          name: file.name || this.transloco.translate('copilot.messages.defaultImageName'),
          type: 'image',
          mimeType: file.type || 'image/png',
          size: file.size,
          dataUrl: result
        });
        this._onPushCdr.markForCheck();
      };
      reader.readAsDataURL(file);
      return;
    }

    // 2. CSV & TSV
    if (name.endsWith('.csv') || name.endsWith('.tsv') || mime === 'text/csv' || mime.includes('tab-separated')) {
      const reader = new FileReader();
      reader.onload = (e: ProgressEvent<FileReader>) => {
        const text = typeof e.target?.result === 'string' ? e.target.result : '';
        const formatted = name.endsWith('.tsv') 
          ? this.convertTsvToMarkdownTable(text) 
          : this.convertCsvToMarkdownTable(text);
        this.pendingAttachments.push({
          id: 'att_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
          name: file.name,
          type: 'excel',
          mimeType: file.type || 'text/csv',
          size: file.size,
          extractedText: formatted
        });
        this._onPushCdr.markForCheck();
      };
      reader.readAsText(file);
      return;
    }

    // 3. EXCEL (.xlsx, .xls)
    if (name.endsWith('.xlsx') || name.endsWith('.xls') || mime.includes('spreadsheet') || mime.includes('excel')) {
      const reader = new FileReader();
      reader.onload = async (e: ProgressEvent<FileReader>) => {
        const buffer = e.target?.result as ArrayBuffer;
        const extracted = await this.extractTextFromBinary(buffer, file.name);
        this.pendingAttachments.push({
          id: 'att_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
          name: file.name,
          type: 'excel',
          mimeType: file.type || 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
          size: file.size,
          extractedText: extracted
        });
        this._onPushCdr.markForCheck();
      };
      reader.readAsArrayBuffer(file);
      return;
    }

    // 4. PDF (.pdf)
    if (name.endsWith('.pdf') || mime === 'application/pdf') {
      const reader = new FileReader();
      reader.onload = (e: ProgressEvent<FileReader>) => {
        const dataUrl = typeof e.target?.result === 'string' ? e.target.result : '';
        const extracted = this.extractTextFromPdfDataUrl(dataUrl, file.name);
        this.pendingAttachments.push({
          id: 'att_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
          name: file.name,
          type: 'pdf',
          mimeType: 'application/pdf',
          size: file.size,
          dataUrl,
          extractedText: extracted
        });
        this._onPushCdr.markForCheck();
      };
      reader.readAsDataURL(file);
      return;
    }

    // 5. TEXT / JSON / LOG / MD
    const reader = new FileReader();
    reader.onload = (e: ProgressEvent<FileReader>) => {
      const text = typeof e.target?.result === 'string' ? e.target.result : '';
      this.pendingAttachments.push({
        id: 'att_' + Date.now() + '_' + Math.random().toString(36).substring(2, 6),
        name: file.name,
        type: 'text',
        mimeType: file.type || 'text/plain',
        size: file.size,
        extractedText: text
      });
      this._onPushCdr.markForCheck();
    };
    reader.readAsText(file);
  }

  removeAttachment(index: number): void {
    this.pendingAttachments.splice(index, 1);
  }

  clearAttachments(): void {
    this.pendingAttachments = [];
  }

  openImageModal(url?: string): void {
    if (url) {
      this.previewImageUrl = url;
    }
  }

  async loadActiveSession(): Promise<void> {
    const activeId = this.sessionStorage.getActiveSessionId();
    if (activeId) {
      const existing = await this.sessionStorage.getSession(activeId);
      if (existing && existing.messages && existing.messages.length > 0) {
        const hasUserMessages = existing.messages.some(m => m.sender === 'user');
        if (hasUserMessages) {
          this.activeSession = existing;
          this.messages = existing.messages;
          this.assistantAi.setConversationHistory(existing.conversationHistory || []);
          return;
        }
      }
    }

    const all = await this.sessionStorage.getAllSessions();
    const sessionWithUser = all.find(s => s.messages && s.messages.some(m => m.sender === 'user'));
    if (sessionWithUser) {
      this.activeSession = sessionWithUser;
      this.messages = sessionWithUser.messages;
      this.assistantAi.setConversationHistory(sessionWithUser.conversationHistory || []);
      this.sessionStorage.setActiveSessionId(sessionWithUser.id);
      return;
    }

    if (all.length > 0 && all[0].messages && all[0].messages.length > 0) {
      this.activeSession = all[0];
      this.messages = all[0].messages;
      this.assistantAi.setConversationHistory(all[0].conversationHistory || []);
      this.sessionStorage.setActiveSessionId(all[0].id);
      return;
    }

    this.startNewChat(false);
  }

  getLastUserQuery(s: CopilotChatSession): string {
    if (!s || !s.messages) return '';
    const userMsgs = s.messages.filter(m => m.sender === 'user');
    if (userMsgs.length === 0) return '';
    const last = userMsgs[userMsgs.length - 1].text || '';
    const cleaned = last.replace(/<[^>]*>/g, '').trim();
    return cleaned.length > 36 ? cleaned.slice(0, 34) + '...' : cleaned;
  }

  async refreshSavedSessionsList(): Promise<void> {
    this.savedSessions = await this.sessionStorage.getAllSessions();
  }

  toggleHistoryDrawer(): void {
    this.isHistoryOpen = !this.isHistoryOpen;
    if (this.isHistoryOpen) {
      this.refreshSavedSessionsList();
    }
  }

  startNewChat(savePrevious = true): void {
    if (savePrevious && this.activeSession && this.messages.length > 0) {
      this.syncCurrentSession();
    }

    this.assistantAi.resetConversation();
    this.clearAttachments();
    this.activeSession = this.sessionStorage.createNewSession(this.transloco.translate('copilot.session.newChatTitle'));
    this.initWelcomeMessage();
    this.syncCurrentSession();
    this.refreshSavedSessionsList();
    this.isHistoryOpen = false;
  }

  async selectSession(s: CopilotChatSession): Promise<void> {
    this.syncCurrentSession();
    const freshSession = (await this.sessionStorage.getSession(s.id)) || s;
    this.activeSession = freshSession;
    this.messages = freshSession.messages || [];
    this.assistantAi.setConversationHistory(freshSession.conversationHistory || []);
    this.sessionStorage.setActiveSessionId(freshSession.id);
    this.isHistoryOpen = false;
    scheduleOnPushTimeout(this._onPushCdr, () => this.scrollToBottom(), 50);
  }

  async deleteSession(e: Event, id: string): Promise<void> {
    e.stopPropagation();
    await this.sessionStorage.deleteSession(id);
    if (this.activeSession?.id === id) {
      this.startNewChat(false);
    } else {
      await this.refreshSavedSessionsList();
    }
  }

  formatSessionDate(ts: number): string {
    const d = new Date(ts);
    const now = new Date();
    const locale = this.getDateLocale();
    if (d.toDateString() === now.toDateString()) {
      return d.toLocaleTimeString(locale, { hour: '2-digit', minute: '2-digit' });
    }
    return d.toLocaleDateString(locale, { day: 'numeric', month: 'short' });
  }

  private syncCurrentSession(): void {
    if (!this.activeSession) return;
    this.activeSession.messages = [...this.messages];
    this.activeSession.conversationHistory = this.assistantAi.getConversationHistory();
    this.activeSession.updatedAt = Date.now();
    this.sessionStorage.saveSession(this.activeSession);
  }

  private initWelcomeMessage(): void {
    const rate = this.etsyApi.exchangeRate() || 49.73;
    const now = new Date().toLocaleTimeString(this.getDateLocale(), { hour: '2-digit', minute: '2-digit' });
    this.messages = [
      {
        sender: 'assistant',
        text: this.transloco.translate('copilot.welcome.html', {
          provider: this.activeProvider,
          rate: rate.toFixed(2)
        }),
        time: now,
        provider: this.activeProvider,
        model: this.activeModel
      }
    ];
  }

  toggleOpen(): void {
    this.isOpen = !this.isOpen;
    if (this.isOpen) {
      this.assistantAi.refreshStoreSnapshot();
      scheduleOnPushTimeout(this._onPushCdr, () => this.scrollToBottom(), 100);
    }
  }

  openAiSettingsModal(): void {
    this.aiSettings.isAiModalOpen.set(true);
  }

  async clearChat(): Promise<void> {
    if (this.activeSession) {
      await this.sessionStorage.deleteSession(this.activeSession.id);
    }
    this.assistantAi.resetConversation();
    this.clearAttachments();
    this.startNewChat(false);
  }

  sendPrompt(promptText: string): void {
    this.userInput = promptText;
    this.sendMessage();
  }

  askLiveMarketAnalysis(): void {
    this.sendPrompt(this.transloco.translate('copilot.quickPrompts.liveMarket'));
  }

  askNetProfit(): void {
    this.sendPrompt(this.transloco.translate('copilot.quickPrompts.netProfit'));
  }

  askMissingCosts(): void {
    this.sendPrompt(this.transloco.translate('copilot.quickPrompts.missingCosts'));
  }

  askProductViability(): void {
    this.sendPrompt(this.transloco.translate('copilot.quickPrompts.productViability'));
  }

  askPricingAdvice(): void {
    this.sendPrompt(this.transloco.translate('copilot.quickPrompts.pricingAdvice'));
  }

  askTrendingModels(): void {
    this.sendPrompt(this.transloco.translate('copilot.quickPrompts.trendingModels'));
  }

  sendMessage(): void {
    const text = this.userInput.trim();
    const attachmentsToSend = [...this.pendingAttachments];

    // Command Check: /clear, /temizle, clear
    if (text.toLowerCase() === '/clear' || text.toLowerCase() === '/temizle' || text.toLowerCase() === 'clear') {
      this.userInput = '';
      this.clearChat();
      return;
    }

    if ((!text && attachmentsToSend.length === 0) || this.isThinking) return;

    if (!this.activeSession) return;
    const targetSession = this.activeSession;
    const targetSessionId = targetSession.id;

    // Auto-derive session title if it's the first message
    const defaultNewTitle = this.transloco.translate('copilot.session.newChatTitle');
    if (!targetSession.title || targetSession.title === 'Yeni Sohbet' || targetSession.title === 'New Chat' || targetSession.title === defaultNewTitle) {
      let derivedTitle = text || (attachmentsToSend.length > 0 ? attachmentsToSend[0].name : this.transloco.translate('copilot.session.defaultReviewTitle'));
      derivedTitle = derivedTitle.replace(/\.(png|jpg|jpeg|webp|gif|pdf|xlsx|csv)$/i, '').trim();
      if (derivedTitle.length > 32) {
        derivedTitle = derivedTitle.substring(0, 30) + '...';
      }
      targetSession.title = derivedTitle;
    }

    const displayText = text || (attachmentsToSend.length === 1 
      ? this.transloco.translate('copilot.attachments.singlePrompt', { name: attachmentsToSend[0].name })
      : this.transloco.translate('copilot.attachments.multiPrompt', { count: attachmentsToSend.length }));

    const now = new Date().toLocaleTimeString(this.getDateLocale(), { hour: '2-digit', minute: '2-digit' });
    const userMsg: AssistantChatMessage = {
      sender: 'user',
      text: displayText,
      time: now,
      attachments: attachmentsToSend
    };
    this.messages.push(userMsg);
    targetSession.messages = [...this.messages];
    this.syncCurrentSession();

    // Snapshot this session's history before initiating background LLM call
    const sessionHistorySnapshot = targetSession.conversationHistory ? [...targetSession.conversationHistory] : [];

    this.userInput = '';
    this.clearAttachments();
    this.generatingSessionIds.add(targetSessionId);
    this.refreshSavedSessionsList();
    scheduleOnPushTimeout(this._onPushCdr, () => this.scrollToBottom(), 50);

    this.assistantAi.generateResponse(displayText, attachmentsToSend, sessionHistorySnapshot, targetSessionId).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (res) => {
        this.generatingSessionIds.delete(targetSessionId);
        const assistantMsg: AssistantChatMessage = {
          sender: 'assistant',
          text: res.replyHtml,
          time: new Date().toLocaleTimeString(this.getDateLocale(), { hour: '2-digit', minute: '2-digit' }),
          provider: this.activeProvider,
          model: this.activeModel
        };

        if (this.activeSession && this.activeSession.id === targetSessionId) {
          this.messages.push(assistantMsg);
          this.activeSession.conversationHistory = res.updatedHistory;
          this.assistantAi.setConversationHistory(res.updatedHistory);
          this.syncCurrentSession();
          this.refreshSavedSessionsList();
          scheduleOnPushTimeout(this._onPushCdr, () => this.scrollToBottom(), 50);
        } else {
          // LLM completed in background while user switched to another session!
          // Persist directly to the target session in IndexedDB without disturbing active view
          this.sessionStorage.appendMessageToSession(targetSessionId, assistantMsg, res.updatedHistory).then(() => {
            this.refreshSavedSessionsList();
            this._onPushCdr.markForCheck();
          });
        }
      },
      error: () => {
        this.generatingSessionIds.delete(targetSessionId);
        const errorMsg: AssistantChatMessage = {
          sender: 'assistant',
          text: this.transloco.translate('copilot.errors.connectionDelay'),
          time: new Date().toLocaleTimeString(this.getDateLocale(), { hour: '2-digit', minute: '2-digit' }),
          provider: this.activeProvider,
          model: this.activeModel
        };

        if (this.activeSession && this.activeSession.id === targetSessionId) {
          this.messages.push(errorMsg);
          this.syncCurrentSession();
          this.refreshSavedSessionsList();
          scheduleOnPushTimeout(this._onPushCdr, () => this.scrollToBottom(), 50);
        } else {
          this.sessionStorage.appendMessageToSession(targetSessionId, errorMsg).then(() => {
            this.refreshSavedSessionsList();
            this._onPushCdr.markForCheck();
          });
        }
      }
    });
  }

  private scrollToBottom(): void {
    try {
      if (this.scrollArea) {
        this.scrollArea.nativeElement.scrollTop = this.scrollArea.nativeElement.scrollHeight;
      }
    } catch {}
  }

  // ── DOCUMENT & TABLE FORMATTING HELPERS ───────────────────────────────────

  private convertCsvToMarkdownTable(csvText: string): string {
    const lines = csvText.split(/\r?\n/).map(l => l.trim()).filter(l => l.length > 0);
    if (lines.length === 0) return csvText;

    const parsedRows = lines.map(line => {
      // Split by comma or semicolon
      const sep = line.includes(';') ? ';' : ',';
      return line.split(sep).map(cell => cell.replace(/^["']|["']$/g, '').trim());
    });

    if (parsedRows.length === 0) return csvText;

    let md = '';
    const header = parsedRows[0];
    md += '| ' + header.join(' | ') + ' |\n';
    md += '| ' + header.map(() => '---').join(' | ') + ' |\n';

    for (let i = 1; i < Math.min(parsedRows.length, 50); i++) {
      md += '| ' + parsedRows[i].join(' | ') + ' |\n';
    }
    if (parsedRows.length > 50) {
      md += `\n${this.transloco.translate('copilot.extract.csvTruncated', { total: parsedRows.length })}\n`;
    }
    return md;
  }

  private convertTsvToMarkdownTable(tsvText: string): string {
    const lines = tsvText.split(/\r?\n/).map(l => l.trim()).filter(l => l.length > 0);
    if (lines.length === 0) return tsvText;

    const parsedRows = lines.map(line => line.split('\t').map(c => c.trim()));
    if (parsedRows.length === 0) return tsvText;

    let md = '';
    const header = parsedRows[0];
    md += '| ' + header.join(' | ') + ' |\n';
    md += '| ' + header.map(() => '---').join(' | ') + ' |\n';

    for (let i = 1; i < Math.min(parsedRows.length, 50); i++) {
      md += '| ' + parsedRows[i].join(' | ') + ' |\n';
    }
    return md;
  }

  private extractTextFromPdfDataUrl(dataUrl: string, fileName: string): string {
    try {
      const base64 = dataUrl.split(',')[1];
      const binaryString = atob(base64);
      const textMatches: string[] = [];

      // Extract text enclosed in parenthesis e.g. (Text) Tj or (Text) ' in PDF streams
      const regex = /\(([^)]+)\)\s*(Tj|'|")/g;
      let match;
      while ((match = regex.exec(binaryString)) !== null) {
        const raw = match[1];
        // eslint-disable-next-line no-control-regex
        if (raw && raw.length > 1 && !/^[\x00-\x1F\x7F]+$/.test(raw)) {
          textMatches.push(raw);
        }
      }

      if (textMatches.length > 0) {
        return `${this.transloco.translate('copilot.extract.pdfContent', { fileName })}\n` + textMatches.join(' ').replace(/\s+/g, ' ').substring(0, 4000);
      }
    } catch {}
    return this.transloco.translate('copilot.extract.pdfAttached', { fileName });
  }

  private async extractTextFromBinary(buffer: ArrayBuffer, fileName: string): Promise<string> {
    try {
      const zipEntries = await this.readZipEntries(buffer);
      const sharedStringsXml = zipEntries.get('xl/sharedStrings.xml') || '';
      const sheetXml = zipEntries.get('xl/worksheets/sheet1.xml') || '';
      if (sheetXml) {
        const sharedStrings: string[] = [];
        const siRegex = /<si[^>]*>([\s\S]*?)<\/si>/g;
        let siMatch;
        while ((siMatch = siRegex.exec(sharedStringsXml)) !== null) {
          const tRegex = /<t[^>]*>([\s\S]*?)<\/t>/g;
          let tMatch;
          const parts: string[] = [];
          while ((tMatch = tRegex.exec(siMatch[1])) !== null) {
            parts.push(tMatch[1]);
          }
          sharedStrings.push(parts.join(''));
        }
        const rows: string[][] = [];
        const rowRegex = /<row[^>]*>([\s\S]*?)<\/row>/g;
        let rMatch;
        while ((rMatch = rowRegex.exec(sheetXml)) !== null) {
          const rowCells: string[] = [];
          const cRegex = /<c\s+([^>]*?)(?:\/>|>([\s\S]*?)<\/c>)/g;
          let cMatch;
          while ((cMatch = cRegex.exec(rMatch[1])) !== null) {
            const attrs = cMatch[1] || '';
            const inner = cMatch[2] || '';
            const typeMatch = attrs.match(/\bt="([^"]+)"/);
            const cellType = typeMatch ? typeMatch[1] : '';
            const vMatch = inner.match(/<v[^>]*>([\s\S]*?)<\/v>/);
            const tMatch = inner.match(/<t[^>]*>([\s\S]*?)<\/t>/);
            let val = '';
            if (cellType === 's' && vMatch) {
              const idx = parseInt(vMatch[1], 10);
              val = sharedStrings[idx] ?? vMatch[1];
            } else if (tMatch) {
              val = tMatch[1];
            } else if (vMatch) {
              val = vMatch[1];
            }
            rowCells.push(val.replace(/\|/g, '/').trim());
          }
          if (rowCells.some(c => c.length > 0)) {
            rows.push(rowCells);
          }
        }
        if (rows.length > 0) {
          const header = rows[0];
          let md = `${this.transloco.translate('copilot.extract.excelTable', { fileName, rows: rows.length - 1 })}\n`;
          md += '| ' + header.join(' | ') + ' |\n';
          md += '| ' + header.map(() => '---').join(' | ') + ' |\n';
          for (let i = 1; i < Math.min(rows.length, 60); i++) {
            md += '| ' + rows[i].join(' | ') + ' |\n';
          }
          return md.substring(0, 8000);
        }
      }
      const decoder = new TextDecoder('utf-8', { fatal: false });
      const raw = decoder.decode(buffer);

      // In XLSX, text strings are stored in <t>cell text</t> or <v>123</v>
      const cellMatches: string[] = [];
      const regex = /<t[^>]*>([^<]+)<\/t>/g;
      let match;
      while ((match = regex.exec(raw)) !== null) {
        const val = match[1].trim();
        if (val.length > 0) {
          cellMatches.push(val);
        }
      }

      if (cellMatches.length > 0) {
        return `${this.transloco.translate('copilot.extract.excelCells', { fileName })}\n` + cellMatches.join(' | ').substring(0, 4000);
      }
    } catch {}
    return this.transloco.translate('copilot.extract.excelAttached', { fileName });
  }

  private async readZipEntries(buffer: ArrayBuffer): Promise<Map<string, string>> {
    const result = new Map<string, string>();
    const bytes = new Uint8Array(buffer);
    const view = new DataView(buffer);
    const decoder = new TextDecoder('utf-8');

    let eocdOffset = -1;
    for (let i = bytes.length - 22; i >= 0; i--) {
      if (view.getUint32(i, true) === 0x06054b50) {
        eocdOffset = i;
        break;
      }
    }
    if (eocdOffset < 0) return result;

    const cdCount = view.getUint16(eocdOffset + 10, true);
    let cdOffset = view.getUint32(eocdOffset + 16, true);

    for (let entry = 0; entry < cdCount; entry++) {
      if (view.getUint32(cdOffset, true) !== 0x02014b50) break;
      const compression = view.getUint16(cdOffset + 10, true);
      const compSize = view.getUint32(cdOffset + 20, true);
      const nameLen = view.getUint16(cdOffset + 28, true);
      const extraLen = view.getUint16(cdOffset + 30, true);
      const commentLen = view.getUint16(cdOffset + 32, true);
      const localHeaderOffset = view.getUint32(cdOffset + 42, true);
      const entryName = decoder.decode(bytes.subarray(cdOffset + 46, cdOffset + 46 + nameLen));
      cdOffset += 46 + nameLen + extraLen + commentLen;

      if (!entryName.endsWith('.xml')) continue;
      const localNameLen = view.getUint16(localHeaderOffset + 26, true);
      const localExtraLen = view.getUint16(localHeaderOffset + 28, true);
      const dataStart = localHeaderOffset + 30 + localNameLen + localExtraLen;
      const compData = bytes.subarray(dataStart, dataStart + compSize);

      if (compression === 0) {
        result.set(entryName, decoder.decode(compData));
      } else if (compression === 8 && typeof DecompressionStream !== 'undefined') {
        const ds = new DecompressionStream('deflate-raw');
        const writer = ds.writable.getWriter();
        writer.write(compData);
        writer.close();
        const resp = new Response(ds.readable);
        const text = await resp.text();
        result.set(entryName, text);
      }
    }
    return result;
  }
}
