import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

@Component({
  selector: 'app-ui-empty-state',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex flex-col items-center justify-center text-center rounded-md border border-dashed border-line-strong bg-surface-subtle/50 px-6 py-10">
      <div class="size-10 rounded-full border border-line bg-surface text-ink-muted flex items-center justify-center mb-3" aria-hidden="true">
        <i [class]="'fa-solid ' + icon() + ' text-sm'"></i>
      </div>
      <h3 class="text-sm font-semibold text-ink text-balance">{{ title() }}</h3>
      @if (description()) {
        <p class="mt-1 max-w-md text-xs text-ink-muted text-pretty">{{ description() }}</p>
      }
      @if (actionLabel()) {
        <button
          type="button"
          class="mt-4 inline-flex items-center gap-1.5 rounded-md bg-brand px-3.5 py-2 text-xs font-semibold text-brand-foreground hover:bg-brand-hover transition-colors duration-150 cursor-pointer"
          (click)="actionClick.emit()"
        >
          @if (actionIcon()) {
            <i [class]="'fa-solid ' + actionIcon()" aria-hidden="true"></i>
          }
          <span>{{ actionLabel() }}</span>
        </button>
      }
    </div>
  `
})
export class UiEmptyStateComponent {
  readonly icon = input<string>('fa-inbox');
  readonly title = input.required<string>();
  readonly description = input<string>('');
  readonly actionLabel = input<string>('');
  readonly actionIcon = input<string>('');
  readonly actionClick = output<void>();
}
