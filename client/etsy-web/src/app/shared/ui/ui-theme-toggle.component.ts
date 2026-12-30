import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { ThemeService } from '../../core/services/theme.service';

@Component({
  selector: 'app-ui-theme-toggle',
  standalone: true,
  imports: [TranslocoDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ng-container *transloco="let t">
      <button
        type="button"
        class="inline-flex items-center justify-center gap-1.5 rounded-md border border-line bg-surface-subtle text-ink-secondary hover:bg-surface-hover hover:text-ink hover:border-line-strong transition-colors duration-150 cursor-pointer"
        [class.size-8]="compact()"
        [class.px-2.5]="!compact()"
        [class.py-1.5]="!compact()"
        [class.text-xs]="!compact()"
        [class.font-medium]="!compact()"
        (click)="themeService.toggle()"
        [title]="themeService.isDark() ? t('theme.switchToLight') : t('theme.switchToDark')"
        [attr.aria-label]="themeService.isDark() ? t('theme.switchToLight') : t('theme.switchToDark')"
        [attr.aria-pressed]="themeService.isDark()"
      >
        @if (themeService.isDark()) {
          <i class="fa-solid fa-sun text-status-warning text-xs" aria-hidden="true"></i>
          @if (!compact()) {
            <span>{{ t('theme.light') }}</span>
          }
        } @else {
          <i class="fa-solid fa-moon text-ink-secondary text-xs" aria-hidden="true"></i>
          @if (!compact()) {
            <span>{{ t('theme.dark') }}</span>
          }
        }
      </button>
    </ng-container>
  `
})
export class UiThemeToggleComponent {
  readonly themeService = inject(ThemeService);
  readonly compact = input<boolean>(true);
}
