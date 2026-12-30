import { ChangeDetectionStrategy, Component, HostListener, inject } from '@angular/core';
import { TRANSLOCO_TRANSPILER, TranslocoService } from '@jsverse/transloco';
import { UiDialogService } from './ui-dialog.service';

@Component({
  selector: 'app-ui-confirm-dialog',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (dialogService.activeDialog(); as dlg) {
      <div
        class="fixed inset-0 z-modal-backdrop flex items-center justify-center p-4"
        style="background: var(--bg-backdrop);"
        (click)="dialogService.respond(false)"
      >
        <div
          role="alertdialog"
          aria-modal="true"
          aria-labelledby="ui-confirm-title"
          aria-describedby="ui-confirm-desc"
          class="w-full max-w-md rounded-lg border border-line-strong bg-surface-elevated p-5 shadow-ps-lg"
          (click)="$event.stopPropagation()"
        >
          <div class="flex items-start gap-3">
            <div
              class="size-9 rounded-md flex items-center justify-center shrink-0"
              [class.bg-status-danger-soft]="dlg.tone === 'danger'"
              [class.text-status-danger]="dlg.tone === 'danger'"
              [class.bg-brand-soft]="dlg.tone !== 'danger'"
              [class.text-brand]="dlg.tone !== 'danger'"
              aria-hidden="true"
            >
              <i [class]="dlg.tone === 'danger' ? 'fa-solid fa-triangle-exclamation' : 'fa-solid fa-circle-question'"></i>
            </div>
            <div class="min-w-0">
              <h2 id="ui-confirm-title" class="text-sm font-bold text-ink text-balance">{{ dlg.title }}</h2>
              <p id="ui-confirm-desc" class="mt-1.5 text-xs text-ink-secondary leading-relaxed text-pretty">{{ dlg.message }}</p>
            </div>
          </div>

          <div class="mt-5 flex items-center justify-end gap-2">
            <button
              type="button"
              class="btn btn-secondary btn-sm"
              (click)="dialogService.respond(false)"
            >
              {{ dlg.cancelLabel || label('common.cancel', 'Cancel') }}
            </button>
            <button
              type="button"
              class="btn btn-sm"
              [class.btn-danger]="dlg.tone === 'danger'"
              [class.btn-primary]="dlg.tone !== 'danger'"
              (click)="dialogService.respond(true)"
            >
              {{ dlg.confirmLabel || label('common.confirm', 'Confirm') }}
            </button>
          </div>
        </div>
      </div>
    }
  `
})
export class UiConfirmDialogComponent {
  readonly dialogService = inject(UiDialogService);
  private readonly transloco = inject(TRANSLOCO_TRANSPILER, { optional: true })
    ? inject(TranslocoService)
    : null;

  label(key: string, fallback: string): string {
    const value = this.transloco?.translate(key);
    return value && value !== key ? value : fallback;
  }

  @HostListener('document:keydown.escape')
  onEscape(): void {
    if (this.dialogService.activeDialog()) {
      this.dialogService.respond(false);
    }
  }
}
