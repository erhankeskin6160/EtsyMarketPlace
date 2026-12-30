import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { cn } from './cn.util';

@Component({
  selector: 'app-ui-card',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section [class]="cardClass()">
      @if (title() || subtitle()) {
        <header class="flex flex-wrap items-start justify-between gap-2 pb-3 mb-3 border-b border-line">
          <div class="min-w-0">
            @if (title()) {
              <h3 class="text-sm font-semibold text-ink text-balance">{{ title() }}</h3>
            }
            @if (subtitle()) {
              <p class="mt-0.5 text-xs text-ink-muted text-pretty">{{ subtitle() }}</p>
            }
          </div>
          <ng-content select="[card-actions]" />
        </header>
      }
      <ng-content />
    </section>
  `
})
export class UiCardComponent {
  readonly title = input<string>('');
  readonly subtitle = input<string>('');
  readonly padding = input<'none' | 'sm' | 'md' | 'lg'>('md');
  readonly interactive = input<boolean>(false);
  readonly extraClass = input<string>('');

  readonly cardClass = computed(() => {
    const padMap = {
      none: 'p-0',
      sm: 'p-3',
      md: 'p-4 sm:p-5',
      lg: 'p-5 sm:p-6'
    };
    return cn(
      'rounded-md border border-line bg-surface text-ink shadow-ps-xs',
      padMap[this.padding()],
      this.interactive() && 'transition-colors duration-150 hover:border-line-strong cursor-pointer',
      this.extraClass()
    );
  });
}
