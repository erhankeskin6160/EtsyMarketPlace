import { markForCheckOnEmit } from '../../../core/utils/onpush-rx.util';
import { CommonModule } from '@angular/common';
import { Component, DestroyRef, Input, OnDestroy, OnInit, computed, inject, signal, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { finalize, firstValueFrom, timeout } from 'rxjs';
import {
  EtsyApiService,
  ListingVideoAuditItemDto,
  ListingVideoAuditSummaryDto
} from '../../../core/services/etsy-api.service';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-video-studio-tab',
  standalone: true,
  imports: [CommonModule, TranslocoDirective],
  providers: [provideTranslocoScope('analytics')],
  template: `
<ng-container *transloco="let t">
  <div class="vs-shell">
    <div class="vs-toolbar">
      <div>
        <h2 class="vs-title">🎬 {{ t('analytics.conversion.video.title') }}</h2>
        <p class="vs-sub">{{ t('analytics.conversion.video.subtitle') }}</p>
      </div>
      <div class="vs-controls">
        <label class="vs-filter-toggle">
          <input type="checkbox" [checked]="onlyMissing()" (change)="onlyMissing.set($any($event.target).checked)" />
          <span>{{ t('analytics.conversion.video.onlyMissingToggle') }}</span>
        </label>
        <button type="button" class="vs-btn primary" (click)="load()" [disabled]="loading()">
          {{ loading() ? t('analytics.conversion.common.loading') : t('analytics.conversion.video.scanBtn') }}
        </button>
      </div>
    </div>

    @if (error()) {
      <div class="vs-alert error">⚠️ {{ error() }}</div>
    }
    @if (toast()) {
      <div class="vs-alert success">{{ toast() }}</div>
    }

    @if (summary(); as s) {
      <div class="vs-kpis">
        <div class="vs-kpi">
          <span class="lbl">{{ t('analytics.conversion.video.kpiScanned') }}</span>
          <strong class="val">{{ s.totalScannedListings }}</strong>
        </div>
        <div class="vs-kpi">
          <span class="lbl">{{ t('analytics.conversion.video.kpiMissing') }}</span>
          <strong class="val warn">{{ s.missingVideoCount }}</strong>
        </div>
        <div class="vs-kpi">
          <span class="lbl">{{ t('analytics.conversion.video.kpiWithVideo') }}</span>
          <strong class="val emerald">{{ s.withVideoCount }} (%{{ s.videoCoveragePct }})</strong>
        </div>
      </div>

      <div class="vs-grid">
        <!-- Listing Priority List -->
        <div class="vs-list-card">
          <div class="vs-list-head">{{ t('analytics.conversion.video.priorityListTitle') }} ({{ filteredListings().length }})</div>
          <div class="vs-list-scroll">
            @for (item of filteredListings(); track item.listingId) {
              <div class="vs-item" [class.selected]="selected()?.listingId === item.listingId" (click)="selectItem(item)">
                @if (item.thumbnailUrl) {
                  <img [src]="item.thumbnailUrl" alt="" class="vs-thumb" />
                }
                <div class="vs-item-info">
                  <div class="vs-item-title">{{ item.title }}</div>
                  <div class="vs-item-meta">
                    #{{ item.listingId }} · \${{ item.priceUsd | number:'1.2-2' }} · {{ item.views }}👁️ · {{ item.numFavorers }}❤️ · {{ item.imageUrls.length }}📷
                  </div>
                </div>
                <span class="vs-badge" [class.has]="item.hasVideo" [class.missing]="!item.hasVideo">
                  {{ item.hasVideo ? t('analytics.conversion.video.badgeHasVideo') : t('analytics.conversion.video.badgeNoVideo') }}
                </span>
              </div>
            }
          </div>
        </div>

        <!-- Hybrid Upload + Auto-Generator Workspace -->
        <div class="vs-studio-card">
          @if (selected(); as sel) {
            <h3 class="vs-sel-title">{{ sel.title }}</h3>
            <p class="vs-sel-meta">#{{ sel.listingId }} · {{ sel.imageUrls.length }} {{ t('analytics.conversion.video.photosAvailable') }}</p>

            <!-- Existing Etsy Videos -->
            @if (sel.videos.length > 0) {
              <div class="vs-existing-box">
                <div class="vs-box-lbl">{{ t('analytics.conversion.video.existingVideosTitle') }}</div>
                @for (v of sel.videos; track v.videoId) {
                  <div class="vs-existing-row">
                    @if (v.videoUrl) {
                      <video [src]="v.videoUrl" controls muted class="vs-mini-player"></video>
                    }
                    <div class="vs-existing-actions">
                      <span>ID: #{{ v.videoId }} ({{ v.width }}×{{ v.height }}) · {{ v.videoState }}</span>
                      <button type="button" class="vs-btn danger sm" (click)="deleteExistingVideo(sel, v.videoId)" [disabled]="deleting()">
                        🗑️ {{ t('analytics.conversion.video.deleteVideoBtn') }}
                      </button>
                    </div>
                  </div>
                }
              </div>
            }

            <!-- Mode 1: Drag & Drop Upload -->
            <div
              class="vs-dropzone"
              [class.drag-over]="dragOver()"
              (dragover)="onDragOver($event)"
              (dragleave)="dragOver.set(false)"
              (drop)="onDrop($event)"
              (click)="fileInput.click()">
              <input #fileInput type="file" accept="video/mp4,video/quicktime,video/webm,.mp4,.mov,.webm" hidden (change)="onFilePicked($event)" />
              <div class="vs-dz-icon">📁</div>
              <div class="vs-dz-title">{{ t('analytics.conversion.video.dropTitle') }}</div>
              <div class="vs-dz-sub">{{ t('analytics.conversion.video.dropSub') }}</div>
            </div>

            <!-- Mode 2: Auto-Generate from Listing Photos -->
            <div class="vs-gen-row">
              <button
                type="button"
                class="vs-btn accent"
                (click)="generateShowcaseFromPhotos(sel)"
                [disabled]="generating() || sel.imageUrls.length === 0">
                {{ generating() ? (t('analytics.conversion.video.generatingBtn') + ' ' + genProgress() + '%') : ('✨ ' + t('analytics.conversion.video.generateFromPhotosBtn')) }}
              </button>
              <span class="vs-gen-hint">{{ t('analytics.conversion.video.generateHint') }}</span>
            </div>

            <!-- Live Video Preview + 1-Click Push to Etsy -->
            @if (previewUrl()) {
              <div class="vs-preview-box">
                <div class="vs-box-lbl">{{ t('analytics.conversion.video.previewTitle') }} — {{ stagedFileName() }} ({{ stagedSizeLabel() }})</div>
                <video [src]="previewUrl()!" controls loop muted class="vs-player"></video>
                <div class="vs-push-bar">
                  <button type="button" class="vs-btn" (click)="clearStaged()" [disabled]="uploading()">
                    {{ t('analytics.conversion.video.discardBtn') }}
                  </button>
                  <button type="button" class="vs-btn success" (click)="uploadStaged(sel)" [disabled]="uploading()">
                    {{ uploading() ? t('analytics.conversion.common.loading') : ('🚀 ' + t('analytics.conversion.video.uploadEtsyBtn')) }}
                  </button>
                </div>
              </div>
            }
          } @else {
            <div class="vs-empty">{{ t('analytics.conversion.video.selectHint') }}</div>
          }
        </div>
      </div>
    } @else if (loading()) {
      <div class="vs-empty">⏳ {{ t('analytics.conversion.video.scanningHint') }}</div>
    }
  </div>
</ng-container>
  `,
  styles: [`
    .vs-shell { display: flex; flex-direction: column; gap: 16px; color: var(--text-secondary); }
    .vs-toolbar { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; padding: 14px 18px; background: var(--bg-surface); border: 1px solid rgba(14,165,233,0.3); border-radius: 12px; }
    .vs-title { margin: 0; font-size: 1.1rem; font-weight: 800; color: var(--text-primary); }
    .vs-sub { margin: 4px 0 0; font-size: 0.8rem; color: var(--text-muted); }
    .vs-controls { display: flex; gap: 12px; align-items: center; }
    .vs-filter-toggle { display: inline-flex; gap: 6px; align-items: center; font-size: 0.78rem; color: var(--text-secondary); cursor: pointer; }
    .vs-btn { padding: 8px 14px; border-radius: 8px; border: 1px solid var(--border-subtle); background: var(--bg-surface-subtle); color: var(--text-secondary); font-weight: 700; font-size: 0.8rem; cursor: pointer; }
    .vs-btn.primary { background: var(--accent-brand); border-color: #38bdf8; color: #fff; }
    .vs-btn.accent { background: var(--accent-brand); border-color: #a78bfa; color: #fff; }
    .vs-btn.success { background: linear-gradient(135deg, #10b981, #059669); border-color: #34d399; color: #fff; }
    .vs-btn.danger { background: rgba(220,38,38,0.22); border-color: rgba(248,113,113,0.45); color: #fecaca; }
    .vs-btn.sm { padding: 5px 10px; font-size: 0.74rem; }
    .vs-btn:disabled { opacity: 0.55; cursor: not-allowed; }
    .vs-alert { padding: 10px 14px; border-radius: 8px; font-size: 0.82rem; font-weight: 600; }
    .vs-alert.error { background: rgba(239,68,68,0.15); border: 1px solid rgba(239,68,68,0.4); color: #fca5a5; }
    .vs-alert.success { background: rgba(16,185,129,0.15); border: 1px solid rgba(16,185,129,0.4); color: #6ee7b7; }
    .vs-kpis { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 12px; }
    .vs-kpi { background: var(--bg-surface); border: 1px solid var(--border-subtle); border-radius: 10px; padding: 12px 14px; display: flex; flex-direction: column; gap: 4px; }
    .vs-kpi .lbl { font-size: 0.7rem; color: var(--text-muted); text-transform: uppercase; font-weight: 700; }
    .vs-kpi .val { font-size: 1.25rem; font-weight: 800; color: var(--text-primary); }
    .vs-kpi .val.warn { color: var(--status-warning); }
    .vs-kpi .val.emerald { color: var(--status-success); }
    .vs-grid { display: grid; grid-template-columns: 1fr 1.15fr; gap: 16px; align-items: start; }
    @media (max-width: 1100px) { .vs-grid { grid-template-columns: 1fr; } }
    .vs-list-card, .vs-studio-card { background: var(--bg-surface); border: 1px solid var(--border-subtle); border-radius: 12px; padding: 14px; }
    .vs-list-head { font-weight: 700; font-size: 0.86rem; margin-bottom: 10px; }
    .vs-list-scroll { max-height: 560px; overflow-y: auto; display: flex; flex-direction: column; gap: 6px; }
    .vs-item { display: flex; gap: 10px; align-items: center; padding: 8px 10px; border-radius: 8px; border: 1px solid rgba(51,65,85,0.45); cursor: pointer; }
    .vs-item:hover { background: rgba(14,165,233,0.08); }
    .vs-item.selected { background: rgba(14,165,233,0.16); border-color: #38bdf8; }
    .vs-thumb { width: 42px; height: 42px; border-radius: 6px; object-fit: cover; flex-shrink: 0; }
    .vs-item-info { flex: 1; min-width: 0; }
    .vs-item-title { font-size: 0.82rem; font-weight: 600; color: var(--text-primary); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .vs-item-meta { font-size: 0.7rem; color: var(--text-muted); }
    .vs-badge { font-size: 0.68rem; font-weight: 700; padding: 3px 8px; border-radius: 999px; white-space: nowrap; }
    .vs-badge.has { background: rgba(16,185,129,0.2); color: #6ee7b7; border: 1px solid rgba(16,185,129,0.4); }
    .vs-badge.missing { background: rgba(245,158,11,0.2); color: #fde68a; border: 1px solid rgba(245,158,11,0.4); }
    .vs-sel-title { margin: 0 0 4px; font-size: 0.96rem; color: var(--text-primary); }
    .vs-sel-meta { margin: 0 0 12px; font-size: 0.76rem; color: var(--text-muted); }
    .vs-existing-box { background: var(--bg-surface-subtle); border: 1px solid var(--border-subtle); border-radius: 8px; padding: 10px; margin-bottom: 12px; }
    .vs-box-lbl { font-size: 0.72rem; font-weight: 700; color: var(--text-muted); margin-bottom: 6px; text-transform: uppercase; }
    .vs-existing-row { display: flex; flex-direction: column; gap: 8px; }
    .vs-mini-player { width: 100%; max-height: 200px; border-radius: 8px; background: #000; }
    .vs-existing-actions { display: flex; justify-content: space-between; align-items: center; font-size: 0.76rem; color: var(--text-secondary); }
    .vs-dropzone { border: 2px dashed var(--border-subtle); border-radius: 10px; padding: 20px; text-align: center; cursor: pointer; background: var(--bg-surface); transition: border-color 0.15s, background 0.15s; }
    .vs-dropzone:hover, .vs-dropzone.drag-over { border-color: #38bdf8; background: rgba(14,165,233,0.1); }
    .vs-dz-icon { font-size: 1.6rem; margin-bottom: 4px; }
    .vs-dz-title { font-size: 0.86rem; font-weight: 700; color: var(--text-secondary); }
    .vs-dz-sub { font-size: 0.74rem; color: var(--text-muted); margin-top: 2px; }
    .vs-gen-row { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; margin: 12px 0; }
    .vs-gen-hint { font-size: 0.74rem; color: var(--text-muted); }
    .vs-preview-box { border-top: 1px solid var(--border-subtle); padding-top: 12px; margin-top: 8px; }
    .vs-player { width: 100%; max-height: 280px; border-radius: 8px; background: #000; }
    .vs-push-bar { display: flex; justify-content: flex-end; gap: 10px; margin-top: 10px; }
    .vs-empty { padding: 32px; text-align: center; color: var(--text-muted); font-size: 0.85rem; }
  `]
})
export class VideoStudioTabComponent implements OnInit, OnDestroy {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private readonly etsyApi = inject(EtsyApiService);
  private readonly transloco = inject(TranslocoService);
  private readonly destroyRef = inject(DestroyRef);

