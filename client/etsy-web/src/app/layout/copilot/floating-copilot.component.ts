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
      z-index: 9999;
    }
    .copilot-fab {
      display: flex;
      align-items: center;
      gap: 8px;
      padding: 9px 15px;
      background: linear-gradient(135deg, #4f46e5, #0ea5e9);
      border: 1px solid rgba(255, 255, 255, 0.2);
      border-radius: 999px;
      color: #fff;
      font-weight: 700;
      font-size: 0.82rem;
      cursor: pointer;
      box-shadow: 0 6px 18px rgba(79, 70, 229, 0.38);
      transition: all 0.25s cubic-bezier(0.4, 0, 0.2, 1);
    }
    .copilot-fab:hover {
      transform: translateY(-2px) scale(1.03);
      box-shadow: 0 12px 30px rgba(14, 165, 233, 0.55);
    }

    .copilot-window {
      position: fixed;
      bottom: 24px;
      right: 28px;
      width: 480px;
      height: 660px;
      background: #0b1120;
      border: 1px solid rgba(255, 255, 255, 0.12);
      border-radius: 20px;
      display: flex;
      flex-direction: column;
      box-shadow: 0 20px 48px rgba(0, 0, 0, 0.75);
      z-index: 10000;
      overflow: hidden;
      animation: slide-up 0.25s ease-out;
    }
    @keyframes slide-up {
      from { transform: translateY(20px); opacity: 0; }
      to { transform: translateY(0); opacity: 1; }
    }

    /* DRAG DROP OVERLAY */
    .drag-drop-overlay {
      position: absolute;
      inset: 0;
      background: rgba(15, 23, 42, 0.92);
      backdrop-filter: blur(4px);
      z-index: 50;
      display: flex;
      align-items: center;
      justify-content: center;
      pointer-events: none;
      border: 2px dashed #38bdf8;
      border-radius: 20px;
    }
    .drop-card {
      text-align: center;
      color: #f8fafc;
    }
    .drop-icon {
      font-size: 3rem;
      display: block;
      margin-bottom: 8px;
      animation: pulse 1.5s infinite;
    }
    .drop-card h4 {
      margin: 0 0 4px 0;
      font-size: 1.1rem;
      font-weight: 700;
      color: #38bdf8;
    }
    .drop-card p {
      margin: 0;
      font-size: 0.8rem;
      color: #94a3b8;
    }

    .window-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 14px 18px;
      background: rgba(15, 23, 42, 0.95);
      border-bottom: 1px solid rgba(255, 255, 255, 0.08);
      backdrop-filter: blur(8px);
    }
    .header-info {
      display: flex;
      align-items: center;
      gap: 12px;
      overflow: hidden;
      max-width: 58%;
    }
    .header-titles {
      overflow: hidden;
    }
    .copilot-title {
      margin: 0;
      font-size: 0.92rem;
      font-weight: 700;
      color: #f8fafc;
      letter-spacing: -0.2px;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .copilot-sub {
      display: block;
      font-size: 0.72rem;
      color: #94a3b8;
      margin-top: 1px;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .header-actions {
      display: flex;
      align-items: center;
      gap: 5px;
    }
    .btn-new-chat {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      background: linear-gradient(135deg, rgba(99, 102, 241, 0.25), rgba(56, 189, 248, 0.25));
      border: 1px solid rgba(99, 102, 241, 0.4);
      color: #38bdf8;
      border-radius: 8px;
      padding: 4px 8px;
      font-size: 0.72rem;
      font-weight: 600;
      cursor: pointer;
      transition: all 0.2s;
    }
    .btn-new-chat:hover {
      background: linear-gradient(135deg, rgba(99, 102, 241, 0.45), rgba(56, 189, 248, 0.45));
      border-color: #38bdf8;
      color: #fff;
      transform: scale(1.03);
    }
    .btn-icon, .btn-close {
      background: transparent;
      border: none;
      color: #94a3b8;
      font-size: 1.05rem;
      cursor: pointer;
      padding: 4px 6px;
      border-radius: 6px;
      transition: all 0.2s;
    }
    .btn-icon:hover, .btn-close:hover {
      color: #f8fafc;
      background: rgba(255, 255, 255, 0.1);
    }
    .btn-icon.active {
      background: rgba(56, 189, 248, 0.2);
      color: #38bdf8;
      border: 1px solid rgba(56, 189, 248, 0.3);
    }

    /* History Drawer */
    .history-drawer {
      position: absolute;
      top: 61px;
      left: 0;
      right: 0;
      bottom: 0;
      background: rgba(11, 17, 32, 0.98);
      backdrop-filter: blur(12px);
      z-index: 100;
      display: flex;
      flex-direction: column;
      animation: fadeIn 0.2s ease-out;
      border-bottom-left-radius: 16px;
      border-bottom-right-radius: 16px;
    }
    .history-drawer-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      padding: 12px 16px;
      border-bottom: 1px solid rgba(255, 255, 255, 0.08);
      background: rgba(15, 23, 42, 0.7);
    }
    .history-drawer-title {
      font-size: 0.85rem;
      font-weight: 700;
      color: #f8fafc;
    }
    .btn-close-drawer {
      background: transparent;
      border: none;
      color: #94a3b8;
      font-size: 0.9rem;
      cursor: pointer;
      padding: 2px 6px;
      border-radius: 4px;
    }
    .btn-close-drawer:hover {
      color: #fff;
      background: rgba(255, 255, 255, 0.1);
    }
    .history-list {
      flex: 1;
      overflow-y: auto;
      padding: 12px;
      display: flex;
      flex-direction: column;
      gap: 8px;
    }
    .history-empty {
      padding: 30px 16px;
      text-align: center;
      color: #64748b;
      font-size: 0.82rem;
    }
    .history-card {
      display: flex;
      align-items: center;
      justify-content: space-between;
      background: #151f32;
      border: 1px solid rgba(255, 255, 255, 0.06);
      border-radius: 10px;
      padding: 10px 12px;
      cursor: pointer;
      transition: all 0.2s;
    }
    .history-card:hover {
      background: #1e293b;
      border-color: rgba(56, 189, 248, 0.3);
      transform: translateX(2px);
    }
    .history-card.active {
      border-color: #6366f1;
      background: rgba(99, 102, 241, 0.15);
    }
    .history-card-body {
      flex: 1;
      overflow: hidden;
      margin-right: 8px;
    }
    .history-card-title {
      font-size: 0.82rem;
      font-weight: 600;
      color: #f1f5f9;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
      display: block;
    }
    .history-card-preview {
      font-size: 0.72rem;
      color: #93c5fd;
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
      color: #38bdf8;
      background: rgba(56, 189, 248, 0.15);
      border-radius: 10px;
      padding: 0 4px;
    }
    .history-card-sub {
      display: flex;
      align-items: center;
      gap: 6px;
      font-size: 0.68rem;
      color: #94a3b8;
      margin-top: 3px;
      flex-wrap: wrap;
    }
    .session-running-badge {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      color: #38bdf8;
      font-weight: 600;
      font-size: 0.68rem;
      background: rgba(14, 165, 233, 0.15);
      padding: 1px 6px;
      border-radius: 4px;
    }
    .session-running-badge .pulsing-dot {
      width: 5px;
      height: 5px;
      border-radius: 50%;
      background-color: #38bdf8;
      animation: pulse-dot 1.2s infinite ease-in-out;
    }
    @keyframes pulse-dot {
      0%, 100% { opacity: 0.3; transform: scale(0.8); }
      50% { opacity: 1; transform: scale(1.2); }
    }
    .btn-del-session {
      background: transparent;
      border: none;
      color: #64748b;
      font-size: 0.85rem;
      cursor: pointer;
      padding: 4px 6px;
      border-radius: 4px;
      transition: all 0.2s;
    }
    .btn-del-session:hover {
      color: #ef4444;
      background: rgba(239, 68, 68, 0.15);
    }

    .messages-container {
      flex: 1;
      overflow-y: auto;
      padding: 16px;
      display: flex;
      flex-direction: column;
      gap: 14px;
      background: #070d19;
    }
    .msg-bubble {
      max-width: 88%;
      padding: 12px 16px;
      border-radius: 14px;
      font-size: 0.84rem;
      line-height: 1.5;
      word-break: break-word;
    }
    .msg-bubble.user {
      align-self: flex-end;
      background: linear-gradient(135deg, #4f46e5, #6366f1);
      color: #ffffff;
      border-bottom-right-radius: 4px;
    }
    .msg-bubble.assistant {
      align-self: flex-start;
      background: #151f32;
      color: #f1f5f9;
      border-bottom-left-radius: 4px;
      border: 1px solid rgba(255, 255, 255, 0.08);
      box-shadow: 0 4px 12px rgba(0,0,0,0.25);
    }
    .msg-author {
      font-size: 0.7rem;
      font-weight: 700;
      color: rgba(255, 255, 255, 0.65);
      margin-bottom: 4px;
    }
    .msg-time {
      display: block;
      font-size: 0.65rem;
      color: rgba(255, 255, 255, 0.4);
      margin-top: 6px;
      text-align: right;
    }

    /* Table & Formatting Enhancements */
    .copilot-table-wrap {
      width: 100%;
      overflow-x: auto;
      margin: 10px 0;
      border-radius: 8px;
      border: 1px solid rgba(255, 255, 255, 0.12);
      background: rgba(15, 23, 42, 0.75);
    }
    .copilot-table {
      width: 100%;
      border-collapse: collapse;
      font-size: 0.76rem;
      color: #e2e8f0;
      white-space: nowrap;
    }
    .copilot-table th {
      background: rgba(56, 189, 248, 0.15);
      color: #38bdf8;
      font-weight: 700;
      padding: 8px 12px;
      text-align: left;
      border-bottom: 1px solid rgba(255, 255, 255, 0.12);
    }
    .copilot-table td {
      padding: 7px 12px;
      border-bottom: 1px solid rgba(255, 255, 255, 0.05);
    }
    .copilot-table tr:last-child td {
      border-bottom: none;
    }
    .copilot-table tr:hover td {
      background: rgba(255, 255, 255, 0.04);
    }
    .copilot-h2 {
      font-size: 1.05rem;
      font-weight: 800;
      color: #38bdf8;
      margin: 12px 0 6px 0;
    }
    .copilot-h3 {
      font-size: 0.95rem;
      font-weight: 700;
      color: #f8fafc;
      margin: 10px 0 4px 0;
      border-bottom: 1px solid rgba(255, 255, 255, 0.08);
      padding-bottom: 3px;
    }
    .copilot-h4 {
      font-size: 0.88rem;
      font-weight: 700;
      color: #cbd5e1;
      margin: 8px 0 3px 0;
    }
    .copilot-quote {
      border-left: 3px solid #6366f1;
      background: rgba(99, 102, 241, 0.1);
      margin: 8px 0;
      padding: 6px 12px;
      border-radius: 0 6px 6px 0;
      font-style: italic;
      color: #cbd5e1;
    }
    .copilot-list {
      margin: 4px 0;
      padding-left: 20px;
    }
    .copilot-list li {
      margin-bottom: 3px;
      color: #e2e8f0;
    }
    .copilot-hr {
      border: none;
      border-top: 1px solid rgba(255, 255, 255, 0.1);
      margin: 12px 0;
    }
    .copilot-inline-code {
      background: rgba(255, 255, 255, 0.1);
      color: #38bdf8;
      padding: 2px 6px;
      border-radius: 4px;
      font-size: 0.75rem;
      font-family: monospace;
    }

    /* Message Attachments */
    .msg-attachments-wrap {
      display: flex;
      flex-wrap: wrap;
      gap: 10px;
      margin-bottom: 8px;
    }
    .att-card {
      max-width: 100%;
    }
    .att-img-card {
      display: flex;
      flex-direction: column;
      width: 190px;
      background: #090e1a;
      border: 1px solid rgba(255, 255, 255, 0.18);
      border-radius: 10px;
      overflow: hidden;
      cursor: pointer;
      box-shadow: 0 4px 14px rgba(0, 0, 0, 0.45);
      transition: all 0.2s cubic-bezier(0.4, 0, 0.2, 1);
    }
    .att-img-card:hover {
      transform: translateY(-2px);
      border-color: #38bdf8;
      box-shadow: 0 6px 18px rgba(56, 189, 248, 0.25);
    }
    .att-img-viewport {
      width: 100%;
      height: 120px;
      position: relative;
      background: #050811;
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
      object-fit: contain; /* NEVER CROPS OR DISTORTS - KESİNLİKLE KIRPMAZ VEYA BOZMAZ */
      display: block;
      border-radius: 4px;
    }
    .att-zoom-badge {
      position: absolute;
      bottom: 6px;
      right: 6px;
      background: rgba(0, 0, 0, 0.75);
      backdrop-filter: blur(4px);
      color: #38bdf8;
      font-size: 0.65rem;
      font-weight: 600;
      padding: 2px 6px;
      border-radius: 4px;
      border: 1px solid rgba(56, 189, 248, 0.3);
      opacity: 0;
      transition: opacity 0.2s;
    }
    .att-img-card:hover .att-zoom-badge {
      opacity: 1;
    }
    .att-card-footer {
      display: flex;
      align-items: center;
      justify-content: space-between;
      padding: 6px 8px;
      background: #0f172a;
      border-top: 1px solid rgba(255, 255, 255, 0.08);
      font-size: 0.68rem;
    }
    .att-name-label {
      max-width: 120px;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      color: #e2e8f0;
      font-weight: 500;
    }
    .att-size-label {
      color: #94a3b8;
    }
    .msg-att-doc {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      background: rgba(0, 0, 0, 0.25);
      border: 1px solid rgba(255, 255, 255, 0.15);
      padding: 4px 8px;
      border-radius: 8px;
      font-size: 0.72rem;
    }
    .doc-name {
      max-width: 160px;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .doc-size {
      color: rgba(255, 255, 255, 0.5);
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
      background: #38bdf8;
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
      color: #94a3b8;
      font-style: italic;
    }
    .streaming-badge {
      display: inline-block;
      margin-left: 6px;
      padding: 1px 6px;
      border-radius: 999px;
      font-size: 0.65rem;
      font-weight: 600;
      color: #38bdf8;
      background: rgba(56, 189, 248, 0.14);
      border: 1px solid rgba(56, 189, 248, 0.3);
    }
    .streaming-status-pill {
      font-size: 0.72rem;
      color: #93c5fd;
      margin-bottom: 6px;
    }

    .quick-prompts {
      display: flex;
      gap: 6px;
      padding: 8px 14px;
      background: #0b1120;
      border-top: 1px solid rgba(255, 255, 255, 0.06);
      overflow-x: auto;
      scrollbar-width: none;
    }
    .quick-prompts::-webkit-scrollbar { display: none; }
    .q-chip {
      white-space: nowrap;
      padding: 6px 12px;
      background: rgba(255, 255, 255, 0.04);
      border: 1px solid rgba(255, 255, 255, 0.1);
      border-radius: 16px;
      color: #cbd5e1;
      font-size: 0.72rem;
      font-weight: 600;
      cursor: pointer;
      transition: all 0.2s;
    }
    .q-chip:hover {
      background: rgba(79, 70, 229, 0.25);
      border-color: #6366f1;
      color: #fff;
    }

    /* ATTACHMENT STAGING BAR */
    .attachment-staging-bar {
      display: flex;
      align-items: center;
      justify-content: space-between;
      padding: 8px 12px;
      background: #0f172a;
      border-top: 1px solid rgba(56, 189, 248, 0.2);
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
      background: #1e293b;
      border: 1px solid rgba(255, 255, 255, 0.1);
      border-radius: 8px;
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
      color: #f1f5f9;
      font-weight: 600;
    }
    .staging-size {
      color: #94a3b8;
      font-size: 0.65rem;
    }
    .btn-remove-att {
      background: transparent;
      border: none;
      color: #ef4444;
      font-size: 0.75rem;
      cursor: pointer;
      padding: 2px 4px;
      border-radius: 4px;
    }
    .btn-remove-att:hover {
      background: rgba(239, 68, 68, 0.2);
    }
    .btn-clear-all-att {
      background: transparent;
      border: none;
      color: #94a3b8;
      font-size: 0.7rem;
      cursor: pointer;
      white-space: nowrap;
      padding: 4px 6px;
      border-radius: 6px;
    }
    .btn-clear-all-att:hover {
      color: #ef4444;
      background: rgba(239, 68, 68, 0.15);
    }

    .input-bar {
      display: flex;
      align-items: center;
      padding: 10px 14px;
      background: #111a2e;
      border-top: 1px solid rgba(255, 255, 255, 0.08);
      gap: 8px;
    }
    .btn-attach {
      background: rgba(255, 255, 255, 0.06);
      border: 1px solid rgba(255, 255, 255, 0.12);
      border-radius: 10px;
      width: 38px;
      height: 38px;
      color: #38bdf8;
      font-size: 1.2rem;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      transition: all 0.2s;
      flex-shrink: 0;
    }
    .btn-attach:hover {
      background: rgba(56, 189, 248, 0.2);
      border-color: #38bdf8;
      transform: scale(1.05);
    }
    .chat-input {
      flex: 1;
      background: #070d19;
      border: 1px solid #1e293b;
      border-radius: 12px;
      padding: 10px 14px;
      color: #fff;
      font-size: 0.85rem;
      outline: none;
      transition: border-color 0.2s;
    }
    .chat-input:focus {
      border-color: #6366f1;
    }
    .btn-send {
      width: 38px;
      height: 38px;
      background: linear-gradient(135deg, #4f46e5, #0ea5e9);
      border: none;
      border-radius: 10px;
      color: white;
      font-size: 1.1rem;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      transition: all 0.2s;
      flex-shrink: 0;
    }
    .btn-send:hover:not(:disabled) {
      transform: scale(1.05);
      background: linear-gradient(135deg, #4338ca, #0284c7);
    }
    .btn-send:disabled {
      opacity: 0.4;
      cursor: not-allowed;
    }

    /* IMAGE MODAL */
    .image-modal-overlay {
      position: fixed;
      inset: 0;
      background: rgba(0, 0, 0, 0.85);
      backdrop-filter: blur(6px);
      z-index: 20000;
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 24px;
    }
    .image-modal-content {
      position: relative;
      max-width: 90vw;
      max-height: 90vh;
    }
    .modal-large-img {
      max-width: 100%;
      max-height: 85vh;
      border-radius: 12px;
      box-shadow: 0 16px 40px rgba(0, 0, 0, 0.8);
      border: 1px solid rgba(255, 255, 255, 0.2);
    }
    .btn-close-modal {
      position: absolute;
      top: -16px;
      right: -16px;
      width: 36px;
      height: 36px;
      border-radius: 50%;
      background: #ef4444;
      border: 2px solid #fff;
      color: white;
      font-size: 1.1rem;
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
