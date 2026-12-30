import { ErrorHandler, Injectable } from '@angular/core';
import { NavigationError } from '@angular/router';
import { appLogger } from '../utils/app-logger.util';

const CHUNK_RELOAD_STORAGE_KEY = 'etsy_chunk_reload_at';
const CHUNK_RELOAD_COOLDOWN_MS = 15_000;

const CHUNK_ERROR_PATTERNS = [
  'failed to fetch dynamically imported module',
  'error loading dynamically imported module',
  'importing a module script failed',
  'loading chunk',
  'chunkloaderror'
];

function extractErrorText(error: unknown): string {
  if (!error) {
    return '';
  }
  if (typeof error === 'string') {
    return error;
  }
  if (error instanceof Error) {
    return `${error.name}: ${error.message}`;
  }
  if (typeof error === 'object') {
    const maybe = error as { message?: unknown; rejection?: unknown; error?: unknown };
    const parts: string[] = [];
    if (typeof maybe.message === 'string') {
      parts.push(maybe.message);
    }
    if (maybe.rejection) {
      parts.push(extractErrorText(maybe.rejection));
    }
    if (maybe.error) {
      parts.push(extractErrorText(maybe.error));
    }
    return parts.join(' ');
  }
  return '';
}

export function isChunkLoadError(error: unknown): boolean {
  const text = extractErrorText(error).toLowerCase();
  if (!text) {
    return false;
  }
  return CHUNK_ERROR_PATTERNS.some(pattern => text.includes(pattern));
}

/**
 * Yeni bir VDS dağıtımı sonrası eski tarayıcı sekmesinde kalan stale chunk hatasını
 * sonsuz yenileme döngüsüne girmeden (15 sn cooldown) güncel index.html ile kurtarır.
 */
export function recoverFromChunkLoadError(targetUrl?: string): boolean {
  if (typeof window === 'undefined') {
    return false;
  }

  const now = Date.now();
  try {
    const lastReloadRaw = window.sessionStorage.getItem(CHUNK_RELOAD_STORAGE_KEY);
    if (lastReloadRaw) {
      const lastReloadAt = Number(lastReloadRaw);
      if (Number.isFinite(lastReloadAt) && now - lastReloadAt < CHUNK_RELOAD_COOLDOWN_MS) {
        return false;
      }
    }
    window.sessionStorage.setItem(CHUNK_RELOAD_STORAGE_KEY, String(now));
  } catch {
    // sessionStorage erişimi engelliyse güvenli varsayılan olarak döngüye girmemek için yenileme yapma
    return false;
  }

  if (targetUrl && targetUrl.startsWith('/')) {
    window.location.assign(targetUrl);
  } else {
    window.location.reload();
  }
  return true;
}

export function handleRouterChunkError(error: NavigationError): void {
  if (isChunkLoadError(error.error)) {
    recoverFromChunkLoadError(error.url);
  }
}

@Injectable()
export class GlobalChunkErrorHandler implements ErrorHandler {
  handleError(error: unknown): void {
    if (isChunkLoadError(error)) {
      if (recoverFromChunkLoadError()) {
        return;
      }
    }
    appLogger.error('Unhandled Angular error:', error);
  }
}
