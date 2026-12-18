export const ETSY_VIDEO_MAX_BYTES = 100 * 1024 * 1024;
export const ETSY_VIDEO_MIN_SECONDS = 3;
export const ETSY_VIDEO_MAX_SECONDS = 15;
export const ETSY_VIDEO_MIN_RECOMMENDED_PX = 720;
export const ETSY_VIDEO_ALLOWED_EXTENSIONS = ['.mp4', '.mov', '.webm', '.m4v'] as const;

export type VideoFileValidationErrorCode = 'empty' | 'tooLarge' | 'unsupportedFormat';
export type VideoDurationStatus = 'ok' | 'tooShort' | 'tooLong' | 'unknown';

export interface StagedListingVideo {
  file: File | Blob;
  fileName: string;
  sizeBytes: number;
  durationSec: number | null;
  width: number | null;
  height: number | null;
  mimeType: string;
  isTrimmed: boolean;
  trimRange?: { startSec: number; endSec: number };
}

export interface VideoMetadataAssessment {
  durationStatus: VideoDurationStatus;
  lowResolutionWarning: boolean;
}

export interface VideoTrimRange {
  startSec: number;
  endSec: number;
  spanSec: number;
}

export interface BrowserTrimResult {
  blob: Blob;
  fileName: string;
  durationSec: number;
  width: number;
  height: number;
  mimeType: string;
}

function round1(value: number): number {
  return Math.round(value * 10) / 10;
}

export function validateListingVideoFile(file: { name: string; size: number; type?: string }): {
  valid: boolean;
  errorCode?: VideoFileValidationErrorCode;
} {
  if (!file || !Number.isFinite(file.size) || file.size <= 0) {
    return { valid: false, errorCode: 'empty' };
  }
  if (file.size > ETSY_VIDEO_MAX_BYTES) {
    return { valid: false, errorCode: 'tooLarge' };
  }
  const cleanName = (file.name || '').trim().toLowerCase();
  const hasAllowedExt = ETSY_VIDEO_ALLOWED_EXTENSIONS.some(ext => cleanName.endsWith(ext));
  if (!hasAllowedExt) {
    return { valid: false, errorCode: 'unsupportedFormat' };
  }
  return { valid: true };
}

export function evaluateVideoMetadata(
  durationSec: number | null,
  width: number | null,
  height: number | null
): VideoMetadataAssessment {
  let durationStatus: VideoDurationStatus = 'unknown';
  if (durationSec !== null && Number.isFinite(durationSec) && durationSec > 0) {
    if (durationSec < ETSY_VIDEO_MIN_SECONDS) {
      durationStatus = 'tooShort';
    } else if (durationSec > ETSY_VIDEO_MAX_SECONDS) {
      durationStatus = 'tooLong';
    } else {
      durationStatus = 'ok';
    }
  }

  const maxDim =
    width !== null && height !== null && Number.isFinite(width) && Number.isFinite(height)
      ? Math.max(width, height)
      : 0;
  const lowResolutionWarning = maxDim > 0 && maxDim < ETSY_VIDEO_MIN_RECOMMENDED_PX;

  return { durationStatus, lowResolutionWarning };
}

export function clampTrimRange(
  startSec: number,
  endSec: number,
  totalDurationSec: number
): VideoTrimRange {
  if (!Number.isFinite(totalDurationSec) || totalDurationSec <= 0) {
    return { startSec: 0, endSec: 0, spanSec: 0 };
  }

  const safeTotal = round1(totalDurationSec);
  if (safeTotal <= ETSY_VIDEO_MIN_SECONDS) {
    return { startSec: 0, endSec: safeTotal, spanSec: safeTotal };
  }

  const maxAllowedSpan = Math.min(ETSY_VIDEO_MAX_SECONDS, safeTotal);
  let start = Number.isFinite(startSec) ? Math.max(0, startSec) : 0;
  if (start > safeTotal - ETSY_VIDEO_MIN_SECONDS) {
    start = safeTotal - ETSY_VIDEO_MIN_SECONDS;
  }

  let end = Number.isFinite(endSec) ? Math.min(safeTotal, endSec) : Math.min(safeTotal, start + maxAllowedSpan);
  if (end - start < ETSY_VIDEO_MIN_SECONDS) {
    end = Math.min(safeTotal, start + ETSY_VIDEO_MIN_SECONDS);
    start = Math.max(0, end - ETSY_VIDEO_MIN_SECONDS);
  }
  if (end - start > ETSY_VIDEO_MAX_SECONDS) {
    end = Math.min(safeTotal, start + ETSY_VIDEO_MAX_SECONDS);
  }

  const cleanStart = round1(start);
  const cleanEnd = round1(end);
  return {
    startSec: cleanStart,
    endSec: cleanEnd,
    spanSec: round1(Math.max(0, cleanEnd - cleanStart))
  };
}

