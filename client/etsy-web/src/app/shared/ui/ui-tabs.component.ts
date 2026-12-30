import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

export interface UiTabItem {
  id: string;
  label: string;
  icon?: string;
  count?: number | null;
}

@Component({
  selector: 'app-ui-tabs',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <nav
      class="r-tab-strip inline-flex items-center gap-1 rounded-md border border-line bg-surface-subtle p-1"
      role="tablist"
      [attr.aria-label]="ariaLabel()"
    >
      @for (tab of tabs(); track tab.id) {
        <button
          type="button"
          role="tab"
          class="inline-flex items-center gap-1.5 rounded px-3 py-1.5 text-xs font-semibold whitespace-nowrap transition-colors duration-150 cursor-pointer"
          [class.bg-surface]="activeId() === tab.id"
          [class.text-ink]="activeId() === tab.id"
          [class.shadow-ps-xs]="activeId() === tab.id"
          [class.text-ink-muted]="activeId() !== tab.id"
          [class.hover:text-ink]="activeId() !== tab.id"
          [attr.aria-selected]="activeId() === tab.id"
          (click)="activeChange.emit(tab.id)"
        >
          @if (tab.icon) {
            <i [class]="'fa-solid ' + tab.icon + ' text-[11px]'" aria-hidden="true"></i>
          }
          <span>{{ tab.label }}</span>
          @if (tab.count !== undefined && tab.count !== null) {
            <span class="rounded-full bg-surface-subtle px-1.5 py-0.5 text-[10px] tabular-nums text-ink-muted">
              {{ tab.count }}
            </span>
          }
        </button>
      }
    </nav>
  `
})
export class UiTabsComponent {
  readonly tabs = input.required<readonly UiTabItem[]>();
  readonly activeId = input.required<string>();
  readonly ariaLabel = input<string>('Navigation Tabs');
  readonly activeChange = output<string>();
}
