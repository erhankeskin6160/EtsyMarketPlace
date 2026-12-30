import { TestBed } from '@angular/core/testing';
import { ThemeService } from './theme.service';

describe('ThemeService', () => {
  const storageKey = 'taglero_theme_v1';

  beforeEach(() => {
    localStorage.removeItem(storageKey);
    document.documentElement.classList.remove('light', 'dark');
    TestBed.configureTestingModule({});
  });

  afterEach(() => {
    localStorage.removeItem(storageKey);
    document.documentElement.classList.remove('light', 'dark');
    document.documentElement.classList.add('dark');
  });

  it('defaults to dark mode when no preference is stored', () => {
    const service = TestBed.inject(ThemeService);
    expect(service.mode()).toBe('dark');
    expect(service.resolvedTheme()).toBe('dark');
    expect(service.isDark()).toBeTrue();
  });

  it('switches between light and dark modes and persists to localStorage', () => {
    const service = TestBed.inject(ThemeService);

    service.setMode('light');
    TestBed.flushEffects();
    expect(service.resolvedTheme()).toBe('light');
    expect(service.isDark()).toBeFalse();
    expect(localStorage.getItem(storageKey)).toBe('light');
    expect(document.documentElement.classList.contains('light')).toBeTrue();
    expect(service.chartPalette().brand).toBe('#ea580c');

    service.toggle();
    TestBed.flushEffects();
    expect(service.resolvedTheme()).toBe('dark');
    expect(localStorage.getItem(storageKey)).toBe('dark');
    expect(document.documentElement.classList.contains('dark')).toBeTrue();
    expect(service.chartPalette().brand).toBe('#f97316');
  });

  it('restores previously saved theme mode on init', () => {
    localStorage.setItem(storageKey, 'light');
    const service = TestBed.inject(ThemeService);
    expect(service.mode()).toBe('light');
    expect(service.resolvedTheme()).toBe('light');
  });
});
