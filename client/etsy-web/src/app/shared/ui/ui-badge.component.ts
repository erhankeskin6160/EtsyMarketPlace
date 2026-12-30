import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { cn } from './cn.util';

export type UiBadgeTone = 'neutral' | 'brand' | 'success' | 'danger' | 'warning' | 'info';

const TONE_CLASSES: Record<UiBadgeTone, string> = {
  neutral: 'bg-surface-subtle text-ink-secondary border-line',
  brand: 'bg-brand-soft text-brand border-brand-border',
  success: 'bg-status-success-soft text-status-success border-status-success-border',
  danger: 'bg-status-danger-soft text-status-danger border-status-danger-border',
  warning: 'bg-status-warning-soft text-status-warning border-status-warning-border',
  info: 'bg-status-info-soft text-status-info border-status-info-border'
};

@Component({
  selector: 'app-ui-badge',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span [class]="badgeClass()">
      @if (dot()) {
        <span class="size-1.5 rounded-full bg-current shrink-0" aria-hidden="true"></span>
      }
      <ng-content />
    </span>
  `
})
export class UiBadgeComponent {
  readonly tone = input<UiBadgeTone>('neutral');
  readonly dot = input<boolean>(false);
  readonly extraClass = input<string>('');

  readonly badgeClass = computed(() =>
    cn(
      'inline-flex items-center gap-1.5 rounded-full border px-2 py-0.5 text-[11px] font-semibold leading-tight whitespace-nowrap',
      TONE_CLASSES[this.tone()],
      this.extraClass()
    )
  );
}
