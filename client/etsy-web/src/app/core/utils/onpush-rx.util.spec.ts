import { ChangeDetectorRef } from '@angular/core';
import { fakeAsync, tick } from '@angular/core/testing';
import { Subject, throwError } from 'rxjs';
import {
  markForCheckOnEmit,
  scheduleOnPushInterval,
  scheduleOnPushTimeout
} from './onpush-rx.util';

describe('onpush-rx.util', () => {
  it('calls cdr.markForCheck() on every next emission', () => {
    const cdr = jasmine.createSpyObj<ChangeDetectorRef>('ChangeDetectorRef', ['markForCheck']);
    const subject = new Subject<number>();
    const received: number[] = [];

    subject.pipe(markForCheckOnEmit(cdr)).subscribe(v => received.push(v));
    subject.next(1);
    subject.next(2);

    expect(received).toEqual([1, 2]);
    expect(cdr.markForCheck).toHaveBeenCalledTimes(2);
  });

  it('calls cdr.markForCheck() when the stream errors', () => {
    const cdr = jasmine.createSpyObj<ChangeDetectorRef>('ChangeDetectorRef', ['markForCheck']);
    let caught = false;

    throwError(() => new Error('fail'))
      .pipe(markForCheckOnEmit(cdr))
      .subscribe({ error: () => { caught = true; } });

    expect(caught).toBeTrue();
    expect(cdr.markForCheck).toHaveBeenCalledTimes(1);
  });

  it('marks view dirty after scheduleOnPushTimeout runs', fakeAsync(() => {
    const cdr = jasmine.createSpyObj<ChangeDetectorRef>('ChangeDetectorRef', ['markForCheck']);
    let ran = false;

    scheduleOnPushTimeout(cdr, () => { ran = true; }, 100);
    expect(ran).toBeFalse();
    tick(100);

    expect(ran).toBeTrue();
    expect(cdr.markForCheck).toHaveBeenCalledTimes(1);
  }));

  it('marks view dirty on every scheduleOnPushInterval tick', fakeAsync(() => {
    const cdr = jasmine.createSpyObj<ChangeDetectorRef>('ChangeDetectorRef', ['markForCheck']);
    let count = 0;

    const handle = scheduleOnPushInterval(cdr, () => { count++; }, 50);
    tick(150);
    clearInterval(handle);

    expect(count).toBe(3);
    expect(cdr.markForCheck).toHaveBeenCalledTimes(3);
  }));
});
