import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

@Component({
  selector: 'app-ui-skeleton',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="animate-pulse space-y-3" role="status" aria-busy="true">
      @switch (variant()) {
        @case ('kpi') {
          <div class="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
            @for (idx of items(); track idx) {
              <div class="rounded-md border border-line bg-surface p-4 space-y-3">
                <div class="flex items-center justify-between gap-2">
                  <div class="h-3 w-24 rounded bg-surface-subtle"></div>
                  <div class="h-4 w-10 rounded bg-surface-subtle"></div>
                </div>
                <div class="h-7 w-32 rounded bg-surface-subtle"></div>
                <div class="h-3 w-40 rounded bg-surface-subtle"></div>
              </div>
            }
          </div>
        }
        @case ('table') {
          <div class="rounded-md border border-line bg-surface overflow-hidden">
            <div class="h-10 bg-surface-subtle border-b border-line"></div>
            @for (idx of items(); track idx) {
              <div class="flex items-center gap-4 px-4 py-3 border-b border-line last:border-b-0">
                <div class="h-3.5 w-20 rounded bg-surface-subtle"></div>
                <div class="h-3.5 flex-1 rounded bg-surface-subtle"></div>
                <div class="h-3.5 w-16 rounded bg-surface-subtle"></div>
                <div class="h-3.5 w-20 rounded bg-surface-subtle"></div>
              </div>
            }
          </div>
        }
        @default {
          @for (idx of items(); track idx) {
            <div class="rounded-md border border-line bg-surface p-4 space-y-2.5">
              <div class="h-4 w-1/3 rounded bg-surface-subtle"></div>
              <div class="h-3 w-2/3 rounded bg-surface-subtle"></div>
              <div class="h-3 w-1/2 rounded bg-surface-subtle"></div>
            </div>
          }
        }
      }
    </div>
  `
})
export class UiSkeletonComponent {
  readonly variant = input<'card' | 'kpi' | 'table'>('card');
  readonly count = input<number>(3);

  readonly items = computed(() => Array.from({ length: Math.max(1, this.count()) }, (_, i) => i));
}
