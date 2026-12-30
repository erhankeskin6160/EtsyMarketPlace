import { Injectable, signal } from '@angular/core';

export interface UiConfirmDialogOptions {
  title: string;
  message: string;
  confirmLabel?: string;
  cancelLabel?: string;
  tone?: 'danger' | 'brand';
}

interface ActiveDialogState extends UiConfirmDialogOptions {
  resolve: (confirmed: boolean) => void;
}

@Injectable({ providedIn: 'root' })
export class UiDialogService {
  readonly activeDialog = signal<ActiveDialogState | null>(null);

  confirm(options: UiConfirmDialogOptions): Promise<boolean> {
    const previous = this.activeDialog();
    if (previous) {
      previous.resolve(false);
    }

    return new Promise<boolean>(resolve => {
      this.activeDialog.set({
        ...options,
        tone: options.tone ?? 'danger',
        resolve
      });
    });
  }

  respond(confirmed: boolean): void {
    const current = this.activeDialog();
    if (!current) return;
    this.activeDialog.set(null);
    current.resolve(confirmed);
  }
}