  @Input() shopId = '';

  readonly loading = signal(false);
  readonly uploading = signal(false);
  readonly deleting = signal(false);
  readonly generating = signal(false);
  readonly genProgress = signal(0);
  readonly onlyMissing = signal(true);
  readonly dragOver = signal(false);
  readonly error = signal<string | null>(null);
  readonly toast = signal<string | null>(null);
  readonly summary = signal<ListingVideoAuditSummaryDto | null>(null);
  readonly selected = signal<ListingVideoAuditItemDto | null>(null);

  readonly stagedBlob = signal<Blob | null>(null);
  readonly stagedFileName = signal<string>('');
  readonly previewUrl = signal<string | null>(null);

  readonly stagedSizeLabel = computed(() => {
    const b = this.stagedBlob();
    if (!b) return '';
    return `${(b.size / (1024 * 1024)).toFixed(2)} MB`;
  });

  readonly filteredListings = computed(() => {
    const list = this.summary()?.listings ?? [];
    return this.onlyMissing() ? list.filter(x => !x.hasVideo) : list;
  });

  ngOnInit(): void {
    this.load();
  }

  ngOnDestroy(): void {
    this.revokePreview();
  }

  load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.etsyApi
      .getListingVideoAudit(40, this.shopId || undefined)
      .pipe(
        timeout(45000),
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: res => {
          this.summary.set(res);
          const currentId = this.selected()?.listingId;
          const nextSel = res.listings.find(x => x.listingId === currentId) ?? res.listings[0] ?? null;
          this.selected.set(nextSel);
        },
        error: err => {
          this.error.set(err?.error?.message || err?.message || this.transloco.translate('analytics.conversion.video.loadError'));
        }
      });
  }

  selectItem(item: ListingVideoAuditItemDto): void {
    this.selected.set(item);
    this.clearStaged();
  }

  onDragOver(ev: DragEvent): void {
    ev.preventDefault();
    this.dragOver.set(true);
  }

  onDrop(ev: DragEvent): void {
    ev.preventDefault();
    this.dragOver.set(false);
    const file = ev.dataTransfer?.files?.[0];
    if (file) this.stageFile(file);
  }

  onFilePicked(ev: Event): void {
    const input = ev.target as HTMLInputElement;
    const file = input.files?.[0];
    if (file) this.stageFile(file);
    input.value = '';
  }

  private stageFile(file: File): void {
    this.error.set(null);
    this.toast.set(null);
    if (file.size > 100 * 1024 * 1024) {
      this.error.set(this.transloco.translate('analytics.conversion.video.errTooLarge'));
      return;
    }
    if (!/\.(mp4|mov|webm|m4v)$/i.test(file.name)) {
      this.error.set(this.transloco.translate('analytics.conversion.video.errFormat'));
      return;
    }
    this.setStaged(file, file.name);
  }

  private setStaged(blob: Blob, name: string): void {
    this.revokePreview();
    this.stagedBlob.set(blob);
    this.stagedFileName.set(name);
    this.previewUrl.set(URL.createObjectURL(blob));
  }

  clearStaged(): void {
    this.revokePreview();
    this.stagedBlob.set(null);
    this.stagedFileName.set('');
  }

  private revokePreview(): void {
    const u = this.previewUrl();
    if (u) URL.revokeObjectURL(u);
    this.previewUrl.set(null);
  }

  async generateShowcaseFromPhotos(item: ListingVideoAuditItemDto): Promise<void> {
    if (this.generating() || item.imageUrls.length === 0) return;
    if (typeof MediaRecorder === 'undefined') {
      this.error.set(this.transloco.translate('analytics.conversion.video.errNoRecorder'));
      return;
    }

    this.generating.set(true);
    this.genProgress.set(5);
    this.error.set(null);
    this.toast.set(null);

    try {
      const urls = item.imageUrls.slice(0, 5);
      const images: HTMLImageElement[] = [];

      for (let i = 0; i < urls.length; i++) {
        const blob = await firstValueFrom(this.etsyApi.fetchProxiedEtsyImageBlob(urls[i]));
        const img = await this.blobToImage(blob);
        images.push(img);
        this.genProgress.set(10 + Math.round(((i + 1) / urls.length) * 20));
      }

      const canvas = document.createElement('canvas');
      canvas.width = 720;
      canvas.height = 720;
      const ctx = canvas.getContext('2d');
      if (!ctx) throw new Error('Canvas 2D context unavailable');

      const mimeType = MediaRecorder.isTypeSupported('video/mp4')
        ? 'video/mp4'
        : MediaRecorder.isTypeSupported('video/webm;codecs=vp9')
          ? 'video/webm;codecs=vp9'
          : 'video/webm';
      const ext = mimeType.includes('mp4') ? 'mp4' : 'webm';

      const stream = canvas.captureStream(30);
      const recorder = new MediaRecorder(stream, { mimeType, videoBitsPerSecond: 2_500_000 });
      const chunks: BlobPart[] = [];
      recorder.ondataavailable = e => { if (e.data && e.data.size > 0) chunks.push(e.data); };

      const donePromise = new Promise<Blob>((resolve, reject) => {
        recorder.onstop = () => resolve(new Blob(chunks, { type: mimeType }));
        recorder.onerror = e => reject(e);
      });

      recorder.start(200);

      const secondsPerSlide = 2.4;
      const fps = 30;
      const framesPerSlide = Math.round(secondsPerSlide * fps);
      const totalFrames = framesPerSlide * images.length;

      for (let f = 0; f < totalFrames; f++) {
        const slideIdx = Math.floor(f / framesPerSlide);
        const localProgress = (f % framesPerSlide) / framesPerSlide;
        const img = images[slideIdx];

        ctx.fillStyle = '#0f172a';
        ctx.fillRect(0, 0, canvas.width, canvas.height);

        // Smooth Ken Burns zoom-in (1.00 -> 1.09)
        const scale = 1 + localProgress * 0.09;
        const imgRatio = img.width / Math.max(1, img.height);
        let drawW = canvas.width * scale;
        let drawH = canvas.height * scale;
        if (imgRatio > 1) {
          drawW = drawH * imgRatio;
        } else {
          drawH = drawW / imgRatio;
        }
        const dx = (canvas.width - drawW) / 2;
        const dy = (canvas.height - drawH) / 2;

        ctx.globalAlpha = 1;
        ctx.drawImage(img, dx, dy, drawW, drawH);

        // Crossfade into next slide in the last 18% of slide duration
        if (localProgress > 0.82 && slideIdx + 1 < images.length) {
          const fadeAlpha = (localProgress - 0.82) / 0.18;
          ctx.globalAlpha = Math.min(1, Math.max(0, fadeAlpha));
          const nextImg = images[slideIdx + 1];
          const nRatio = nextImg.width / Math.max(1, nextImg.height);
          let nW = canvas.width;
          let nH = canvas.height;
          if (nRatio > 1) nW = nH * nRatio; else nH = nW / nRatio;
          ctx.drawImage(nextImg, (canvas.width - nW) / 2, (canvas.height - nH) / 2, nW, nH);
          ctx.globalAlpha = 1;
        }

        this.genProgress.set(30 + Math.round(((f + 1) / totalFrames) * 68));
        await new Promise(r => setTimeout(r, Math.round(1000 / fps)));
      }

      recorder.stop();
      const videoBlob = await donePromise;
      this.genProgress.set(100);
      this.setStaged(videoBlob, `showcase-${item.listingId}.${ext}`);
      this.toast.set(this.transloco.translate('analytics.conversion.video.generatedSuccess'));
    } catch (err: any) {
      this.error.set(err?.message || this.transloco.translate('analytics.conversion.video.generateError'));
    } finally {
      this.generating.set(false);
    }
  }

  private blobToImage(blob: Blob): Promise<HTMLImageElement> {
    return new Promise((resolve, reject) => {
      const url = URL.createObjectURL(blob);
      const img = new Image();
      img.onload = () => { URL.revokeObjectURL(url); resolve(img); };
      img.onerror = err => { URL.revokeObjectURL(url); reject(err); };
      img.src = url;
    });
  }

  uploadStaged(item: ListingVideoAuditItemDto): void {
    const blob = this.stagedBlob();
    if (!blob) return;

    this.uploading.set(true);
    this.error.set(null);
    this.toast.set(null);

    this.etsyApi
      .uploadListingVideo(item.listingId, blob, this.stagedFileName(), this.shopId || undefined)
      .pipe(
        timeout(120000),
        finalize(() => this.uploading.set(false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: () => {
          this.toast.set(this.transloco.translate('analytics.conversion.video.uploadSuccess', { id: item.listingId }));
          this.clearStaged();
          this.load();
        },
        error: err => {
          this.error.set(err?.error?.message || err?.message || this.transloco.translate('analytics.conversion.video.uploadError'));
        }
      });
  }

  deleteExistingVideo(item: ListingVideoAuditItemDto, videoId: number): void {
    this.deleting.set(true);
    this.error.set(null);
    this.etsyApi
      .deleteListingVideo(item.listingId, videoId, this.shopId || undefined)
      .pipe(
        timeout(30000),
        finalize(() => this.deleting.set(false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: () => {
          this.toast.set(this.transloco.translate('analytics.conversion.video.deleteSuccess'));
          this.load();
        },
        error: err => {
          this.error.set(err?.error?.message || err?.message || this.transloco.translate('analytics.conversion.video.deleteError'));
        }
      });
  }
}
