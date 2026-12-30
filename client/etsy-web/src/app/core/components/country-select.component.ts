import { scheduleOnPushTimeout } from '../utils/onpush-rx.util';
import { Component, ElementRef, EventEmitter, HostListener, Input, OnChanges, Output, SimpleChanges, ViewChild, inject, ChangeDetectionStrategy, ChangeDetectorRef } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { LanguageService } from '../i18n/language.service';
import {
  WorldCountry,
  filterWorldCountries,
  findCountryByCode,
  findCountryByNameOrCode
} from '../data/world-countries.data';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-country-select',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="country-select-root" [class.is-open]="isOpen" [class.is-disabled]="disabled">
      <button
        #triggerBtn
        type="button"
        class="country-trigger"
        [disabled]="disabled"
        [attr.aria-expanded]="isOpen"
        aria-haspopup="listbox"
        (click)="toggleDropdown()"
        (keydown)="onTriggerKeydown($event)">
        <span class="trigger-left">
          <ng-container *ngIf="selectedCountry; else fallbackSelected">
            <img
              *ngIf="!failedFlags.has(selectedCountry.code)"
              [src]="selectedCountry.flagUrl"
              [alt]="selectedCountry.code"
              class="flag-img"
              width="20"
              height="15"
              (error)="onFlagError(selectedCountry.code)" />
            <span *ngIf="failedFlags.has(selectedCountry.code)" class="flag-fallback">{{ selectedCountry.code }}</span>
            <span class="country-label-wrap">
              <span class="country-primary">{{ getPrimaryLabel(selectedCountry) }}</span>
              <span *ngIf="getSecondaryLabel(selectedCountry) as sec" class="country-secondary">{{ sec }}</span>
            </span>
          </ng-container>
          <ng-template #fallbackSelected>
            <span *ngIf="countryName" class="country-primary">{{ countryName }}</span>
            <span *ngIf="!countryName" class="country-placeholder">{{ placeholder }}</span>
          </ng-template>
        </span>

        <span class="trigger-right">
          <span *ngIf="selectedCountry" class="iso-pill">{{ selectedCountry.code }}</span>
          <svg class="chevron-icon" [class.rotated]="isOpen" viewBox="0 0 20 20" fill="none" aria-hidden="true">
            <path d="M5.5 7.5L10 12L14.5 7.5" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" />
          </svg>
        </span>
      </button>

      <div
        *ngIf="isOpen"
        #dropdownPanel
        class="country-dropdown-panel"
        [class.open-upward]="openUpward"
        [style.top.px]="panelTop"
        [style.bottom.px]="panelBottom"
        [style.left.px]="panelLeft"
        [style.width.px]="panelWidth"
        (mousedown)="$event.stopPropagation()">
        <div class="search-box-wrap">
          <svg class="search-icon" viewBox="0 0 20 20" fill="none" aria-hidden="true">
            <circle cx="9" cy="9" r="5.5" stroke="currentColor" stroke-width="1.7" />
            <path d="M13.2 13.2L16.8 16.8" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" />
          </svg>
          <input
            #searchInput
            type="text"
            class="country-search-input"
            [(ngModel)]="searchQuery"
            (ngModelChange)="onSearchChange($event)"
            (keydown)="onSearchKeydown($event)"
            [placeholder]="searchPlaceholder"
            autocomplete="off"
            spellcheck="false" />
          <button
            *ngIf="searchQuery"
            type="button"
            class="search-clear-btn"
            (click)="clearSearch()"
            aria-label="Clear search">
            ×
          </button>
        </div>

        <div class="country-options-list" role="listbox" #optionsList>
          <button
            *ngFor="let item of filteredCountries; let idx = index; trackBy: trackByCode"
            type="button"
            role="option"
            class="country-option"
            [class.is-selected]="selectedCountry?.code === item.code"
            [class.is-highlighted]="highlightedIndex === idx"
            [attr.aria-selected]="selectedCountry?.code === item.code"
            [attr.data-index]="idx"
            (mouseenter)="highlightedIndex = idx"
            (click)="selectCountry(item)">
            <span class="option-left">
              <img
                *ngIf="!failedFlags.has(item.code)"
                [src]="item.flagUrl"
                [alt]="item.code"
                class="flag-img"
                width="20"
                height="15"
                loading="lazy"
                (error)="onFlagError(item.code)" />
              <span *ngIf="failedFlags.has(item.code)" class="flag-fallback">{{ item.code }}</span>
              <span class="option-names">
                <span class="option-primary">{{ getPrimaryLabel(item) }}</span>
                <span *ngIf="getSecondaryLabel(item) as sec" class="option-secondary">{{ sec }}</span>
              </span>
            </span>

            <span class="option-right">
              <span class="iso-pill">{{ item.code }}</span>
              <svg *ngIf="selectedCountry?.code === item.code" class="check-icon" viewBox="0 0 16 16" fill="none" aria-hidden="true">
                <path d="M3.2 8.4L6.4 11.5L12.8 4.8" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" />
              </svg>
            </span>
          </button>

          <div *ngIf="filteredCountries.length === 0" class="country-empty-state">
            {{ noResultsText }}
          </div>
        </div>
      </div>
    </div>
  `,
  styles: [`
    :host {
      display: block;
      width: 100%;
    }
    .country-select-root {
      position: relative;
      width: 100%;
    }
    .country-trigger {
      width: 100%;
      min-height: 33px;
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      border-radius: 6px;
      padding: 5px 10px;
      color: var(--text-primary);
      font-size: 0.8rem;
      font-weight: 700;
      cursor: pointer;
      outline: none;
      text-align: left;
      transition: border-color 0.15s ease, box-shadow 0.15s ease, background 0.15s ease;
    }
    .country-trigger:hover:not(:disabled) {
      border-color: var(--border-strong);
      background: #243247;
    }
    .country-select-root.is-open .country-trigger,
    .country-trigger:focus-visible {
      border-color: #3b82f6;
      box-shadow: 0 0 0 2px rgba(59, 130, 246, 0.25);
    }
    .country-trigger:disabled {
      opacity: 0.55;
      cursor: not-allowed;
    }
    .trigger-left {
      display: flex;
      align-items: center;
      gap: 8px;
      min-width: 0;
      flex: 1 1 auto;
    }
    .trigger-right {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      flex-shrink: 0;
    }
    .flag-img {
      width: 20px;
      height: 15px;
      object-fit: cover;
      border-radius: 2px;
      flex-shrink: 0;
      box-shadow: var(--shadow-sm);
      border: 1px solid var(--border-subtle);
    }
    .flag-fallback {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      width: 22px;
      height: 15px;
      border-radius: 2px;
      background: #334155;
      color: var(--text-secondary);
      font-size: 0.62rem;
      font-weight: 700;
      font-family: 'JetBrains Mono', monospace;
      flex-shrink: 0;
    }
    .country-label-wrap {
      display: inline-flex;
      align-items: baseline;
      gap: 6px;
      min-width: 0;
      overflow: hidden;
    }
    .country-primary {
      color: var(--text-primary);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .country-secondary {
      color: var(--text-muted);
      font-size: 0.72rem;
      font-weight: 500;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .country-placeholder {
      color: var(--text-muted);
      font-weight: 500;
    }
    .iso-pill {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      padding: 1px 5px;
      border-radius: 4px;
      background: var(--bg-surface-subtle);
      border: 1px solid var(--border-subtle);
      color: var(--text-secondary);
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.68rem;
      font-weight: 700;
      letter-spacing: 0.04em;
    }
    .chevron-icon {
      width: 15px;
      height: 15px;
      color: var(--text-muted);
      transition: transform 0.16s ease;
    }
    .chevron-icon.rotated {
      transform: rotate(180deg);
      color: #60a5fa;
    }
    .country-dropdown-panel {
      position: fixed;
      z-index: 10050;
      background: var(--bg-surface);
      border: 1px solid var(--border-strong);
      border-radius: 10px;
      box-shadow: var(--shadow-md);
      overflow: hidden;
      display: flex;
      flex-direction: column;
      min-width: 260px;
    }
    .search-box-wrap {
      display: flex;
      align-items: center;
      gap: 7px;
      padding: 8px 10px;
      background: #162033;
      border-bottom: 1px solid var(--border-subtle);
    }
    .search-icon {
      width: 15px;
      height: 15px;
      color: var(--text-muted);
      flex-shrink: 0;
    }
    .country-search-input {
      flex: 1 1 auto;
      min-width: 0;
      background: transparent;
      border: none;
      outline: none;
      color: var(--text-primary);
      font-size: 0.8rem;
      font-weight: 500;
    }
    .country-search-input::placeholder {
      color: var(--text-muted);
    }
    .search-clear-btn {
      background: rgba(148, 163, 184, 0.18);
      border: none;
      color: var(--text-secondary);
      width: 18px;
      height: 18px;
      border-radius: 50%;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      font-size: 0.85rem;
      line-height: 1;
      cursor: pointer;
      flex-shrink: 0;
    }
    .search-clear-btn:hover {
      background: rgba(239, 68, 68, 0.35);
      color: var(--text-primary);
    }
    .country-options-list {
      max-height: 240px;
      overflow-y: auto;
      padding: 4px;
      scrollbar-width: thin;
      scrollbar-color: rgba(148, 163, 184, 0.35) transparent;
    }
    .country-options-list::-webkit-scrollbar {
      width: 6px;
    }
    .country-options-list::-webkit-scrollbar-thumb {
      background: rgba(148, 163, 184, 0.35);
      border-radius: 4px;
    }
    .country-option {
      width: 100%;
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      padding: 7px 9px;
      border: none;
      border-radius: 6px;
      background: transparent;
      color: var(--text-secondary);
      font-size: 0.8rem;
      cursor: pointer;
      text-align: left;
      transition: background 0.12s ease;
    }
    .country-option.is-highlighted {
      background: rgba(59, 130, 246, 0.18);
      color: var(--text-primary);
    }
    .country-option.is-selected {
      background: rgba(37, 99, 235, 0.28);
      color: var(--text-primary);
    }
    .option-left {
      display: flex;
      align-items: center;
      gap: 9px;
      min-width: 0;
      flex: 1 1 auto;
    }
    .option-names {
      display: flex;
      flex-direction: column;
      min-width: 0;
    }
    .option-primary {
      font-weight: 600;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .option-secondary {
      font-size: 0.7rem;
      color: var(--text-muted);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .option-right {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      flex-shrink: 0;
    }
    .check-icon {
      width: 14px;
      height: 14px;
      color: #60a5fa;
    }
    .country-empty-state {
      padding: 18px 12px;
      text-align: center;
      color: var(--text-muted);
      font-size: 0.78rem;
    }
  `]
})
export class CountrySelectComponent implements OnChanges {
  private readonly _onPushCdr = inject(ChangeDetectorRef);
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  private readonly languageService = inject(LanguageService);

  @ViewChild('triggerBtn') triggerBtn?: ElementRef<HTMLButtonElement>;
  @ViewChild('searchInput') searchInput?: ElementRef<HTMLInputElement>;
  @ViewChild('optionsList') optionsList?: ElementRef<HTMLDivElement>;

  @Input() countryCode = '';
  @Input() countryName = '';
  @Input() placeholder = 'Select country...';
  @Input() searchPlaceholder = 'Search country or ISO code...';
  @Input() noResultsText = 'No countries found';
  @Input() disabled = false;

  @Output() countrySelect = new EventEmitter<WorldCountry>();

  isOpen = false;
  searchQuery = '';
  filteredCountries: WorldCountry[] = filterWorldCountries('');
  selectedCountry?: WorldCountry;
  highlightedIndex = 0;
  failedFlags = new Set<string>();

  openUpward = false;
  panelTop: number | null = null;
  panelBottom: number | null = null;
  panelLeft = 0;
  panelWidth = 280;

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['countryCode'] || changes['countryName']) {
      this.syncSelectedCountry();
    }
  }

  private syncSelectedCountry(): void {
    const byCode = findCountryByCode(this.countryCode);
    if (byCode) {
      this.selectedCountry = byCode;
      return;
    }
    this.selectedCountry = findCountryByNameOrCode(this.countryName, this.countryCode);
  }

  getPrimaryLabel(country: WorldCountry): string {
    return this.languageService.activeLang() === 'tr' ? country.nameTr : country.nameEn;
  }

  getSecondaryLabel(country: WorldCountry): string | null {
    if (this.languageService.activeLang() === 'tr') {
      return country.nameTr.toLowerCase() !== country.nameEn.toLowerCase() ? country.nameEn : null;
    }
    return null;
  }

  toggleDropdown(): void {
    if (this.disabled) return;
    if (this.isOpen) {
      this.closeDropdown();
    } else {
      this.openDropdown();
    }
  }

  openDropdown(): void {
    this.isOpen = true;
    this.searchQuery = '';
    this.filteredCountries = filterWorldCountries('');
    this.highlightedIndex = Math.max(
      0,
      this.selectedCountry
        ? this.filteredCountries.findIndex(c => c.code === this.selectedCountry!.code)
        : 0
    );
    this.updatePanelPosition();

    scheduleOnPushTimeout(this._onPushCdr, () => {
      this.searchInput?.nativeElement?.focus();
      this.scrollHighlightedIntoView();
    }, 0);
  }

  closeDropdown(): void {
    this.isOpen = false;
    this.searchQuery = '';
  }

  onSearchChange(query: string): void {
    this.filteredCountries = filterWorldCountries(query);
    this.highlightedIndex = 0;
  }

  clearSearch(): void {
    this.searchQuery = '';
    this.onSearchChange('');
    this.searchInput?.nativeElement?.focus();
  }

  selectCountry(country: WorldCountry): void {
    this.selectedCountry = country;
    this.countrySelect.emit(country);
    this.closeDropdown();
    this.triggerBtn?.nativeElement?.focus();
  }

  onFlagError(code: string): void {
    this.failedFlags.add(code);
  }

  trackByCode(_index: number, item: WorldCountry): string {
    return item.code;
  }

  onTriggerKeydown(event: KeyboardEvent): void {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp' || event.key === 'Enter' || event.key === ' ') {
      event.preventDefault();
      if (!this.isOpen) {
        this.openDropdown();
      }
    }
  }

  onSearchKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      this.closeDropdown();
      this.triggerBtn?.nativeElement?.focus();
      return;
    }

    if (event.key === 'ArrowDown') {
      event.preventDefault();
      if (this.filteredCountries.length > 0) {
        this.highlightedIndex = (this.highlightedIndex + 1) % this.filteredCountries.length;
        this.scrollHighlightedIntoView();
      }
      return;
    }

    if (event.key === 'ArrowUp') {
      event.preventDefault();
      if (this.filteredCountries.length > 0) {
        this.highlightedIndex =
          (this.highlightedIndex - 1 + this.filteredCountries.length) % this.filteredCountries.length;
        this.scrollHighlightedIntoView();
      }
      return;
    }

    if (event.key === 'Enter') {
      event.preventDefault();
      const chosen = this.filteredCountries[this.highlightedIndex];
      if (chosen) {
        this.selectCountry(chosen);
      }
    }
  }

  private scrollHighlightedIntoView(): void {
    const listEl = this.optionsList?.nativeElement;
    if (!listEl) return;
    const activeEl = listEl.querySelector<HTMLElement>(`[data-index="${this.highlightedIndex}"]`);
    if (activeEl) {
      activeEl.scrollIntoView({ block: 'nearest' });
    }
  }

  private updatePanelPosition(): void {
    const triggerEl = this.triggerBtn?.nativeElement;
    if (!triggerEl) return;

    const rect = triggerEl.getBoundingClientRect();
    const viewportHeight = window.innerHeight;
    const viewportWidth = window.innerWidth;
    const estimatedPanelHeight = 300;
    const spaceBelow = viewportHeight - rect.bottom;
    const spaceAbove = rect.top;

    this.openUpward = spaceBelow < estimatedPanelHeight && spaceAbove > spaceBelow;
    this.panelWidth = Math.max(rect.width, 280);
    this.panelLeft = Math.min(rect.left, Math.max(8, viewportWidth - this.panelWidth - 8));

    if (this.openUpward) {
      this.panelTop = null;
      this.panelBottom = viewportHeight - rect.top + 6;
    } else {
      this.panelTop = rect.bottom + 6;
      this.panelBottom = null;
    }
  }

  @HostListener('document:mousedown', ['$event'])
  onDocumentMouseDown(event: MouseEvent): void {
    if (!this.isOpen) return;
    const target = event.target as Node | null;
    if (target && !this.hostRef.nativeElement.contains(target)) {
      this.closeDropdown();
    }
  }

  @HostListener('window:resize')
  onWindowResize(): void {
    if (this.isOpen) {
      this.updatePanelPosition();
    }
  }
}