export function formatVideoBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return '0 KB';
  if (bytes < 1024 * 1024) {
    return `${Math.max(1, Math.round(bytes / 1024))} KB`;
  }
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

export function formatVideoDuration(sec: number | null): string {
  if (sec === null || !Number.isFinite(sec) || sec <= 0) return '--';
  return `${sec.toFixed(1)}s`;
}

export function probeVideoMetadata(
  blob: Blob,
  timeoutMs = 6000
): Promise<{ durationSec: number | null; width: number | null; height: number | null }> {
  return new Promise(resolve => {
    if (typeof document === 'undefined' || typeof URL === 'undefined' || typeof URL.createObjectURL !== 'function') {
      resolve({ durationSec: null, width: null, height: null });
      return;
    }

    const objectUrl = URL.createObjectURL(blob);
    const video = document.createElement('video');
    video.preload = 'metadata';
    video.muted = true;
    video.playsInline = true;

    let settled = false;
    let timer: ReturnType<typeof setTimeout> | null = null;

    const cleanup = () => {
      if (timer !== null) {
        clearTimeout(timer);
        timer = null;
      }
      video.onloadedmetadata = null;
      video.onerror = null;
      video.removeAttribute('src');
      video.load();
      URL.revokeObjectURL(objectUrl);
    };

    const finish = (res: { durationSec: number | null; width: number | null; height: number | null }) => {
      if (settled) return;
      settled = true;
      cleanup();
      resolve(res);
    };

    timer = setTimeout(() => {
      finish({ durationSec: null, width: null, height: null });
    }, timeoutMs);

    video.onloadedmetadata = () => {
      const dur = Number.isFinite(video.duration) && video.duration > 0 ? round1(video.duration) : null;
      const width = video.videoWidth > 0 ? video.videoWidth : null;
      const height = video.videoHeight > 0 ? video.videoHeight : null;
      finish({ durationSec: dur, width, height });
    };

    video.onerror = () => {
      finish({ durationSec: null, width: null, height: null });
    };

    video.src = objectUrl;
  });
}

function selectRecorderMimeType(): { mimeType: string; ext: 'mp4' | 'webm' } | null {
  if (typeof MediaRecorder === 'undefined') return null;
  if (typeof MediaRecorder.isTypeSupported !== 'function') {
    return { mimeType: 'video/webm', ext: 'webm' };
  }
  if (MediaRecorder.isTypeSupported('video/mp4')) {
    return { mimeType: 'video/mp4', ext: 'mp4' };
  }
  if (MediaRecorder.isTypeSupported('video/webm;codecs=vp9')) {
    return { mimeType: 'video/webm;codecs=vp9', ext: 'webm' };
  }
  if (MediaRecorder.isTypeSupported('video/webm')) {
    return { mimeType: 'video/webm', ext: 'webm' };
  }
  return null;
}

