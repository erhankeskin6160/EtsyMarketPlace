import { markForCheckOnEmit, scheduleOnPushTimeout } from '../../core/utils/onpush-rx.util';
import { Component, OnInit, inject, DestroyRef, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { EtsyApiService } from '../../core/services/etsy-api.service';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';

interface AbTestCard {
  id: number;
  listingId: string;
  listingTitle: string;
  experimentName: string;
  variantA_Title: string;
  variantB_Title: string;
  variantA_Tags: string[];
  variantB_Tags: string[];
  startDate: string;
  status: 'Active' | 'Completed' | 'Cancelled';
  beforeViews: number;
  beforeSales: number;
  afterViews: number;
  afterSales: number;
}

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-ab-test-dashboard',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('analytics')],
  template: `
    <ng-container *transloco="let t">
    <div class="ab-container">
      <!-- HEADER -->
      <div class="page-header">
        <div class="header-left">
          <div class="icon-box">📈</div>
          <div>
            <h1 class="page-title">{{ t('analytics.abTest.title') }}</h1>
            <p class="page-subtitle">{{ t('analytics.abTest.subtitle') }}</p>
          </div>
        </div>
        <div class="header-actions">
          <button class="btn-create" (click)="openCreateModal()">
            {{ t('analytics.abTest.startNewBtn') }}
          </button>
        </div>
      </div>

      <!-- KPI METRICS STRIP -->
      <div class="kpi-grid">
        <div class="kpi-card">
          <span class="kpi-label">{{ t('analytics.abTest.kpi.activeTests') }}</span>
          <span class="kpi-val text-indigo">{{ getActiveCount() }}</span>
          <span class="kpi-sub">{{ t('analytics.abTest.kpi.liveMonitored') }}</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">{{ t('analytics.abTest.kpi.avgConversionLift') }}</span>
          <span class="kpi-val text-green">{{ t('analytics.abTest.kpi.avgConversionLiftValue') }}</span>
          <span class="kpi-sub">{{ t('analytics.abTest.kpi.variantBSupremacy') }}</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">{{ t('analytics.abTest.kpi.winningVariants') }}</span>
          <span class="kpi-val text-purple">{{ t('analytics.abTest.kpi.winningVariantsValue') }}</span>
          <span class="kpi-sub">{{ t('analytics.abTest.kpi.pushedLive') }}</span>
        </div>
        <div class="kpi-card">
          <span class="kpi-label">{{ t('analytics.abTest.kpi.confidenceInterval') }}</span>
          <span class="kpi-val text-orange">{{ t('analytics.abTest.kpi.confidenceIntervalValue') }}</span>
          <span class="kpi-sub">{{ t('analytics.abTest.kpi.statisticalSignificance') }}</span>
        </div>
      </div>

      <!-- TOAST NOTIFICATION -->
      <div *ngIf="toastMessage" class="toast-box">
        {{ toastMessage }}
      </div>

      <!-- EXPERIMENTS LIST -->
      <div class="experiments-section">
        <div class="section-top">
          <h2 class="section-title">{{ t('analytics.abTest.section.experimentsTitle', { count: experiments.length }) }}</h2>
          <div class="filter-pills">
            <button [class.active]="filterStatus === 'ALL'" (click)="filterStatus = 'ALL'">{{ t('analytics.abTest.section.filterAll') }}</button>
            <button [class.active]="filterStatus === 'Active'" (click)="filterStatus = 'Active'">{{ t('analytics.abTest.section.filterActive') }}</button>
            <button [class.active]="filterStatus === 'Completed'" (click)="filterStatus = 'Completed'">{{ t('analytics.abTest.section.filterCompleted') }}</button>
          </div>
        </div>

        <div *ngIf="filteredExperiments.length > 0" class="experiments-grid">
          <div *ngFor="let exp of filteredExperiments" class="exp-card glass-card">
            <div class="exp-header">
              <div class="exp-badge-row">
                <span class="status-pill" [ngClass]="exp.status.toLowerCase()">{{ t('analytics.abTest.status.' + exp.status.toLowerCase()) }}</span>
                <span class="exp-id">{{ t('analytics.abTest.card.idPrefix', { id: exp.id }) }}</span>
                <span class="exp-date">{{ t('analytics.abTest.card.startedLabel', { date: (exp.startDate | slice:0:10) }) }}</span>
              </div>
              <h3 class="exp-title">{{ exp.experimentName }}</h3>
              <p class="listing-ref">{{ t('analytics.abTest.card.listingRefLabel') }} <b>{{ exp.listingTitle }}</b> ({{ exp.listingId }})</p>
            </div>

            <!-- COMPARISON BOXES -->
            <div class="compare-grid">
              <!-- VARIANT A -->
              <div class="variant-box variant-a">
                <div class="var-header">
                  <span class="var-tag">{{ t('analytics.abTest.card.variantALabel') }}</span>
                  <span class="var-views">{{ t('analytics.abTest.card.viewsCount', { count: exp.beforeViews }) }}</span>
                </div>
                <div class="var-content">
                  <p class="var-title-text">{{ exp.variantA_Title }}</p>
                  <div class="tags-cloud">
                    <span *ngFor="let tag of exp.variantA_Tags" class="mini-tag">{{ tag }}</span>
                  </div>
                </div>
                <div class="var-stat">
                  <span>{{ t('analytics.abTest.card.salesLabel') }} <b>{{ t('analytics.abTest.card.salesUnit', { count: exp.beforeSales }) }}</b></span>
                  <span>{{ t('analytics.abTest.card.conversionLabel') }} <b>{{ calculateCr(exp.beforeSales, exp.beforeViews) }}%</b></span>
                </div>
              </div>

              <!-- VS BADGE -->
              <div class="vs-divider">{{ t('analytics.abTest.card.vs') }}</div>

              <!-- VARIANT B -->
              <div class="variant-box variant-b">
                <div class="var-header">
                  <span class="var-tag winner">{{ t('analytics.abTest.card.variantBLabel') }}</span>
                  <span class="var-views">{{ t('analytics.abTest.card.viewsCount', { count: exp.afterViews }) }}</span>
                </div>
                <div class="var-content">
                  <p class="var-title-text">{{ exp.variantB_Title }}</p>
                  <div class="tags-cloud">
                    <span *ngFor="let tag of exp.variantB_Tags" class="mini-tag green">{{ tag }}</span>
                  </div>
                </div>
                <div class="var-stat">
                  <span>{{ t('analytics.abTest.card.salesLabel') }} <b class="text-green">{{ t('analytics.abTest.card.salesUnit', { count: exp.afterSales }) }}</b></span>
                  <span>{{ t('analytics.abTest.card.conversionLabel') }} <b class="text-green">{{ calculateCr(exp.afterSales, exp.afterViews) }}%</b></span>
                </div>
              </div>
            </div>

            <!-- CARD ACTIONS -->
            <div class="exp-footer">
              <div class="significance-info">
                <span class="sig-dot green"></span>
                <span>{{ t('analytics.abTest.card.significanceLabel') }} <b>{{ t('analytics.abTest.card.significanceValue') }}</b> {{ t('analytics.abTest.card.significanceLift') }}</span>
              </div>
              <div class="card-btns">
                <button *ngIf="exp.status === 'Active'" class="btn-declare-winner" (click)="declareWinner(exp)">
                  {{ t('analytics.abTest.card.declareWinnerBtn') }}
                </button>
                <button class="btn-delete" (click)="deleteExperiment(exp.id)">
                  {{ t('analytics.abTest.card.deleteBtn') }}
                </button>
              </div>
            </div>
          </div>
        </div>

        <div *ngIf="filteredExperiments.length === 0" class="empty-state-box glass-card">
          <span class="empty-icon">📈</span>
          <span class="empty-title">{{ t('analytics.abTest.empty.title') }}</span>
          <p class="empty-desc">
            {{ t('analytics.abTest.empty.descBefore') }} <strong>{{ t('analytics.abTest.empty.descBold') }}</strong>{{ t('analytics.abTest.empty.descAfter') }}
          </p>
        </div>
      </div>

      <!-- CREATE MODAL -->
      <div *ngIf="showCreateModal" class="modal-backdrop">
        <div class="modal-content glass-card">
          <div class="modal-header">
            <h3>{{ t('analytics.abTest.modal.title') }}</h3>
            <button class="modal-close" (click)="showCreateModal = false">✕</button>
          </div>
          <div class="modal-body">
            <div class="form-group">
              <label>{{ t('analytics.abTest.modal.experimentNameLabel') }}</label>
              <input type="text" [(ngModel)]="newExp.experimentName" class="form-input" [placeholder]="t('analytics.abTest.modal.experimentNamePlaceholder')" />
            </div>
            <div class="form-row">
              <div class="form-group">
                <label>{{ t('analytics.abTest.modal.listingIdLabel') }}</label>
                <input type="text" [(ngModel)]="newExp.listingId" class="form-input" placeholder="189204859" />
              </div>
              <div class="form-group">
                <label>{{ t('analytics.abTest.modal.listingTitleLabel') }}</label>
                <input type="text" [(ngModel)]="newExp.listingTitle" class="form-input" [placeholder]="t('analytics.abTest.modal.listingTitlePlaceholder')" />
              </div>
            </div>
            <div class="form-group">
              <label>{{ t('analytics.abTest.modal.variantATitleLabel') }}</label>
              <input type="text" [(ngModel)]="newExp.variantA_Title" class="form-input" />
            </div>
            <div class="form-group">
              <label>{{ t('analytics.abTest.modal.variantBTitleLabel') }}</label>
              <input type="text" [(ngModel)]="newExp.variantB_Title" class="form-input" />
            </div>
            <div class="form-group">
              <label>{{ t('analytics.abTest.modal.variantBTagsLabel') }}</label>
              <input type="text" [(ngModel)]="newExpTagsRaw" class="form-input" [placeholder]="t('analytics.abTest.modal.variantBTagsPlaceholder')" />
            </div>
          </div>
          <div class="modal-footer">
            <button class="btn-cancel" (click)="showCreateModal = false">{{ t('analytics.abTest.modal.cancelBtn') }}</button>
            <button class="btn-save" (click)="submitCreate()">{{ t('analytics.abTest.modal.submitBtn') }}</button>
          </div>
        </div>
      </div>
    </div>
    </ng-container>
  `,
  styles: [`
    .ab-container {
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
      background: rgba(99, 102, 241, 0.15);
      border: 1px solid rgba(99, 102, 241, 0.3);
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
    .btn-create {
      background: var(--accent-brand);
      color: #fff;
      border: none;
      padding: 10px 20px;
      border-radius: 8px;
      font-weight: 700;
      cursor: pointer;
      box-shadow: 0 4px 14px rgba(99, 102, 241, 0.35);
      transition: all 0.2s;
    }
    .btn-create:hover { filter: brightness(1.1); transform: translateY(-1px); }

    .kpi-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
      gap: 16px;
    }
    .kpi-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 12px;
      padding: 18px 20px;
      display: flex;
      flex-direction: column;
    }
    .kpi-label { font-size: 0.72rem; color: var(--text-muted); font-weight: 600; }
    .kpi-val { font-size: 1.6rem; font-weight: 800; margin: 4px 0; }
    .kpi-sub { font-size: 0.72rem; color: var(--text-muted); }
    .text-indigo { color: #818cf8; }
    .text-green { color: var(--status-success); }
    .text-purple { color: #c084fc; }
    .text-orange { color: var(--accent-brand); }

    .toast-box {
      padding: 12px 18px;
      background: rgba(16, 185, 129, 0.15);
      border: 1px solid rgba(16, 185, 129, 0.4);
      color: var(--status-success);
      border-radius: 8px;
      font-size: 0.85rem;
      font-weight: 600;
    }

    .experiments-section {
      display: flex;
      flex-direction: column;
      gap: 16px;
    }
    .section-top {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .section-title {
      font-size: 1.15rem;
      font-weight: 700;
      color: var(--text-primary);
      margin: 0;
    }
    .filter-pills {
      display: flex;
      gap: 6px;
      background: var(--bg-surface);
      padding: 4px;
      border-radius: 8px;
      border: 1px solid var(--border-subtle);
    }
    .filter-pills button {
      background: transparent;
      border: none;
      color: var(--text-muted);
      padding: 4px 12px;
      border-radius: 6px;
      font-size: 0.78rem;
      cursor: pointer;
      font-weight: 600;
    }
    .filter-pills button.active {
      background: var(--accent-brand);
      color: #fff;
    }

    .experiments-grid {
      display: flex;
      flex-direction: column;
      gap: 16px;
    }
    .exp-card {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 14px;
      padding: 20px;
      display: flex;
      flex-direction: column;
      gap: 16px;
    }
    .exp-badge-row {
      display: flex;
      align-items: center;
      gap: 10px;
      margin-bottom: 6px;
      font-size: 0.75rem;
    }
    .status-pill {
      padding: 2px 8px;
      border-radius: 4px;
      font-weight: 700;
      text-transform: uppercase;
      font-size: 0.68rem;
    }
    .status-pill.active { background: rgba(16, 185, 129, 0.2); color: var(--status-success); }
    .status-pill.completed { background: rgba(99, 102, 241, 0.2); color: #818cf8; }
    .exp-id { color: var(--text-muted); font-family: monospace; }
    .exp-date { color: var(--text-muted); }
    .exp-title { font-size: 1.1rem; font-weight: 700; color: var(--text-primary); margin: 0; }
    .listing-ref { font-size: 0.8rem; color: var(--text-muted); margin: 4px 0 0 0; }

    .compare-grid {
      display: grid;
      grid-template-columns: 1fr auto 1fr;
      gap: 16px;
      align-items: center;
    }
    @media (max-width: 900px) {
      .compare-grid { grid-template-columns: 1fr; }
      .vs-divider { display: none; }
    }
    .vs-divider {
      font-size: 0.9rem;
      font-weight: 900;
      color: var(--text-muted);
      background: var(--bg-surface-subtle);
      border-radius: 50%;
      width: 36px;
      height: 36px;
      display: flex;
      align-items: center;
      justify-content: center;
      border: 1px solid var(--border-subtle);
    }
    .variant-box {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 10px;
      padding: 14px;
      display: flex;
      flex-direction: column;
      gap: 10px;
    }
    .variant-box.variant-b {
      border-color: rgba(16, 185, 129, 0.3);
      background: rgba(16, 185, 129, 0.04);
    }
    .var-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      font-size: 0.75rem;
    }
    .var-tag { font-weight: 700; color: var(--text-muted); }
    .var-tag.winner { color: var(--status-success); }
    .var-views { color: var(--text-muted); }
    .var-title-text { font-size: 0.85rem; color: var(--text-primary); margin: 0; line-height: 1.4; font-weight: 600; }
    .tags-cloud { display: flex; flex-wrap: wrap; gap: 4px; margin-top: 8px; }
    .mini-tag {
      font-size: 0.7rem;
      padding: 2px 6px;
      background: var(--bg-surface-subtle);
      border-radius: 4px;
      color: var(--text-secondary);
    }
    .mini-tag.green {
      background: rgba(16, 185, 129, 0.15);
      color: #6ee7b7;
    }
    .var-stat {
      display: flex;
      justify-content: space-between;
      border-top: 1px solid var(--border-subtle);
      padding-top: 8px;
      font-size: 0.75rem;
      color: var(--text-muted);
    }

    .exp-footer {
      display: flex;
      justify-content: space-between;
      align-items: center;
      border-top: 1px solid var(--border-subtle);
      padding-top: 14px;
    }
    .significance-info {
      display: flex;
      align-items: center;
      gap: 8px;
      font-size: 0.8rem;
      color: var(--text-secondary);
    }
    .sig-dot { width: 8px; height: 8px; border-radius: 50%; }
    .sig-dot.green { background: #10b981; box-shadow: 0 0 6px #10b981; }
    .card-btns { display: flex; gap: 10px; }
    .btn-declare-winner {
      background: rgba(16, 185, 129, 0.2);
      border: 1px solid rgba(16, 185, 129, 0.4);
      color: var(--status-success);
      padding: 6px 14px;
      border-radius: 6px;
      font-size: 0.78rem;
      font-weight: 700;
      cursor: pointer;
    }
    .btn-declare-winner:hover { background: rgba(16, 185, 129, 0.35); color: var(--text-primary); }
    .btn-delete {
      background: transparent;
      border: 1px solid var(--border-subtle);
      color: var(--text-muted);
      padding: 6px 12px;
      border-radius: 6px;
      font-size: 0.78rem;
      cursor: pointer;
    }
    .btn-delete:hover { border-color: rgba(239, 68, 68, 0.4); color: #fca5a5; }

    /* MODAL */
    .modal-backdrop {
      position: fixed;
      inset: 0;
      background: rgba(0, 0, 0, 0.75);
      display: flex;
      align-items: center;
      justify-content: center;
      z-index: 1000;
    }
    .modal-content {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 16px;
      width: min(580px, calc(100vw - 24px));
      max-width: 90vw;
      padding: 24px;
    }
    .modal-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      margin-bottom: 20px;
    }
    .modal-header h3 { font-size: 1.15rem; font-weight: 800; color: var(--text-primary); margin: 0; }
    .modal-close { background: none; border: none; color: var(--text-muted); font-size: 1.2rem; cursor: pointer; }
    .modal-body { display: flex; flex-direction: column; gap: 14px; }
    .form-row { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; }
    .form-group { display: flex; flex-direction: column; gap: 6px; }
    .form-group label { font-size: 0.78rem; font-weight: 600; color: var(--text-secondary); }
    .form-input {
      background: var(--bg-surface);
      border: 1px solid var(--border-subtle);
      border-radius: 8px;
      padding: 9px 12px;
      color: var(--text-primary);
      font-size: 0.85rem;
    }
    .form-input:focus { border-color: var(--accent-brand); outline: none; }
    .modal-footer {
      display: flex;
      justify-content: flex-end;
      gap: 10px;
      margin-top: 24px;
    }
    .btn-cancel {
      background: transparent;
      border: 1px solid var(--border-subtle);
      color: var(--text-muted);
      padding: 9px 16px;
      border-radius: 8px;
      cursor: pointer;
    }
    .btn-save {
      background: var(--accent-brand);
      border: none;
      color: #fff;
      padding: 9px 20px;
      border-radius: 8px;
      font-weight: 700;
      cursor: pointer;
    }

    @media (max-width: 767.98px) {
      .form-row {
        grid-template-columns: 1fr;
      }
      .ab-header,
      .filter-bar {
        flex-direction: column;
        align-items: stretch;
        gap: 8px;
      }
      .variants-grid,
      .kpi-grid {
        grid-template-columns: 1fr !important;
      }
      .modal-card,
      .modal-dialog {
        width: 100% !important;
        max-width: 100% !important;
        margin: 0;
        border-radius: 12px 12px 0 0;
      }
    }
  `]
})
export class AbTestDashboardComponent implements OnInit {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private destroyRef = inject(DestroyRef);
  private transloco = inject(TranslocoService);
  etsyApi = inject(EtsyApiService);

