import { CommonModule } from '@angular/common';
import { Component, ElementRef, EventEmitter, HostListener, Input, OnChanges, OnDestroy, Output, SimpleChanges, ViewChild, inject, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import {
  ETSY_VIDEO_MAX_SECONDS,
  ETSY_VIDEO_MIN_SECONDS,
  StagedListingVideo,
  VideoDurationStatus,
  clampTrimRange,
  evaluateVideoMetadata,
  formatVideoBytes,
  formatVideoDuration,
  probeVideoMetadata,
  trimVideoSegmentInBrowser,
  validateListingVideoFile
} from '../../../core/utils/listing-video-media.util';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-listing-video-uploader',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('listings')],
  template: `
    <ng-container *transloco="let t">
      <input
        #videoFileInput
        type="file"
        accept=".mp4,.mov,.webm,.m4v,video/mp4,video/quicktime,video/webm"
        style="display: none"
        (change)="onFileSelected($event)" />

      <!-- EMPTY SQUARE TILE (Matching .img-card rhythm right next to the last photo) -->
      <div
        *ngIf="!video"
        class="video-tile empty-video-tile"
        [class.is-dragover]="isDragOver"
        [class.is-disabled]="disabled || isReadingMetadata"
        role="button"
        tabindex="0"
        [attr.aria-label]="t('listings.videoUploader.addTitle')"
        (click)="openPicker(videoFileInput)"
        (keydown.enter)="openPicker(videoFileInput)"
        (keydown.space)="$event.preventDefault(); openPicker(videoFileInput)"
        (dragover)="onDragOver($event)"
        (dragleave)="onDragLeave($event)"
        (drop)="onDrop($event)">
        <div class="video-badge top-left">🎬 {{ t('listings.videoUploader.badgeLabel') }}</div>
        <div class="video-badge top-right quota">0/1</div>

        <div class="video-thumb-frame empty-frame">
          <div class="empty-icon-ring" [class.pulse]="isReadingMetadata">
            <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              <rect x="2" y="5" width="14" height="14" rx="2.5"></rect>
              <polygon points="16 10 22 6.5 22 17.5 16 14 16 10"></polygon>
              <polygon points="7.5 9.5 12 12 7.5 14.5 7.5 9.5" fill="currentColor" stroke="none"></polygon>
            </svg>
          </div>
          <span class="empty-tile-title">
            {{ isReadingMetadata ? t('listings.videoUploader.readingMeta') : t('listings.videoUploader.addTitle') }}
          </span>
          <span class="empty-tile-sub">{{ t('listings.videoUploader.dropSubtitle') }}</span>
        </div>

        <div class="video-footer-strip muted-spec">
          <span>{{ t('listings.videoUploader.specShort') }}</span>
        </div>
      </div>

      <!-- FILLED SQUARE TILE -->
      <div
        *ngIf="video"
        class="video-tile filled-video-tile"
        [class.status-ok]="durationStatus === 'ok' || durationStatus === 'unknown'"
        [class.status-warn]="durationStatus === 'tooShort' || durationStatus === 'tooLong'"
        (dragover)="onDragOver($event)"
        (dragleave)="onDragLeave($event)"
        (drop)="onDrop($event)">
        <div
          class="video-badge top-left"
          [class.badge-ok]="durationStatus === 'ok' || durationStatus === 'unknown'"
          [class.badge-warn]="durationStatus === 'tooShort' || durationStatus === 'tooLong'">
          🎬 {{ t('listings.videoUploader.badgeLabel') }}
        </div>

        <div class="video-badge top-right duration-pill" [class.trimmed]="video.isTrimmed">
          <span *ngIf="video.isTrimmed">✂️ </span>{{ durationLabel }}
        </div>

        <div
          class="video-thumb-frame preview-frame"
          (click)="openModal(false)">
          <video
            #thumbVideo
            *ngIf="previewUrl"
            [src]="previewUrl"
            muted
            loop
            playsinline
            preload="metadata"
            class="video-thumb-el"
            (mouseenter)="onThumbHoverPlay(thumbVideo)"
            (mouseleave)="onThumbHoverPause(thumbVideo)"></video>
          <div class="play-overlay-pill" aria-hidden="true">▶</div>
          <div class="muted-indicator" [title]="t('listings.videoUploader.mutedRuleBadge')">🔇</div>
        </div>

        <!-- 4-Button Toolbar matching .card-btn-row -->
        <div class="video-btn-row">
          <button
            type="button"
            class="btn-v-action play"
            [disabled]="disabled"
            (click)="openModal(false)"
            [title]="t('listings.videoUploader.previewTooltip')">
            ▶
          </button>
          <button
            type="button"
            class="btn-v-action trim"
            [class.needs-attention]="durationStatus === 'tooLong' || durationStatus === 'tooShort'"
            [disabled]="disabled"
            (click)="openModal(true)"
            [title]="t('listings.videoUploader.trimTooltip')">
            ✂️
          </button>
          <button
            type="button"
            class="btn-v-action replace"
            [disabled]="disabled"
            (click)="openPicker(videoFileInput)"
            [title]="t('listings.videoUploader.replaceTooltip')">
            🔄
          </button>
          <button
            type="button"
            class="btn-v-action delete"
            [disabled]="disabled"
            (click)="clearVideo()"
            [title]="t('listings.videoUploader.removeTooltip')">
            🗑️
          </button>
        </div>

        <!-- Bottom Info / Quick Trim Footer -->
        <div class="video-footer-strip">
          <button
            *ngIf="durationStatus === 'tooLong' || durationStatus === 'tooShort'"
            type="button"
            class="footer-warn-btn"
            (click)="openModal(true)"
            [title]="t('listings.videoUploader.trimTooltip')">
            ⚠️ {{ durationLabel }} · {{ t('listings.videoUploader.trimQuickCta') }}
          </button>
          <span
            *ngIf="durationStatus !== 'tooLong' && durationStatus !== 'tooShort'"
            class="footer-meta-text"
            [class.low-res]="lowResolutionWarning"
            [title]="lowResolutionWarning ? t('listings.videoUploader.lowResWarning') : (video.fileName + ' · ' + sizeLabel)">
            <span *ngIf="lowResolutionWarning">⚠️ </span>{{ resolutionLabel ? (resolutionLabel + ' · ') : '' }}{{ sizeLabel }}
          </span>
        </div>
      </div>

      <!-- DARK-MODE PREVIEW & 3-15s TRIMMER MODAL -->
      <div *ngIf="isModalOpen && video" class="video-modal-backdrop" (click)="closeModal()">
        <div class="video-modal-dialog" (click)="$event.stopPropagation()" role="dialog" aria-modal="true">
          <div class="video-modal-head">
            <div class="modal-title-group">
              <span class="modal-icon">🎬</span>
              <div>
                <h3>{{ t('listings.videoUploader.modalTitle') }}</h3>
                <p class="modal-sub">{{ video.fileName }}</p>
              </div>
            </div>
            <button
              type="button"
              class="btn-modal-close"
              [disabled]="isTrimming"
              (click)="closeModal()"
              [attr.aria-label]="t('listings.videoUploader.closeModalBtn')">
              ✕
            </button>
          </div>

          <div class="video-modal-body">
            <div class="modal-player-wrap">
              <video
                #modalVideoEl
                *ngIf="previewUrl"
                [src]="previewUrl"
                controls
                muted
                playsinline
                preload="metadata"
                class="modal-video-player"
                (timeupdate)="onModalVideoTimeUpdate()"></video>
            </div>

            <!-- Etsy Compliance Chips -->
            <div class="compliance-chips-row">
              <span class="comp-chip">📦 {{ sizeLabel }} / 100 MB</span>
              <span class="comp-chip" [class.warn]="lowResolutionWarning">
                📐 {{ resolutionLabel || t('listings.videoUploader.resUnknown') }}
                <ng-container *ngIf="lowResolutionWarning"> ({{ t('listings.videoUploader.lowResShort') }})</ng-container>
              </span>
              <span
                class="comp-chip"
                [class.ok]="durationStatus === 'ok'"
                [class.warn]="durationStatus === 'tooShort' || durationStatus === 'tooLong'">
                ⏱️ {{ durationLabel }} ·
                {{
                  durationStatus === 'ok'
                    ? t('listings.videoUploader.durationOkBadge')
                    : durationStatus === 'tooLong'
                      ? t('listings.videoUploader.durationTooLongBadge')
                      : durationStatus === 'tooShort'
                        ? t('listings.videoUploader.durationTooShortBadge')
                        : t('listings.videoUploader.durationUnknownBadge')
                }}
              </span>
              <span class="comp-chip muted-rule">🔇 {{ t('listings.videoUploader.mutedRuleBadge') }}</span>
            </div>

            <!-- Trimmer Controls -->
            <div *ngIf="(video.durationSec || 0) > minSeconds" class="trimmer-card" [class.focus-highlight]="trimSectionHighlighted">
              <div class="trimmer-head-row">
                <div>
                  <div class="trimmer-title">✂️ {{ t('listings.videoUploader.trimmerTitle') }}</div>
                  <div class="trimmer-desc">{{ t('listings.videoUploader.trimmerDesc') }}</div>
                </div>
                <span class="trimmer-span-pill" [class.ok]="trimmedSpanSec >= minSeconds && trimmedSpanSec <= maxSeconds">
                  {{ trimStartSec.toFixed(1) }}s → {{ trimEndSec.toFixed(1) }}s ({{ trimmedSpanSec.toFixed(1) }}s)
                </span>
              </div>

              <div class="trimmer-sliders-grid">
                <label class="slider-field">
                  <div class="slider-label-row">
                    <span>{{ t('listings.videoUploader.trimStartLabel') }}</span>
                    <strong>{{ trimStartSec.toFixed(1) }}s</strong>
                  </div>
                  <input
                    type="range"
                    [min]="0"
                    [max]="maxTrimStartSec"
                    step="0.5"
                    [ngModel]="trimStartSec"
                    [disabled]="isTrimming"
                    (ngModelChange)="onTrimStartChange($event)" />
                </label>

                <label class="slider-field">
                  <div class="slider-label-row">
                    <span>{{ t('listings.videoUploader.trimEndLabel') }}</span>
                    <strong>{{ trimEndSec.toFixed(1) }}s</strong>
                  </div>
                  <input
                    type="range"
                    [min]="minTrimEndSec"
                    [max]="totalDurationSec"
                    step="0.5"
                    [ngModel]="trimEndSec"
                    [disabled]="isTrimming"
                    (ngModelChange)="onTrimEndChange($event)" />
                </label>
              </div>

              <div class="timeline-track">
                <div class="timeline-fill" [style.left.%]="trimFillLeftPct" [style.width.%]="trimFillWidthPct"></div>
              </div>

              <!-- Trim Progress Bar -->
              <div *ngIf="isTrimming" class="trim-progress-box">
                <div class="trim-progress-top">
                  <span>{{ t('listings.videoUploader.trimmingProgress', { pct: trimProgressPct }) }}</span>
                  <button type="button" class="btn-cancel-trim" (click)="cancelTrim()">
                    {{ t('listings.videoUploader.cancelTrimBtn') }}
                  </button>
                </div>
                <div class="trim-progress-track">
                  <div class="trim-progress-bar" [style.width.%]="trimProgressPct"></div>
                </div>
              </div>

              <div *ngIf="trimErrorMessage" class="trim-error-banner">⚠️ {{ trimErrorMessage }}</div>

              <div class="trimmer-actions-row">
                <button
                  type="button"
                  class="btn-trim-secondary"
                  [disabled]="isTrimming"
                  (click)="playTrimSelection()">
                  ▶ {{ t('listings.videoUploader.playSelectionBtn') }}
                </button>
                <button
                  type="button"
                  class="btn-trim-primary"
                  [disabled]="isTrimming"
                  (click)="applyTrim()">
                  ✂️ {{ isTrimming ? t('listings.videoUploader.trimmingBtn') : t('listings.videoUploader.trimApplyBtn') }}
                </button>
              </div>
            </div>

            <div *ngIf="durationStatus === 'tooShort'" class="short-warn-banner">
              ⚠️ {{ t('listings.videoUploader.tooShortNotice') }}
            </div>
          </div>

          <div class="video-modal-footer">
            <button type="button" class="btn-modal-done" [disabled]="isTrimming" (click)="closeModal()">
              {{ t('listings.videoUploader.keepCloseBtn') }}
            </button>
          </div>
        </div>
      </div>
    </ng-container>
  `,
  styles: [`
    :host {
      display: block;
      min-width: 0;
    }

    .video-tile {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
      overflow: hidden;
      display: flex;
      flex-direction: column;
      position: relative;
      transition: border-color 0.2s, box-shadow 0.2s, transform 0.15s;
    }

    .empty-video-tile {
      border: 2px dashed rgba(99, 102, 241, 0.55);
      background: linear-gradient(160deg, rgba(30, 41, 59, 0.96), rgba(15, 23, 42, 0.98));
      cursor: pointer;
    }

    .empty-video-tile:hover:not(.is-disabled),
    .video-tile.is-dragover {
      border-color: #38bdf8;
      box-shadow: 0 0 14px rgba(56, 189, 248, 0.28);
    }

    .empty-video-tile.is-disabled {
      opacity: 0.6;
      cursor: not-allowed;
    }

    .filled-video-tile.status-ok {
      border: 2px solid #10b981;
      box-shadow: 0 0 12px rgba(16, 185, 129, 0.22);
    }

    .filled-video-tile.status-warn {
      border: 2px solid #f59e0b;
      box-shadow: 0 0 12px rgba(245, 158, 11, 0.25);
    }

    .video-badge {
      position: absolute;
      top: 5px;
      background: var(--bg-surface);
      color: var(--text-secondary);
      font-size: 0.65rem;
      font-weight: 700;
      padding: 2px 6px;
      border-radius: 4px;
      z-index: 2;
      pointer-events: none;
    }

    .video-badge.top-left {
      left: 5px;
    }

    .video-badge.top-right {
      right: 5px;
    }

    .video-badge.badge-ok {
      background: linear-gradient(135deg, #10b981 0%, #059669 100%);
      color: #ffffff;
    }

    .video-badge.badge-warn {
      background: linear-gradient(135deg, #f59e0b 0%, #d97706 100%);
      color: #ffffff;
    }

    .video-badge.duration-pill {
      font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
      color: var(--text-primary);
      border: 1px solid var(--border-strong);
    }

    .video-badge.duration-pill.trimmed {
      border-color: rgba(56, 189, 248, 0.65);
      color: #bae6fd;
    }

    .video-thumb-frame {
      width: 100%;
      aspect-ratio: 1 / 1;
      background: var(--bg-surface);
      overflow: hidden;
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      position: relative;
    }

    .empty-frame {
      padding: 24px 10px 10px;
      text-align: center;
      gap: 6px;
    }

    .empty-icon-ring {
      width: 44px;
      height: 44px;
      border-radius: 9999px;
      background: rgba(99, 102, 241, 0.16);
      border: 1px solid rgba(129, 140, 248, 0.5);
      color: #a5b4fc;
      display: flex;
      align-items: center;
      justify-content: center;
      transition: transform 0.2s, background 0.2s;
    }

    .empty-video-tile:hover .empty-icon-ring {
      transform: scale(1.06);
      background: rgba(56, 189, 248, 0.2);
      color: #38bdf8;
      border-color: rgba(56, 189, 248, 0.6);
    }

    .empty-icon-ring.pulse {
      opacity: 0.7;
    }

    .empty-tile-title {
      font-size: 0.76rem;
      font-weight: 700;
      color: var(--text-primary);
      line-height: 1.2;
    }

    .empty-tile-sub {
      font-size: 0.66rem;
      color: var(--text-muted);
      line-height: 1.25;
    }

    .preview-frame {
      cursor: pointer;
    }

    .video-thumb-el {
      width: 100%;
      height: 100%;
      object-fit: cover;
      display: block;
    }

    .play-overlay-pill {
      position: absolute;
      width: 34px;
      height: 34px;
      border-radius: 9999px;
      background: var(--bg-surface);
      border: 1px solid var(--border-strong);
      color: var(--text-primary);
      font-size: 0.8rem;
      display: flex;
      align-items: center;
      justify-content: center;
      padding-left: 2px;
      transition: transform 0.15s, background 0.15s;
      pointer-events: none;
    }

    .preview-frame:hover .play-overlay-pill {
      transform: scale(1.1);
      background: rgba(99, 102, 241, 0.9);
    }

    .muted-indicator {
      position: absolute;
      bottom: 5px;
      right: 5px;
      background: var(--bg-surface);
      border-radius: 4px;
      padding: 1px 4px;
      font-size: 0.66rem;
      line-height: 1.2;
      pointer-events: none;
    }

    .video-btn-row {
      display: grid;
      grid-template-columns: repeat(4, 1fr);
      gap: 2px;
      padding: 4px;
      background: var(--bg-surface);
      border-top: 1px solid var(--border-subtle);
    }

    .btn-v-action {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      font-size: 0.72rem;
      padding: 4px 0;
      border-radius: 4px;
      cursor: pointer;
      display: flex;
      align-items: center;
      justify-content: center;
      transition: all 0.15s;
    }

    .btn-v-action:hover:not(:disabled) {
      background: var(--bg-surface-hover);
      color: var(--text-primary);
    }

    .btn-v-action.trim.needs-attention {
      background: rgba(245, 158, 11, 0.22);
      border-color: #f59e0b;
      color: #fde68a;
    }

    .btn-v-action.delete:hover:not(:disabled) {
      background: #ef4444;
      border-color: #dc2626;
      color: #ffffff;
    }

    .btn-v-action:disabled {
      opacity: 0.4;
      cursor: not-allowed;
    }

    .video-footer-strip {
      padding: 4px 6px;
      background: #0b1220;
      border-top: 1px solid var(--border-subtle);
      font-size: 0.66rem;
      min-height: 26px;
      display: flex;
      align-items: center;
      justify-content: center;
    }

    .video-footer-strip.muted-spec {
      color: var(--text-muted);
      font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
      text-align: center;
    }

    .footer-meta-text {
      color: var(--text-muted);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
      max-width: 100%;
    }

    .footer-meta-text.low-res {
      color: var(--status-warning);
    }

    .footer-warn-btn {
      width: 100%;
      background: rgba(245, 158, 11, 0.14);
      border: 1px solid rgba(245, 158, 11, 0.45);
      color: var(--status-warning);
      border-radius: 4px;
      font-size: 0.65rem;
      font-weight: 700;
      padding: 2px 5px;
      cursor: pointer;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .footer-warn-btn:hover {
      background: rgba(245, 158, 11, 0.26);
    }

    /* MODAL */
    .video-modal-backdrop {
      position: fixed;
      inset: 0;
      z-index: 1200;
      background: var(--bg-canvas);
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 16px;
    }

    .video-modal-dialog {
      width: min(740px, 95vw);
      max-height: 92vh;
      overflow-y: auto;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      box-shadow: var(--shadow-md);
      color: var(--text-primary);
      display: flex;
      flex-direction: column;
    }

    .video-modal-head {
      padding: 14px 18px;
      border-bottom: 1px solid var(--border-subtle);
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
    }

    .modal-title-group {
      display: flex;
      align-items: center;
      gap: 10px;
      min-width: 0;
    }

    .modal-icon {
      font-size: 1.3rem;
    }

    .video-modal-head h3 {
      margin: 0;
      font-size: 0.98rem;
      font-weight: 700;
    }

    .modal-sub {
      margin: 2px 0 0;
      font-size: 0.74rem;
      color: var(--text-muted);
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      max-width: 480px;
    }

    .btn-modal-close {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      width: 30px;
      height: 30px;
      border-radius: 8px;
      cursor: pointer;
      font-weight: 700;
    }

    .btn-modal-close:hover:not(:disabled) {
      background: var(--bg-surface-hover);
      color: var(--text-primary);
    }

    .video-modal-body {
      padding: 16px 18px;
      display: flex;
      flex-direction: column;
      gap: 14px;
    }

    .modal-player-wrap {
      background: var(--bg-canvas);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      overflow: hidden;
      display: flex;
      justify-content: center;
      max-height: 320px;
    }

    .modal-video-player {
      max-width: 100%;
      max-height: 320px;
      outline: none;
    }

    .compliance-chips-row {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
    }

    .comp-chip {
      font-size: 0.74rem;
      padding: 4px 10px;
      border-radius: 9999px;
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
    }

    .comp-chip.ok {
      border-color: rgba(16, 185, 129, 0.55);
      background: rgba(16, 185, 129, 0.14);
      color: #6ee7b7;
    }

    .comp-chip.warn {
      border-color: rgba(245, 158, 11, 0.6);
      background: rgba(245, 158, 11, 0.14);
      color: #fcd34d;
    }

    .comp-chip.muted-rule {
      color: var(--text-muted);
    }

    .trimmer-card {
      background: #111c33;
      border: 1px solid #263554;
      border-radius: 10px;
      padding: 14px;
      display: flex;
      flex-direction: column;
      gap: 12px;
    }

    .trimmer-card.focus-highlight {
      border-color: var(--accent-brand);
      box-shadow: 0 0 0 1px rgba(99, 102, 241, 0.35);
    }

    .trimmer-head-row {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
    }

    .trimmer-title {
      font-size: 0.85rem;
      font-weight: 700;
      color: var(--text-primary);
    }

    .trimmer-desc {
      font-size: 0.72rem;
      color: var(--text-muted);
      margin-top: 2px;
    }

    .trimmer-span-pill {
      font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
      font-size: 0.74rem;
      font-weight: 700;
      padding: 4px 9px;
      border-radius: 6px;
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      color: #fcd34d;
    }

    .trimmer-span-pill.ok {
      border-color: rgba(16, 185, 129, 0.5);
      color: #6ee7b7;
    }

    .trimmer-sliders-grid {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 12px;
    }

    .slider-field {
      display: flex;
      flex-direction: column;
      gap: 4px;
      font-size: 0.74rem;
    }

    .slider-label-row {
      display: flex;
      justify-content: space-between;
      color: var(--text-secondary);
    }

    .slider-field input[type='range'] {
      width: 100%;
      accent-color: #6366f1;
    }

    .timeline-track {
      position: relative;
      height: 7px;
      background: var(--bg-surface-subtle);
      border-radius: 9999px;
      overflow: hidden;
    }

    .timeline-fill {
      position: absolute;
      top: 0;
      bottom: 0;
      background: var(--accent-brand);
      border-radius: 9999px;
    }

    .trim-progress-box {
      display: flex;
      flex-direction: column;
      gap: 6px;
      font-size: 0.75rem;
      color: var(--text-secondary);
    }

    .trim-progress-top {
      display: flex;
      align-items: center;
      justify-content: space-between;
    }

    .btn-cancel-trim {
      background: transparent;
      border: 1px solid var(--border-strong);
      color: var(--status-danger);
      border-radius: 5px;
      padding: 2px 8px;
      font-size: 0.72rem;
      cursor: pointer;
    }

    .trim-progress-track {
      height: 7px;
      background: var(--bg-surface);
      border-radius: 9999px;
      overflow: hidden;
    }

    .trim-progress-bar {
      height: 100%;
      background: var(--accent-brand);
      transition: width 0.15s ease;
    }

    .trim-error-banner,
    .short-warn-banner {
      padding: 8px 10px;
      border-radius: 8px;
      background: rgba(245, 158, 11, 0.14);
      border: 1px solid rgba(245, 158, 11, 0.45);
      color: #fcd34d;
      font-size: 0.75rem;
    }

    .trimmer-actions-row {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
      justify-content: flex-end;
    }

    .btn-trim-secondary {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-strong);
      color: var(--text-secondary);
      padding: 7px 12px;
      border-radius: 8px;
      font-size: 0.78rem;
      font-weight: 600;
      cursor: pointer;
    }

    .btn-trim-primary {
      background: var(--accent-brand);
      border: none;
      color: #ffffff;
      padding: 7px 14px;
      border-radius: 8px;
      font-size: 0.78rem;
      font-weight: 700;
      cursor: pointer;
    }

    .btn-trim-primary:disabled,
    .btn-trim-secondary:disabled {
      opacity: 0.55;
      cursor: not-allowed;
    }

    .video-modal-footer {
      padding: 12px 18px;
      border-top: 1px solid var(--border-subtle);
      display: flex;
      justify-content: flex-end;
    }

    .btn-modal-done {
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-primary);
      padding: 7px 16px;
      border-radius: 8px;
      font-size: 0.8rem;
      font-weight: 600;
      cursor: pointer;
    }
  `]
})
export class ListingVideoUploaderComponent implements OnChanges, OnDestroy {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private readonly transloco = inject(TranslocoService);