export async function trimVideoSegmentInBrowser(
  sourceBlob: Blob,
  startSec: number,
  endSec: number,
  onProgress?: (pct: number) => void,
  signal?: AbortSignal,
  originalFileName = 'listing-video.mp4'
): Promise<BrowserTrimResult> {
  if (typeof document === 'undefined' || typeof MediaRecorder === 'undefined') {
    throw new Error('MEDIA_RECORDER_UNSUPPORTED');
  }
  const canvasTest = document.createElement('canvas');
  if (typeof canvasTest.captureStream !== 'function') {
    throw new Error('MEDIA_RECORDER_UNSUPPORTED');
  }
  const codec = selectRecorderMimeType();
  if (!codec) {
    throw new Error('MEDIA_RECORDER_UNSUPPORTED');
  }
  if (signal?.aborted) {
    throw new Error('TRIM_ABORTED');
  }

  const objectUrl = URL.createObjectURL(sourceBlob);
  const video = document.createElement('video');
  video.muted = true;
  video.playsInline = true;
  video.preload = 'auto';
  video.src = objectUrl;

  let stream: MediaStream | null = null;
  let rafId = 0;

  try {
    await new Promise<void>((resolve, reject) => {
      const onAbort = () => reject(new Error('TRIM_ABORTED'));
      signal?.addEventListener('abort', onAbort, { once: true });
      video.onloadedmetadata = () => {
        signal?.removeEventListener('abort', onAbort);
        resolve();
      };
      video.onerror = () => {
        signal?.removeEventListener('abort', onAbort);
        reject(new Error('VIDEO_DECODE_ERROR'));
      };
    });

    const total = Number.isFinite(video.duration) && video.duration > 0 ? video.duration : endSec;
    const clamped = clampTrimRange(startSec, endSec, total);
    const targetSpan = Math.max(0.5, clamped.endSec - clamped.startSec);

    const srcW = Math.max(2, video.videoWidth || 1080);
    const srcH = Math.max(2, video.videoHeight || 1080);
    const scale = Math.min(1, 1080 / Math.max(srcW, srcH));
    const outW = Math.max(2, Math.round((srcW * scale) / 2) * 2);
    const outH = Math.max(2, Math.round((srcH * scale) / 2) * 2);

    const canvas = document.createElement('canvas');
    canvas.width = outW;
    canvas.height = outH;
    const ctx = canvas.getContext('2d');
    if (!ctx) {
      throw new Error('CANVAS_CONTEXT_UNAVAILABLE');
    }

    await new Promise<void>((resolve, reject) => {
      const onSeeked = () => resolve();
      const onAbort = () => reject(new Error('TRIM_ABORTED'));
      signal?.addEventListener('abort', onAbort, { once: true });
      video.addEventListener('seeked', onSeeked, { once: true });
      video.currentTime = clamped.startSec;
    });

    ctx.drawImage(video, 0, 0, outW, outH);
    stream = canvas.captureStream(30);
    const recorder = new MediaRecorder(stream, {
      mimeType: codec.mimeType,
      videoBitsPerSecond: 3_500_000
    });

    const chunks: BlobPart[] = [];
    recorder.ondataavailable = ev => {
      if (ev.data && ev.data.size > 0) {
        chunks.push(ev.data);
      }
    };

    const recordedPromise = new Promise<Blob>((resolve, reject) => {
      recorder.onstop = () => {
        if (signal?.aborted) {
          reject(new Error('TRIM_ABORTED'));
          return;
        }
        resolve(new Blob(chunks, { type: codec.mimeType }));
      };
      recorder.onerror = () => reject(new Error('MEDIA_RECORDER_ERROR'));
    });

    const stopRecording = () => {
      if (rafId) {
        cancelAnimationFrame(rafId);
        rafId = 0;
      }
      video.pause();
      if (recorder.state !== 'inactive') {
        recorder.stop();
      }
    };

    const onAbortDuringPlay = () => stopRecording();
    signal?.addEventListener('abort', onAbortDuringPlay, { once: true });

    recorder.start(200);
    onProgress?.(2);

    const playPromise = video.play();
    if (playPromise && typeof playPromise.catch === 'function') {
      await playPromise;
    }

    const drawTick = () => {
      if (signal?.aborted) {
        stopRecording();
        return;
      }
      ctx.drawImage(video, 0, 0, outW, outH);
      const elapsed = Math.max(0, video.currentTime - clamped.startSec);
      const pct = Math.min(99, Math.max(2, Math.round((elapsed / targetSpan) * 100)));
      onProgress?.(pct);

      if (video.currentTime >= clamped.endSec || video.ended) {
        onProgress?.(100);
        stopRecording();
        return;
      }
      rafId = requestAnimationFrame(drawTick);
    };

    rafId = requestAnimationFrame(drawTick);
    const outBlob = await recordedPromise;
    signal?.removeEventListener('abort', onAbortDuringPlay);

    const baseName = originalFileName.replace(/\.[^/.]+$/, '') || 'listing-video';
    return {
      blob: outBlob,
      fileName: `${baseName}-trimmed.${codec.ext}`,
      durationSec: round1(targetSpan),
      width: outW,
      height: outH,
      mimeType: codec.mimeType
    };
  } finally {
    if (rafId) {
      cancelAnimationFrame(rafId);
    }
    video.pause();
    video.removeAttribute('src');
    video.load();
    stream?.getTracks().forEach(track => track.stop());
    URL.revokeObjectURL(objectUrl);
  }
}
