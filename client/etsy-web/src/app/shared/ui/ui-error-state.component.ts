import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

@Component({
  selector: 'app-ui-error-state',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div
      class="flex flex-wrap items-center justify-between gap-3 rounded-md border border-status-danger-border bg-status-danger-soft px-4 py-3 text-status-danger"
      role="alert"
    >
      <div class="flex items-start gap-2.5 min-w-0">
        <i class="fa-solid fa-circle-exclamation mt-0.5 text-sm shrink-0" aria-hidden="true"></i>
        <div class="min-w-0">
          @if (title()) {
            <div class="text-xs font-semibold">{{ title() }}</div>
          }
          <p class="text-xs opacity-90 text-pretty">{{ message() }}</p>
        </div>
      </div>
      @if (retryLabel()) {
        <button
          type="button"
          class="inline-flex items-center gap-1.5 rounded-md border border-status-danger-border bg-surface px-3 py-1.5 text-xs font-semibold text-ink hover:bg-surface-hover transition-colors duration-150 cursor-pointer shrink-0"
          (click)="retry.emit()"
        >
          <i class="fa-solid fa-rotate-right text-[11px]" aria-hidden="true"></i>
          <span>{{ retryLabel() }}</span>
        </button>
      }
    </div>
  `
})
export class UiErrorStateComponent {
  readonly title = input<string>('');
  readonly message = input.required<string>();
  readonly retryLabel = input<string>('');
  readonly retry = output<void>();
}
