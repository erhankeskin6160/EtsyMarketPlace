import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { cn } from './cn.util';

export type UiKpiTone = 'neutral' | 'brand' | 'success' | 'danger' | 'warning' | 'info';

const VALUE_TONE_CLASSES: Record<UiKpiTone, string> = {
  neutral: 'text-ink',
  brand: 'text-brand',
  success: 'text-status-success',
  danger: 'text-status-danger',
  warning: 'text-status-warning',
  info: 'text-status-info'
};

const TAG_TONE_CLASSES: Record<UiKpiTone, string> = {
  neutral: 'bg-surface-subtle text-ink-muted',
  brand: 'bg-brand-soft text-brand',
  success: 'bg-status-success-soft text-status-success',
  danger: 'bg-status-danger-soft text-status-danger',
  warning: 'bg-status-warning-soft text-status-warning',
  info: 'bg-status-info-soft text-status-info'
};

@Component({
  selector: 'app-ui-kpi-card',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div
      [class]="containerClass()"
      [attr.role]="interactive() ? 'button' : null"
      [attr.tabindex]="interactive() ? 0 : null"
      (click)="onClick()"
      (keydown.enter)="onClick()"
      (keydown.space)="onSpace($event)"
    >
      <div class="flex items-center justify-between gap-2">
        <span [class]="labelClass()">{{ label() }}</span>
        @if (badge()) {
          <span [class]="badgeClass()">{{ badge() }}</span>
        }
      </div>

      <div class="mt-2 flex flex-wrap items-baseline gap-x-2 gap-y-0.5">
        <span [class]="valueClass()">{{ value() }}</span>
        @if (secondaryValue()) {
          <span class="text-xs font-medium text-ink-muted tabular-nums">{{ secondaryValue() }}</span>
        }
      </div>

      @if (hint()) {
        <p class="mt-1.5 text-xs text-ink-muted leading-snug truncate" [title]="hint()">{{ hint() }}</p>
      }

      <ng-content />
    </div>
  `
})
export class UiKpiCardComponent {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly secondaryValue = input<string>('');
  readonly badge = input<string>('');
  readonly hint = input<string>('');
  readonly tone = input<UiKpiTone>('neutral');
  readonly highlightDanger = input<boolean>(false);
  readonly highlightBrand = input<boolean>(false);
  readonly interactive = input<boolean>(false);
  readonly compact = input<boolean>(false);
  readonly extraClass = input<string>('');

  readonly cardClick = output<void>();

  readonly containerClass = computed(() =>
    cn(
      'relative flex flex-col justify-between rounded-md border bg-surface shadow-ps-xs transition-colors duration-150 min-w-0',
      this.compact() ? 'p-3' : 'p-4',
      this.highlightDanger()
        ? 'border-status-danger-border bg-status-danger-soft/40'
        : this.highlightBrand()
          ? 'border-brand-border'
          : 'border-line',
      this.interactive() && 'cursor-pointer hover:border-line-strong focus-visible:outline-none',
      this.extraClass()
    )
  );

  readonly labelClass = computed(() =>
    cn(
      'text-[11px] font-semibold uppercase tracking-wide truncate',
      this.highlightDanger() ? 'text-status-danger' : 'text-ink-muted'
    )
  );

  readonly valueClass = computed(() =>
    cn(
      'font-bold tabular-nums leading-tight',
      this.compact() ? 'text-base' : 'text-xl sm:text-2xl',
      VALUE_TONE_CLASSES[this.tone()]
    )
  );

  readonly badgeClass = computed(() =>
    cn(
      'inline-flex items-center rounded px-1.5 py-0.5 text-[11px] font-semibold tabular-nums shrink-0',
      TAG_TONE_CLASSES[this.tone()]
    )
  );

  onClick(): void {
    if (this.interactive()) {
      this.cardClick.emit();
    }
  }

  onSpace(event: Event): void {
    if (this.interactive()) {
      event.preventDefault();
      this.cardClick.emit();
    }
  }
}
