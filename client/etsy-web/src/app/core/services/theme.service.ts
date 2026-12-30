import { Injectable, PLATFORM_ID, computed, effect, inject, signal } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';

export type ThemeMode = 'dark' | 'light' | 'system';
export type ResolvedTheme = 'dark' | 'light';

export interface ChartThemePalette {
  gridColor: string;
  tickColor: string;
  tooltipBg: string;
  tooltipBorder: string;
  tooltipTitle: string;
  tooltipBody: string;
  revenue: string;
  revenueFill: string;
  profit: string;
  profitFill: string;
  expense: string;
  brand: string;
  warning: string;
}

const STORAGE_KEY = 'taglero_theme_v1';

@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly platformId = inject(PLATFORM_ID);
  private readonly isBrowser = isPlatformBrowser(this.platformId);

  private readonly systemPrefersDark = signal<boolean>(this.readSystemDark());
  readonly mode = signal<ThemeMode>(this.readStoredMode());

  readonly resolvedTheme = computed<ResolvedTheme>(() => {
    const current = this.mode();
    if (current === 'system') {
      return this.systemPrefersDark() ? 'dark' : 'light';
    }
    return current;
  });

  readonly isDark = computed<boolean>(() => this.resolvedTheme() === 'dark');

  readonly chartPalette = computed<ChartThemePalette>(() => {
    if (this.resolvedTheme() === 'light') {
      return {
        gridColor: 'rgba(15, 23, 42, 0.08)',
        tickColor: '#64748b',
        tooltipBg: '#111827',
        tooltipBorder: '#374151',
        tooltipTitle: '#f9fafb',
        tooltipBody: '#e5e7eb',
        revenue: '#059669',
        revenueFill: 'rgba(5, 150, 105, 0.14)',
        profit: '#2563eb',
        profitFill: 'rgba(37, 99, 235, 0.14)',
        expense: '#dc2626',
        brand: '#ea580c',
        warning: '#d97706'
      };
    }

    return {
      gridColor: 'rgba(148, 163, 184, 0.12)',
      tickColor: '#8493ab',
      tooltipBg: '#1c2433',
      tooltipBorder: '#35435c',
      tooltipTitle: '#f3f6fb',
      tooltipBody: '#b8c4d6',
      revenue: '#10b981',
      revenueFill: 'rgba(16, 185, 129, 0.16)',
      profit: '#38bdf8',
      profitFill: 'rgba(56, 189, 248, 0.16)',
      expense: '#f43f5e',
      brand: '#f97316',
      warning: '#f59e0b'
    };
  });

  constructor() {
    this.applyToDocument(this.resolvedTheme());

    if (this.isBrowser && typeof window.matchMedia === 'function') {
      const media = window.matchMedia('(prefers-color-scheme: dark)');
      const onChange = (event: MediaQueryListEvent) => {
        this.systemPrefersDark.set(event.matches);
        this.applyToDocument(this.resolvedTheme());
      };
      if (typeof media.addEventListener === 'function') {
        media.addEventListener('change', onChange);
      }
    }

    effect(() => {
      const resolved = this.resolvedTheme();
      this.applyToDocument(resolved);
    });
  }

  setMode(nextMode: ThemeMode): void {
    this.mode.set(nextMode);
    this.applyToDocument(this.resolvedTheme());
    if (this.isBrowser) {
      try {
        localStorage.setItem(STORAGE_KEY, nextMode);
      } catch {
        // Ignore storage quota / privacy mode errors
      }
    }
  }

  toggle(): void {
    this.setMode(this.resolvedTheme() === 'dark' ? 'light' : 'dark');
  }

  cycleMode(): void {
    const order: ThemeMode[] = ['dark', 'light', 'system'];
    const idx = order.indexOf(this.mode());
    this.setMode(order[(idx + 1) % order.length]);
  }

  private readStoredMode(): ThemeMode {
    if (!this.isBrowser) return 'dark';
    try {
      const stored = localStorage.getItem(STORAGE_KEY);
      if (stored === 'dark' || stored === 'light' || stored === 'system') {
        return stored;
      }
    } catch {
      // Ignore storage access errors
    }
    return 'dark';
  }

  private readSystemDark(): boolean {
    if (!this.isBrowser || typeof window.matchMedia !== 'function') return true;
    return window.matchMedia('(prefers-color-scheme: dark)').matches;
  }

  private applyToDocument(resolved: ResolvedTheme): void {
    if (!this.isBrowser) return;
    const root = document.documentElement;
    root.classList.remove('light', 'dark');
    root.classList.add(resolved);
    root.setAttribute('data-theme', resolved);
    root.style.colorScheme = resolved;
  }
}
