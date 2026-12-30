import { ChangeDetectionStrategy, Component, input } from '@angular/core';

@Component({
  selector: 'app-ui-page-header',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="flex flex-wrap items-start justify-between gap-3 pb-4 border-b border-line">
      <div class="flex items-start gap-3 min-w-0">
        @if (icon()) {
          <div
            class="size-9 rounded-md border border-line bg-surface-subtle text-brand flex items-center justify-center shrink-0 mt-0.5"
            aria-hidden="true"
          >
            <i [class]="'fa-solid ' + icon() + ' text-sm'"></i>
          </div>
        }
        <div class="min-w-0">
          <div class="flex flex-wrap items-center gap-2">
            <h1 class="text-lg sm:text-xl font-bold text-ink leading-tight text-balance">{{ title() }}</h1>
            <ng-content select="[header-badges]" />
          </div>
          @if (subtitle()) {
            <p class="mt-0.5 text-xs sm:text-sm text-ink-muted text-pretty">{{ subtitle() }}</p>
          }
        </div>
      </div>
      <div class="flex flex-wrap items-center gap-2 shrink-0">
        <ng-content select="[header-actions]" />
      </div>
    </header>
  `
})
export class UiPageHeaderComponent {
  readonly title = input.required<string>();
  readonly subtitle = input<string>('');
  readonly icon = input<string>('');
}
