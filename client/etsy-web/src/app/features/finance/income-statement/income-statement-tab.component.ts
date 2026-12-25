import { markForCheckOnEmit } from '../../../core/utils/onpush-rx.util';
import { CommonModule } from '@angular/common';
import { Component, DestroyRef, Input, OnChanges, OnInit, SimpleChanges, computed, inject, signal, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService, provideTranslocoScope } from '@jsverse/transloco';
import { EMPTY, Observable, Subject, catchError, finalize, switchMap, tap, timeout } from 'rxjs';
import {
  CanceledOrderCostTarget,
  CommissionAccountTarget,
  DepreciationMethod,
  ExpenseFrequency,
  FixedAssetItemDto,
  IncomeStatementResponseDto,
  IncomeStatementSectionDto,
  InventoryPeriodAdjustmentDto,
  InventoryValuationMethod,
  OPERATING_EXPENSE_CATEGORY_OPTIONS,
  OperatingExpenseEntryDto,
  ShippingPackagingCostTarget,
  ShopAccountingProfileDto,
  TaxRegimeType
} from '../../../core/models/income-statement.models';
import { EtsyApiService } from '../../../core/services/etsy-api.service';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-income-statement-tab',
  standalone: true,
  imports: [CommonModule, FormsModule, TranslocoDirective],
  providers: [provideTranslocoScope('finance')],
  templateUrl: './income-statement-tab.component.html',
  styleUrls: ['./income-statement-tab.component.css']
})
export class IncomeStatementTabComponent implements OnInit, OnChanges {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private readonly etsyApi = inject(EtsyApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly transloco = inject(TranslocoService);

  @Input() shopId = '53236321';
  @Input() period = 'this_month';
  @Input() startDate: Date | null = null;
  @Input() endDate: Date | null = null;
  @Input() isTry = true;
  @Input() reloadToken = 0;

  readonly categoryOptions = OPERATING_EXPENSE_CATEGORY_OPTIONS;

  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly exportingFormat = signal<'excel' | 'pdf' | 'html' | null>(null);
  readonly exportIncludeDetails = signal(true);
  readonly exportIncludePrevious = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly toast = signal<string | null>(null);
  readonly liveAnnouncement = signal<string>('');
  readonly response = signal<IncomeStatementResponseDto | null>(null);
  readonly activeSubTab = signal<'statement' | 'expenses' | 'assets' | 'vouchers' | 'policy'>('statement');
  readonly expandedCode = signal<string | null>(null);
  readonly previewYoungOverride = signal<boolean | null>(null);
  readonly expenseSubmitted = signal(false);
  readonly assetSubmitted = signal(false);

  readonly doc = computed(() => this.response()?.statement ?? null);
  readonly loadedPeriodLabel = computed(() => {
    const d = this.doc();
    if (!d) return '';
    const fmt = (iso: string) => {
      const dt = new Date(iso);
      if (Number.isNaN(dt.getTime())) return iso.slice(0, 10);
      return dt.toLocaleDateString('tr-TR', { timeZone: 'Europe/Istanbul' });
    };
    return `${fmt(d.startDate)} — ${fmt(d.endDate)}`;
  });
  readonly notes = computed(() => this.response()?.dataCompletenessNotes ?? []);
  readonly expenses = computed(() => this.response()?.configuredExpenses ?? []);
  readonly assets = computed(() => this.response()?.fixedAssets ?? []);
  readonly savedProfile = computed<ShopAccountingProfileDto>(() => this.doc()?.appliedProfile ?? this.defaultProfile());

  readonly youngQuotaPct = computed(() => {
    const tb = this.doc()?.taxBridge;
    if (!tb || tb.youngEntrepreneurAnnualLimitTry <= 0) return 0;
    const used = tb.youngEntrepreneurAppliedInPeriodTry + tb.youngEntrepreneurPriorUsedTry;
    return Math.min(100, Math.max(0, Math.round((used / tb.youngEntrepreneurAnnualLimitTry) * 100)));
  });

  expenseForm: {
    entryDate: string;
    documentNo: string;
    category: number;
    description: string;
    amount: number;
    currency: string;
    exchangeRateToTry: number;
    isTaxDeductible: boolean;
    frequency: ExpenseFrequency;
    recurringEndDate: string;
  } = this.freshExpenseForm();

  assetForm: {
    assetName: string;
    assetAccountCode: string;
    expenseTargetCategory: number;
    acquisitionDate: string;
    acquisitionCostTry: number;
    salvageValueTry: number;
    usefulLifeYears: number;
    method: DepreciationMethod;
    isActive: boolean;
  } = this.freshAssetForm();

  profileForm: ShopAccountingProfileDto = this.defaultProfile();
  invForm: InventoryPeriodAdjustmentDto = this.defaultInventoryForm();

  private initialized = false;
  private lastLoadedQueryKey = '';
  private readonly refreshRequests$ = new Subject<void>();
  private toastTimer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    this.refreshRequests$
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          return this.etsyApi
            .getIncomeStatement(this.period, this.startDate, this.endDate, this.previewYoungOverride(), this.shopId)
            .pipe(
              timeout(65000),
              finalize(() => this.loading.set(false)),
              tap(res => {
                this.errorMessage.set(null);
                this.response.set(res);
                this.syncFormsFromResponse(res);
              }),
              catchError(err => {
                const msg = this.extractHttpErrorMessage(err, this.transloco.translate('finance.incomeStatement.loadError'));
                this.setError(msg);
                return EMPTY;
              })
            );
        }),
        takeUntilDestroyed(this.destroyRef)
      )
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe();

    this.destroyRef.onDestroy(() => {
      if (this.toastTimer) clearTimeout(this.toastTimer);
    });
  }

  ngOnInit(): void {
    this.initialized = true;
    this.lastLoadedQueryKey = this.buildQueryKey();
    this.refreshStatement();
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (!this.initialized) return;
    const rangeChanged = Boolean(changes['shopId'] || changes['period'] || changes['startDate'] || changes['endDate']);
    if (rangeChanged || changes['reloadToken']) {
      const nextKey = this.buildQueryKey();
      if (nextKey !== this.lastLoadedQueryKey) {
        this.lastLoadedQueryKey = nextKey;
        if (rangeChanged) {
          // Yeni tarih aralığı yüklenirken eski dönemin rakamlarının yanlışlıkla görünmesini engelle.
          this.response.set(null);
          this.errorMessage.set(null);
        }
        this.refreshStatement();
      }
    }
  }

  refreshStatement(): void {
    this.lastLoadedQueryKey = this.buildQueryKey();
    this.refreshRequests$.next();
  }

  toggleYoungPreview(enable: boolean): void {
    this.previewYoungOverride.set(enable);
    this.refreshStatement();
  }

  persistYoungMode(enable: boolean): void {
    const updated: ShopAccountingProfileDto = { ...this.profileForm, youngEntrepreneurModeEnabled: enable };
    const stateLabel = this.transloco.translate(enable ? 'finance.incomeStatement.stateActive' : 'finance.incomeStatement.stateInactive');
    this.executeSave(
      this.etsyApi.saveAccountingProfile(updated, this.shopId),
      this.transloco.translate('finance.incomeStatement.youngModeSaved', { state: stateLabel }),
      this.transloco.translate('finance.incomeStatement.profileSaveError'),
      () => this.previewYoungOverride.set(null)
    );
  }

  toggleExpand(code: string): void {
    this.expandedCode.set(this.expandedCode() === code ? null : code);
  }

  isSingleSubtotalSection(sec: IncomeStatementSectionDto): boolean {
    return sec.lines.length === 1 && sec.lines[0].isSubtotal;
  }

  isExpenseDescriptionInvalid(): boolean {
    return this.expenseSubmitted() && (!this.expenseForm.description || this.expenseForm.description.trim().length < 2);
  }

  isExpenseDateInvalid(): boolean {
    return this.expenseSubmitted() && !this.expenseForm.entryDate?.trim();
  }

  isExpenseAmountInvalid(): boolean {
    return this.expenseSubmitted() && !(Number(this.expenseForm.amount) > 0);
  }

  isAssetNameInvalid(): boolean {
    return this.assetSubmitted() && !this.assetForm.assetName.trim();
  }

  isAssetDateInvalid(): boolean {
    return this.assetSubmitted() && !this.assetForm.acquisitionDate?.trim();
  }

  isAssetCostInvalid(): boolean {
    return this.assetSubmitted() && !(Number(this.assetForm.acquisitionCostTry) > 0);
  }

  isAssetLifeOrSalvageInvalid(): boolean {
    if (!this.assetSubmitted()) return false;
    const life = Number(this.assetForm.usefulLifeYears);
    const salvage = Number(this.assetForm.salvageValueTry) || 0;
    const cost = Number(this.assetForm.acquisitionCostTry) || 0;
    return life < 1 || life > 50 || salvage < 0 || (cost > 0 && salvage >= cost);
  }

  submitExpense(): void {
    this.expenseSubmitted.set(true);
    this.errorMessage.set(null);

    if (this.isExpenseDateInvalid()) {
      this.failClientValidation('expDate', this.transloco.translate('finance.incomeStatement.valDate'));
      return;
    }
    if (this.isExpenseDescriptionInvalid()) {
      this.failClientValidation('expDesc', this.transloco.translate('finance.incomeStatement.valDesc'));
      return;
    }
    if (this.isExpenseAmountInvalid()) {
      this.failClientValidation('expAmount', this.transloco.translate('finance.incomeStatement.valAmount'));
      return;
    }

    this.executeSave(
      this.etsyApi.createOperatingExpense(
        {
          shopId: this.shopId,
          entryDate: this.expenseForm.entryDate,
          documentNo: this.expenseForm.documentNo,
          category: Number(this.expenseForm.category),
          description: this.expenseForm.description.trim(),
          amount: Number(this.expenseForm.amount),
          currency: this.expenseForm.currency,
          exchangeRateToTry: Number(this.expenseForm.exchangeRateToTry) || 0,
          isTaxDeductible: this.expenseForm.isTaxDeductible,
          frequency: Number(this.expenseForm.frequency) as ExpenseFrequency,
          recurringEndDate: this.expenseForm.frequency === 1 && this.expenseForm.recurringEndDate
            ? this.expenseForm.recurringEndDate
            : null
        },
        this.shopId
      ),
      this.transloco.translate('finance.incomeStatement.expenseSaved'),
      this.transloco.translate('finance.incomeStatement.expenseSaveError'),
      () => {
        this.expenseSubmitted.set(false);
        this.expenseForm = this.freshExpenseForm();
      }
    );
  }

  removeExpense(id: number): void {
    this.executeSave(
      this.etsyApi.deleteOperatingExpense(id, this.shopId),
      this.transloco.translate('finance.incomeStatement.expenseDeleted'),
      this.transloco.translate('finance.incomeStatement.expenseDeleteError')
    );
  }

  submitAsset(): void {
    this.assetSubmitted.set(true);
    this.errorMessage.set(null);

    if (this.isAssetNameInvalid()) {
      this.failClientValidation('assetName', this.transloco.translate('finance.incomeStatement.valAssetName'));
      return;
    }
    if (this.isAssetDateInvalid()) {
      this.failClientValidation('assetDate', this.transloco.translate('finance.incomeStatement.valAssetDate'));
      return;
    }
    if (this.isAssetCostInvalid()) {
      this.failClientValidation('assetCost', this.transloco.translate('finance.incomeStatement.valAssetCost'));
      return;
    }

    const life = Number(this.assetForm.usefulLifeYears);
    const salvage = Number(this.assetForm.salvageValueTry) || 0;
    const cost = Number(this.assetForm.acquisitionCostTry);
    if (!Number.isFinite(life) || life < 1 || life > 50) {
      this.failClientValidation('assetLife', this.transloco.translate('finance.incomeStatement.valAssetLife'));
      return;
    }
    if (salvage < 0 || salvage >= cost) {
      this.failClientValidation('assetLife', this.transloco.translate('finance.incomeStatement.valAssetSalvage'));
      return;
    }

    this.executeSave(
      this.etsyApi.createFixedAsset(
        {
          shopId: this.shopId,
          assetName: this.assetForm.assetName.trim(),
          assetAccountCode: this.assetForm.assetAccountCode || '253',
          expenseTargetCategory: Number(this.assetForm.expenseTargetCategory),
          acquisitionDate: this.assetForm.acquisitionDate,
          acquisitionCostTry: cost,
          salvageValueTry: salvage,
          usefulLifeYears: life,
          method: Number(this.assetForm.method) as DepreciationMethod,
          isActive: true
        },
        this.shopId
      ),
      this.transloco.translate('finance.incomeStatement.assetSaved'),
      this.transloco.translate('finance.incomeStatement.assetSaveError'),
      () => {
        this.assetSubmitted.set(false);
        this.assetForm = this.freshAssetForm();
      }
    );
  }

  removeAsset(id: number): void {
    this.executeSave(
      this.etsyApi.deleteFixedAsset(id, this.shopId),
      this.transloco.translate('finance.incomeStatement.assetDeleted'),
      this.transloco.translate('finance.incomeStatement.assetDeleteError')
    );
  }

  saveProfile(): void {
    this.executeSave(
      this.etsyApi.saveAccountingProfile(this.profileForm, this.shopId),
      this.transloco.translate('finance.incomeStatement.policySaved'),
      this.transloco.translate('finance.incomeStatement.policySaveError'),
      () => this.previewYoungOverride.set(null)
    );
  }

  saveInventory(): void {
    this.executeSave(
      this.etsyApi.saveInventoryAdjustment({ ...this.invForm, shopId: this.shopId }, this.shopId),
      this.transloco.translate('finance.incomeStatement.invSaved'),
      this.transloco.translate('finance.incomeStatement.invSaveError')
    );
  }

  previewPeriodicCogs(): number {
    const netPurch = (Number(this.invForm.grossPurchasesTry) || 0) - (Number(this.invForm.purchaseReturnsAndDiscountsTry) || 0);
    return Math.max(0, (Number(this.invForm.openingInventoryTry) || 0) + netPurch - (Number(this.invForm.closingInventoryTry) || 0));
  }

  printReport(): void {
    window.print();
  }

  exportOfficial(format: 'excel' | 'pdf' | 'html'): void {
    const d = this.doc();
    if (!d || this.exportingFormat()) return;

    this.errorMessage.set(null);
    this.exportingFormat.set(format);

    this.etsyApi
      .exportIncomeStatement(
        format,
        this.period,
        this.startDate,
        this.endDate,
        this.previewYoungOverride(),
        {
          includeDetails: this.exportIncludeDetails(),
          includePreviousPeriod: this.exportIncludePrevious()
        },
        this.shopId
      )
      .pipe(
        timeout(45000),
        finalize(() => this.exportingFormat.set(null)),
        takeUntilDestroyed(this.destroyRef)
      )
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: resp => {
          const blob = resp.body;
          if (!blob) {
            this.setError(this.transloco.translate('finance.incomeStatement.exportError'));
            return;
          }
          const ext = format === 'excel' ? 'xlsx' : format;
          const fallbackName = `Gelir_Tablosu_${d.shopId}_${d.startDate.slice(0, 10)}.${ext}`;
          const filename = this.extractFilenameFromDisposition(resp.headers.get('content-disposition')) || fallbackName;
          const url = URL.createObjectURL(blob);
          const a = document.createElement('a');
          a.href = url;
          a.download = filename;
          a.click();
          URL.revokeObjectURL(url);
          this.showToast(this.transloco.translate('finance.incomeStatement.exportDownloaded', { format: ext.toUpperCase() }));
        },
        error: err => {
          this.setError(this.extractHttpErrorMessage(err, this.transloco.translate('finance.incomeStatement.exportError')));
        }
      });
  }

  private extractFilenameFromDisposition(header: string | null): string | null {
    if (!header) return null;
    const utf8Match = /filename\*=UTF-8''([^;]+)/i.exec(header);
    if (utf8Match?.[1]) {
      try {
        return decodeURIComponent(utf8Match[1].trim());
      } catch {
        return utf8Match[1].trim();
      }
    }
    const plainMatch = /filename="?([^";]+)"?/i.exec(header);
    return plainMatch?.[1]?.trim() || null;
  }

  exportExcelCsv(): void {
    const d = this.doc();
    if (!d) return;

    const esc = (v: string | number): string => `"${String(v ?? '').replace(/"/g, '""')}"`;
    const num = (v: number): string => v.toFixed(2).replace('.', ',');

    const rows: string[] = [];
    rows.push([this.transloco.translate('finance.incomeStatement.csvTitle'), '', '', '', ''].map(esc).join(';'));
    rows.push([
      this.transloco.translate('finance.incomeStatement.csvShop'),
      d.shopId,
      this.transloco.translate('finance.incomeStatement.csvDate'),
      `${d.startDate.slice(0, 10)} — ${d.endDate.slice(0, 10)}`,
      this.transloco.translate('finance.incomeStatement.csvAvgRate', { rate: num(d.averageExchangeRate) })
    ].map(esc).join(';'));
    rows.push([
      this.transloco.translate('finance.incomeStatement.csvColCode'),
      this.transloco.translate('finance.incomeStatement.csvColAccount'),
      this.transloco.translate('finance.incomeStatement.csvColTry'),
      this.transloco.translate('finance.incomeStatement.csvColUsd'),
      this.transloco.translate('finance.incomeStatement.csvColShare'),
      this.transloco.translate('finance.incomeStatement.csvColNote')
    ].map(esc).join(';'));

    for (const sec of d.sections) {
      if (!this.isSingleSubtotalSection(sec)) {
        rows.push([sec.sectionCode, sec.title, '', '', '', ''].map(esc).join(';'));
      }
      for (const l of sec.lines) {
        const valTry = l.isSubtotal || l.isFinalResult ? l.signedAmountTry : (l.isDeduction && l.amountTry > 0 ? -l.amountTry : l.amountTry);
        const valUsd = l.isSubtotal || l.isFinalResult ? l.signedAmountUsd : (l.isDeduction && l.amountUsd > 0 ? -l.amountUsd : l.amountUsd);
        rows.push([
          l.accountCode,
          l.accountName,
          num(valTry),
          num(valUsd),
          `${l.shareOfNetSalesPct.toFixed(1)}%`,
          l.note || ''
        ].map(esc).join(';'));
      }
    }

    rows.push('');
    rows.push([this.transloco.translate('finance.incomeStatement.csvTaxBridgeTitle'), '', '', '', '', ''].map(esc).join(';'));
    rows.push([
      this.transloco.translate('finance.incomeStatement.csvCommercialProfit'), num(d.taxBridge.commercialProfit690Try),
      this.transloco.translate('finance.incomeStatement.csvKkeg'), num(d.taxBridge.kkegAdditions950Try),
      this.transloco.translate('finance.incomeStatement.csvBagkur'), num(d.taxBridge.bagkurDeductionTry)
    ].map(esc).join(';'));
    rows.push([
      this.transloco.translate('finance.incomeStatement.csvYoungExemption'), num(d.taxBridge.youngEntrepreneurAppliedInPeriodTry),
      this.transloco.translate('finance.incomeStatement.csvTaxBase'), num(d.taxBridge.taxableBaseTry),
      this.transloco.translate('finance.incomeStatement.csvTax691'), num(d.taxBridge.estimatedTax691Try)
    ].map(esc).join(';'));

    const blob = new Blob(['\uFEFF' + rows.join('\r\n')], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${this.transloco.translate('finance.incomeStatement.csvFilenamePrefix')}-${d.shopId}-${d.startDate.slice(0, 10)}.csv`;
    a.click();
    URL.revokeObjectURL(url);
    this.showToast(this.transloco.translate('finance.incomeStatement.csvDownloaded'));
  }

  formatAmount(tryVal: number, usdVal: number): string {
    return this.isTry ? this.formatTry(tryVal) : this.formatUsd(usdVal);
  }

  formatTry(val: number): string {
    const n = Number(val || 0);
    const abs = Math.abs(n).toLocaleString('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    return n < 0 ? `-₺${abs}` : `₺${abs}`;
  }

  formatUsd(val: number): string {
    const n = Number(val || 0);
    const abs = Math.abs(n).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    return n < 0 ? `-$${abs}` : `$${abs}`;
  }

  private executeSave<T>(
    request$: Observable<T>,
    successMsg: string,
    fallbackError: string,
    onSuccess?: (result: T) => void
  ): void {
    if (this.saving()) return;
    this.errorMessage.set(null);
    this.toast.set(null);
    this.saving.set(true);

    request$
      .pipe(
        timeout(20000),
        finalize(() => this.saving.set(false)),
        takeUntilDestroyed(this.destroyRef)
      )
      .pipe(markForCheckOnEmit(this._onPushCdr)).subscribe({
        next: res => {
          onSuccess?.(res);
          this.showToast(successMsg);
          this.refreshStatement();
        },
        error: err => {
          this.setError(this.extractHttpErrorMessage(err, fallbackError));
        }
      });
  }

  private buildQueryKey(): string {
    const startMs = this.startDate ? this.startDate.getTime() : 0;
    const endMs = this.endDate ? this.endDate.getTime() : 0;
    return `${this.shopId}|${this.period}|${startMs}|${endMs}|${this.reloadToken}`;
  }

  private failClientValidation(elementId: string, message: string): void {
    this.setError(message);
    document.getElementById(elementId)?.focus();
  }

  private setError(message: string): void {
    this.toast.set(null);
    this.errorMessage.set(message);
    this.liveAnnouncement.set(message);
  }

  private extractHttpErrorMessage(err: unknown, fallback: string): string {
    const anyErr = err as Record<string, any> | null | undefined;
    if (!anyErr) return fallback;
    if (anyErr['name'] === 'TimeoutError') {
      return this.transloco.translate('finance.incomeStatement.errTimeout');
    }
    if (anyErr['status'] === 0) {
      return this.transloco.translate('finance.incomeStatement.errNetwork');
    }
    if (anyErr['status'] === 401) {
      return this.transloco.translate('finance.incomeStatement.errUnauthorized');
    }
    const body = anyErr['error'];
    if (typeof body === 'string' && body.trim()) return body.trim();
    if (body && typeof body === 'object') {
      if (typeof body['message'] === 'string' && body['message'].trim()) return body['message'].trim();
      if (typeof body['error'] === 'string' && body['error'].trim()) return body['error'].trim();
      if (Array.isArray(body['errors']) && body['errors'].length > 0) {
        return body['errors'].join(' ');
      }
      if (body['errors'] && typeof body['errors'] === 'object') {
        const flattened = Object.values(body['errors'])
          .flatMap(v => Array.isArray(v) ? v : [v])
          .map(v => String(v ?? '').trim())
          .filter(Boolean);
        if (flattened.length > 0) return flattened.join(' ');
      }
      if (typeof body['title'] === 'string' && body['title'].trim()) return body['title'].trim();
    }
    if (typeof anyErr['message'] === 'string' && anyErr['message'].trim() && anyErr['status'] == null) {
      return anyErr['message'].trim();
    }
    return fallback;
  }

  private syncFormsFromResponse(res: IncomeStatementResponseDto): void {
    const p = res.statement.appliedProfile;
    if (this.previewYoungOverride() === null) {
      this.profileForm = { ...p };
    }
    const now = new Date();
    const match = res.inventoryAdjustments.find(a => a.year === now.getFullYear() && a.month === now.getMonth() + 1)
      ?? res.inventoryAdjustments[0];
    if (match) {
      this.invForm = { ...match };
    }
  }

  private freshExpenseForm() {
    const today = new Date().toISOString().slice(0, 10);
    return {
      entryDate: today,
      documentNo: '',
      category: 632,
      description: '',
      amount: 0,
      currency: 'TRY',
      exchangeRateToTry: 0,
      isTaxDeductible: true,
      frequency: 0 as ExpenseFrequency,
      recurringEndDate: ''
    };
  }

  private freshAssetForm() {
    const today = new Date().toISOString().slice(0, 10);
    return {
      assetName: '',
      assetAccountCode: '253',
      expenseTargetCategory: 632,
      acquisitionDate: today,
      acquisitionCostTry: 0,
      salvageValueTry: 0,
      usefulLifeYears: 5,
      method: 0 as DepreciationMethod,
      isActive: true
    };
  }

  private defaultProfile(): ShopAccountingProfileDto {
    return {
      shopId: this.shopId,
      commissionTarget: 0 as CommissionAccountTarget,
      shippingTarget: 0 as ShippingPackagingCostTarget,
      canceledCostTarget: 0 as CanceledOrderCostTarget,
      inventoryMethod: 0 as InventoryValuationMethod,
      taxRegime: 0 as TaxRegimeType,
      youngEntrepreneurModeEnabled: true,
      youngEntrepreneurAnnualLimitTry: 400000,
      youngEntrepreneurPriorUsedTry: 0,
      eExportExemptionRatePct: 0,
      customOrCorporateTaxRatePct: 25,
      customGvkBracketsJson: null,
      includeFxSpreadAndExchangeDifference: true
    };
  }

  private defaultInventoryForm(): InventoryPeriodAdjustmentDto {
    const now = new Date();
    return {
      shopId: this.shopId,
      year: now.getFullYear(),
      month: now.getMonth() + 1,
      openingInventoryTry: 0,
      grossPurchasesTry: 0,
      purchaseReturnsAndDiscountsTry: 0,
      closingInventoryTry: 0,
      notes: ''
    };
  }

  private showToast(msg: string): void {
    this.errorMessage.set(null);
    this.toast.set(msg);
    this.liveAnnouncement.set(msg);
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => {
      if (this.toast() === msg) this.toast.set(null);
    }, 5000);
  }
}