  readonly minSeconds = ETSY_VIDEO_MIN_SECONDS;
  readonly maxSeconds = ETSY_VIDEO_MAX_SECONDS;

  @Input() video: StagedListingVideo | null = null;
  @Input() disabled = false;

  @Output() videoChange = new EventEmitter<StagedListingVideo | null>();
  @Output() validationError = new EventEmitter<string>();

  @ViewChild('modalVideoEl') modalVideoRef?: ElementRef<HTMLVideoElement>;

  previewUrl: string | null = null;
  private previewSourceBlob: Blob | null = null;

  isDragOver = false;
  isReadingMetadata = false;
  isModalOpen = false;
  trimSectionHighlighted = false;

  trimStartSec = 0;
  trimEndSec = ETSY_VIDEO_MAX_SECONDS;
  isTrimming = false;
  trimProgressPct = 0;
  trimErrorMessage = '';

  private trimAbortController: AbortController | null = null;
  private playStopTargetSec: number | null = null;

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['video']) {
      this.syncPreviewUrl();
      if (this.video) {
        this.resetTrimRangeFromVideo(this.video);
      } else {
        this.isModalOpen = false;
      }
    }
  }

  ngOnDestroy(): void {
    this.cancelTrim();
    this.revokePreviewUrl();
  }

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.isModalOpen && !this.isTrimming) {
      this.closeModal();
    }
  }

  get durationStatus(): VideoDurationStatus {
    if (!this.video) return 'unknown';
    return evaluateVideoMetadata(this.video.durationSec, this.video.width, this.video.height).durationStatus;
  }

  get lowResolutionWarning(): boolean {
    if (!this.video) return false;
    return evaluateVideoMetadata(this.video.durationSec, this.video.width, this.video.height).lowResolutionWarning;
  }

  get durationLabel(): string {
    return formatVideoDuration(this.video?.durationSec ?? null);
  }

  get sizeLabel(): string {
    return formatVideoBytes(this.video?.sizeBytes ?? 0);
  }

  get resolutionLabel(): string {
    if (!this.video?.width || !this.video?.height) return '';
    return `${this.video.width}×${this.video.height}`;
  }

  get totalDurationSec(): number {
    return Math.max(this.minSeconds, Math.round((this.video?.durationSec || 0) * 10) / 10);
  }

  get maxTrimStartSec(): number {
    return Math.max(0, Math.round((this.totalDurationSec - this.minSeconds) * 10) / 10);
  }

  get minTrimEndSec(): number {
    return Math.min(this.totalDurationSec, this.minSeconds);
  }

  get trimmedSpanSec(): number {
    return Math.round(Math.max(0, this.trimEndSec - this.trimStartSec) * 10) / 10;
  }

  get trimFillLeftPct(): number {
    const total = this.totalDurationSec;
    if (total <= 0) return 0;
    return Math.max(0, Math.min(100, (this.trimStartSec / total) * 100));
  }

  get trimFillWidthPct(): number {
    const total = this.totalDurationSec;
    if (total <= 0) return 0;
    return Math.max(0, Math.min(100 - this.trimFillLeftPct, (this.trimmedSpanSec / total) * 100));
  }

  openPicker(input: HTMLInputElement): void {
    if (this.disabled || this.isReadingMetadata) return;
    input.click();
  }

  onDragOver(event: DragEvent): void {
    event.preventDefault();
    event.stopPropagation();
    if (!this.disabled) {
      this.isDragOver = true;
    }
  }

  onDragLeave(event: DragEvent): void {
    event.preventDefault();
    event.stopPropagation();
    this.isDragOver = false;
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    event.stopPropagation();
    this.isDragOver = false;
    if (this.disabled) return;
    const file = event.dataTransfer?.files?.[0];
    if (file) {
      void this.handleIncomingFile(file);
    }
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (file) {
      void this.handleIncomingFile(file);
    }
  }

  async handleIncomingFile(file: File): Promise<void> {
    const check = validateListingVideoFile(file);
    if (!check.valid) {
      const key =
        check.errorCode === 'tooLarge'
          ? 'listings.videoUploader.errTooLarge'
          : check.errorCode === 'empty'
            ? 'listings.videoUploader.errEmpty'
            : 'listings.videoUploader.errFormat';
      this.validationError.emit(this.transloco.translate(key));
      return;
    }

    this.isReadingMetadata = true;
    this.trimErrorMessage = '';
    try {
      const meta = await probeVideoMetadata(file);
      const staged: StagedListingVideo = {
        file,
        fileName: file.name,
        sizeBytes: file.size,
        durationSec: meta.durationSec,
        width: meta.width,
        height: meta.height,
        mimeType: file.type || 'video/mp4',
        isTrimmed: false
      };
      this.videoChange.emit(staged);
    } finally {
      this.isReadingMetadata = false;
    }
  }

  clearVideo(): void {
    if (this.disabled) return;
    this.cancelTrim();
    this.isModalOpen = false;
    this.trimErrorMessage = '';
    this.revokePreviewUrl();
    this.videoChange.emit(null);
  }

  openModal(focusTrim = false): void {
    if (!this.video || this.disabled) return;
    this.trimErrorMessage = '';
    this.trimSectionHighlighted = focusTrim;
    this.resetTrimRangeFromVideo(this.video);
    this.isModalOpen = true;
  }

  closeModal(): void {
    if (this.isTrimming) return;
    this.playStopTargetSec = null;
    this.modalVideoRef?.nativeElement?.pause();
    this.isModalOpen = false;
  }

  onThumbHoverPlay(videoEl: HTMLVideoElement): void {
    try {
      videoEl.muted = true;
      const res = videoEl.play();
      if (res && typeof res.catch === 'function') {
        res.catch(() => undefined);
      }
    } catch {
      // Ignore autoplay restrictions in headless or strict browsers
    }
  }

  onThumbHoverPause(videoEl: HTMLVideoElement): void {
    try {
      videoEl.pause();
    } catch {
      // Ignore
    }
  }

  onTrimStartChange(val: number): void {
    const start = Number(val);
    let end = this.trimEndSec;
    if (end - start < this.minSeconds) {
      end = start + this.minSeconds;
    } else if (end - start > this.maxSeconds) {
      end = start + this.maxSeconds;
    }
    const clamped = clampTrimRange(start, end, this.totalDurationSec);
    this.trimStartSec = clamped.startSec;
    this.trimEndSec = clamped.endSec;
    this.seekModalVideo(clamped.startSec);
  }

  onTrimEndChange(val: number): void {
    const end = Number(val);
    let start = this.trimStartSec;
    if (end - start < this.minSeconds) {
      start = Math.max(0, end - this.minSeconds);
    } else if (end - start > this.maxSeconds) {
      start = Math.max(0, end - this.maxSeconds);
    }
    const clamped = clampTrimRange(start, end, this.totalDurationSec);
    this.trimStartSec = clamped.startSec;
    this.trimEndSec = clamped.endSec;
  }

  playTrimSelection(): void {
    const videoEl = this.modalVideoRef?.nativeElement;
    if (!videoEl) return;
    this.playStopTargetSec = this.trimEndSec;
    videoEl.currentTime = this.trimStartSec;
    const res = videoEl.play();
    if (res && typeof res.catch === 'function') {
      res.catch(() => undefined);
    }
  }

  onModalVideoTimeUpdate(): void {
    const videoEl = this.modalVideoRef?.nativeElement;
    if (!videoEl || this.playStopTargetSec === null) return;
    if (videoEl.currentTime >= this.playStopTargetSec) {
      videoEl.pause();
      this.playStopTargetSec = null;
    }
  }

  async applyTrim(): Promise<void> {
    if (!this.video || this.isTrimming) return;
    this.trimErrorMessage = '';
    this.isTrimming = true;
    this.trimProgressPct = 0;
    this.trimAbortController = new AbortController();

    try {
      const result = await trimVideoSegmentInBrowser(
        this.video.file,
        this.trimStartSec,
        this.trimEndSec,
        pct => {
          this.trimProgressPct = pct;
        },
        this.trimAbortController.signal,
        this.video.fileName
      );

      if (result.blob.size > 100 * 1024 * 1024) {
        this.trimErrorMessage = this.transloco.translate('listings.videoUploader.errTooLarge');
        return;
      }

      const trimmedVideo: StagedListingVideo = {
        file: result.blob,
        fileName: result.fileName,
        sizeBytes: result.blob.size,
        durationSec: result.durationSec,
        width: result.width,
        height: result.height,
        mimeType: result.mimeType,
        isTrimmed: true,
        trimRange: {
          startSec: this.trimStartSec,
          endSec: this.trimEndSec
        }
      };

      this.videoChange.emit(trimmedVideo);
      this.isModalOpen = false;
    } catch (err: unknown) {
      const code = err instanceof Error ? err.message : '';
      if (code === 'TRIM_ABORTED') {
        return;
      }
      if (code === 'MEDIA_RECORDER_UNSUPPORTED') {
        this.trimErrorMessage = this.transloco.translate('listings.videoUploader.trimUnsupportedError');
      } else {
        this.trimErrorMessage = this.transloco.translate('listings.videoUploader.trimGenericError');
      }
    } finally {
      this.isTrimming = false;
      this.trimAbortController = null;
    }
  }

  cancelTrim(): void {
    if (this.trimAbortController) {
      this.trimAbortController.abort();
      this.trimAbortController = null;
    }
    this.isTrimming = false;
    this.trimProgressPct = 0;
  }

  private resetTrimRangeFromVideo(video: StagedListingVideo): void {
    const total = video.durationSec || ETSY_VIDEO_MAX_SECONDS;
    const clamped = clampTrimRange(0, Math.min(total, ETSY_VIDEO_MAX_SECONDS), total);
    this.trimStartSec = clamped.startSec;
    this.trimEndSec = clamped.endSec;
  }

  private seekModalVideo(sec: number): void {
    const videoEl = this.modalVideoRef?.nativeElement;
    if (videoEl && Number.isFinite(sec)) {
      this.playStopTargetSec = null;
      try {
        videoEl.currentTime = sec;
      } catch {
        // Ignore seek failure before metadata loads
      }
    }
  }

  private syncPreviewUrl(): void {
    const nextBlob = this.video?.file ?? null;
    if (nextBlob === this.previewSourceBlob) return;
    this.revokePreviewUrl();
    if (
      nextBlob &&
      typeof URL !== 'undefined' &&
      typeof URL.createObjectURL === 'function'
    ) {
      this.previewSourceBlob = nextBlob;
      this.previewUrl = URL.createObjectURL(nextBlob);
    }
  }

  private revokePreviewUrl(): void {
    if (
      this.previewUrl &&
      typeof URL !== 'undefined' &&
      typeof URL.revokeObjectURL === 'function'
    ) {
      URL.revokeObjectURL(this.previewUrl);
    }
    this.previewUrl = null;
    this.previewSourceBlob = null;
  }
}