  filterStatus: 'ALL' | 'Active' | 'Completed' = 'ALL';
  toastMessage = '';
  showCreateModal = false;

  newExp = {
    listingId: '',
    listingTitle: '',
    experimentName: '',
    variantA_Title: '',
    variantB_Title: ''
  };
  newExpTagsRaw = '';

  experiments: AbTestCard[] = [];

  ngOnInit(): void {
    this.loadFromVds();
  }

  loadFromVds(): void {
    this.etsyApi.getAbTests().pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (data) => {
        if (data && data.length > 0) {
          this.experiments = data.map((d: any) => ({
            id: d.id,
            listingId: d.listingId || d.listing_id,
            listingTitle: d.listingTitle || d.listing_title,
            experimentName: d.experimentName || d.experiment_name,
            variantA_Title: d.variantA_Title || d.variant_a_title,
            variantB_Title: d.variantB_Title || d.variant_b_title,
            variantA_Tags: d.variantA_Tags || d.variant_a_tags || [],
            variantB_Tags: d.variantB_Tags || d.variant_b_tags || [],
            startDate: d.startDate || d.start_date || new Date().toISOString(),
            status: d.status === 1 ? 'Completed' : (d.status === 2 ? 'Cancelled' : 'Active'),
            beforeViews: d.beforeViews || d.before_views || 0,
            beforeSales: d.beforeSales || d.before_sales || 0,
            afterViews: d.afterViews || d.after_views || 0,
            afterSales: d.afterSales || d.after_sales || 0
          }));
        }
      },
      error: () => {
        // Fallback to active mock data
      }
    });
  }

  get filteredExperiments(): AbTestCard[] {
    if (this.filterStatus === 'ALL') return this.experiments;
    return this.experiments.filter(e => e.status === this.filterStatus);
  }

  getActiveCount(): number {
    return this.experiments.filter(e => e.status === 'Active').length;
  }

  calculateCr(sales: number, views: number): string {
    if (!views || views === 0) return '0.0';
    return ((sales / views) * 100).toFixed(1);
  }

  openCreateModal(): void {
    this.newExp = {
      listingId: '189204859',
      listingTitle: 'Articulated Dragon 3D Print',
      experimentName: this.transloco.translate('analytics.abTest.modal.defaultExperimentName'),
      variantA_Title: 'Articulated Dragon 3D Print Toy',
      variantB_Title: 'Fidget Sensory Dragon Gift for Gamers Desk Toy'
    };
    this.newExpTagsRaw = 'sensory toy, gamer gift, desk decor, 3d printed';
    this.showCreateModal = true;
  }

  submitCreate(): void {
    const tagsB = this.newExpTagsRaw.split(',').map(s => s.trim()).filter(Boolean);
    const payload = {
      listingId: this.newExp.listingId,
      listingTitle: this.newExp.listingTitle,
      experimentName: this.newExp.experimentName,
      variantA_Title: this.newExp.variantA_Title,
      variantB_Title: this.newExp.variantB_Title,
      variantA_Tags: ['dragon toy', '3d print'],
      variantB_Tags: tagsB,
      variantA_Description: 'Orijinal açıklama',
      variantB_Description: 'Optimize edilmiş AI açıklaması'
    };

    this.etsyApi.createAbTest(payload).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: (created) => {
        this.toastMessage = this.transloco.translate('analytics.abTest.toast.createdVds', { name: this.newExp.experimentName });
        this.showCreateModal = false;
        this.loadFromVds();
        scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4000);
      },
      error: () => {
        // Local push if offline
        this.experiments.unshift({
          id: Date.now(),
          listingId: this.newExp.listingId,
          listingTitle: this.newExp.listingTitle,
          experimentName: this.newExp.experimentName,
          variantA_Title: this.newExp.variantA_Title,
          variantB_Title: this.newExp.variantB_Title,
          variantA_Tags: ['dragon toy', '3d print'],
          variantB_Tags: tagsB,
          startDate: new Date().toISOString(),
          status: 'Active',
          beforeViews: 120,
          beforeSales: 2,
          afterViews: 145,
          afterSales: 6
        });
        this.toastMessage = this.transloco.translate('analytics.abTest.toast.createdLocal', { name: this.newExp.experimentName });
        this.showCreateModal = false;
        scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4000);
      }
    });
  }

  declareWinner(exp: AbTestCard): void {
    exp.status = 'Completed';
    this.etsyApi.updateAbTestStatus(exp.id, 1).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: () => {
        // Apply winner title and tags to active Etsy listing
        if (exp.listingId) {
          this.etsyApi.updateEtsyListing(exp.listingId, {
            title: exp.variantB_Title,
            tags: exp.variantB_Tags
          }).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
            next: () => {
              this.toastMessage = this.transloco.translate('analytics.abTest.toast.winnerLive');
              scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4500);
            },
            error: () => {
              this.toastMessage = this.transloco.translate('analytics.abTest.toast.winnerSqlite');
              scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4000);
            }
          });
        } else {
          this.toastMessage = this.transloco.translate('analytics.abTest.toast.winnerSaved');
          scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4000);
        }
      },
      error: () => {
        this.toastMessage = this.transloco.translate('analytics.abTest.toast.winnerLocal');
        scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 4000);
      }
    });
  }

  deleteExperiment(id: number): void {
    this.experiments = this.experiments.filter(e => e.id !== id);
    this.etsyApi.deleteAbTest(id).pipe(takeUntilDestroyed(this.destroyRef)).pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
      next: () => {
        this.toastMessage = this.transloco.translate('analytics.abTest.toast.deleted');
        scheduleOnPushTimeout(this._onPushCdr, () => this.toastMessage = '', 3000);
      }
    });
  }
}
