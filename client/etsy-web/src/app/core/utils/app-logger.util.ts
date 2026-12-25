import { isDevMode } from '@angular/core';

/**
 * Centralized diagnostic logger for the Angular client.
 * Keeps browser console clean in production builds while preserving
 * warnings/errors in dev/test sessions (or when explicitly enabled via localStorage).
 */
function shouldEmitDevLog(): boolean {
  if (isDevMode()) {
    return true;
  }
  try {
    return typeof localStorage !== 'undefined' && localStorage.getItem('etsy_debug_logs') === '1';
  } catch {
    return false;
  }
}

export const appLogger = {
  warn(message: string, ...args: unknown[]): void {
    if (!shouldEmitDevLog()) return;
    console.warn(message, ...args);
  },

  error(message: string, ...args: unknown[]): void {
    if (!shouldEmitDevLog()) return;
    console.error(message, ...args);
  }
};
