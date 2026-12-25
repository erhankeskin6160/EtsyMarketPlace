export interface HttpErrorLike {
  status?: number;
  message?: string;
  error?: {
    message?: string;
    error?: string;
    detail?: string;
    title?: string;
  } | string | null;
}

export function asHttpErrorLike(err: unknown): HttpErrorLike {
  if (err && typeof err === 'object') {
    return err as HttpErrorLike;
  }
  return {};
}

export function extractHttpErrorText(err: unknown, fallback: string = ''): string {
  const e = asHttpErrorLike(err);
  if (typeof e.error === 'string' && e.error.trim()) {
    return e.error.trim();
  }
  if (e.error && typeof e.error === 'object') {
    const candidate = e.error.message || e.error.error || e.error.detail || e.error.title;
    if (typeof candidate === 'string' && candidate.trim()) {
      return candidate.trim();
    }
  }
  if (typeof e.message === 'string' && e.message.trim()) {
    return e.message.trim();
  }
  return fallback;
}
