import { ChangeDetectorRef } from '@angular/core';
import { MonoTypeOperatorFunction, tap } from 'rxjs';

/**
 * Marks an OnPush component view dirty on every observable emission or error.
 * Because markForCheck() only flags the LView as dirty without running CD immediately,
 * synchronous state mutations performed in the downstream subscribe() next/error callback
 * are picked up on Angular's next change detection tick.
 */
export function markForCheckOnEmit<T>(cdr: ChangeDetectorRef): MonoTypeOperatorFunction<T> {
  return tap<T>({
    next: () => cdr.markForCheck(),
    error: () => cdr.markForCheck()
  });
}

/**
 * OnPush-safe wrapper around setTimeout that marks the component view dirty
 * right after the timer callback mutates state.
 */
export function scheduleOnPushTimeout(
  cdr: ChangeDetectorRef,
  fn: () => void,
  delayMs?: number
): ReturnType<typeof setTimeout> {
  return setTimeout(() => {
    fn();
    cdr.markForCheck();
  }, delayMs);
}

/**
 * OnPush-safe wrapper around setInterval that marks the component view dirty
 * on each interval tick after the callback mutates state.
 */
export function scheduleOnPushInterval(
  cdr: ChangeDetectorRef,
  fn: () => void,
  delayMs?: number
): ReturnType<typeof setInterval> {
  return setInterval(() => {
    fn();
    cdr.markForCheck();
  }, delayMs);
}
