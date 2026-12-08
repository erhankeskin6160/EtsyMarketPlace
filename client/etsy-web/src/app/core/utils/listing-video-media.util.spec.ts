import {
  ETSY_VIDEO_MAX_BYTES,
  ETSY_VIDEO_MAX_SECONDS,
  ETSY_VIDEO_MIN_SECONDS,
  clampTrimRange,
  evaluateVideoMetadata,
  formatVideoBytes,
  formatVideoDuration,
  validateListingVideoFile
} from './listing-video-media.util';

describe('listing-video-media.util', () => {
  describe('validateListingVideoFile', () => {
    it('accepts .mp4, .mov, .webm and .m4v files within 100 MB limit', () => {
      expect(validateListingVideoFile({ name: 'demo.mp4', size: 1024 })).toEqual({ valid: true });
      expect(validateListingVideoFile({ name: 'SHOWCASE.MOV', size: ETSY_VIDEO_MAX_BYTES })).toEqual({ valid: true });
      expect(validateListingVideoFile({ name: 'clip.webm', size: 5_000_000 })).toEqual({ valid: true });
      expect(validateListingVideoFile({ name: 'product.m4v', size: 2_500_000 })).toEqual({ valid: true });
    });

    it('rejects empty files, files over 100 MB, and unsupported formats', () => {
      expect(validateListingVideoFile({ name: 'empty.mp4', size: 0 })).toEqual({
        valid: false,
        errorCode: 'empty'
      });
      expect(validateListingVideoFile({ name: 'huge.mp4', size: ETSY_VIDEO_MAX_BYTES + 1 })).toEqual({
        valid: false,
        errorCode: 'tooLarge'
      });
      expect(validateListingVideoFile({ name: 'movie.avi', size: 2048 })).toEqual({
        valid: false,
        errorCode: 'unsupportedFormat'
      });
      expect(validateListingVideoFile({ name: 'archive.zip', size: 2048 })).toEqual({
        valid: false,
        errorCode: 'unsupportedFormat'
      });
    });
  });

  describe('evaluateVideoMetadata', () => {
    it('classifies duration against Etsy 3-15s bounds and flags <720px resolution', () => {
      expect(evaluateVideoMetadata(2.4, 1080, 1080)).toEqual({
        durationStatus: 'tooShort',
        lowResolutionWarning: false
      });
      expect(evaluateVideoMetadata(ETSY_VIDEO_MIN_SECONDS, 1080, 1920)).toEqual({
        durationStatus: 'ok',
        lowResolutionWarning: false
      });
      expect(evaluateVideoMetadata(ETSY_VIDEO_MAX_SECONDS, 720, 720)).toEqual({
        durationStatus: 'ok',
        lowResolutionWarning: false
      });
      expect(evaluateVideoMetadata(18.5, 1920, 1080)).toEqual({
        durationStatus: 'tooLong',
        lowResolutionWarning: false
      });
      expect(evaluateVideoMetadata(8.0, 480, 640)).toEqual({
        durationStatus: 'ok',
        lowResolutionWarning: true
      });
      expect(evaluateVideoMetadata(null, null, null)).toEqual({
        durationStatus: 'unknown',
        lowResolutionWarning: false
      });
    });
  });

  describe('clampTrimRange', () => {
    it('keeps trim span inside 3-15s and total duration bounds', () => {
      expect(clampTrimRange(0, 25, 22.4)).toEqual({
        startSec: 0,
        endSec: 15,
        spanSec: 15
      });

      expect(clampTrimRange(18, 22, 20)).toEqual({
        startSec: 17,
        endSec: 20,
        spanSec: 3
      });

      expect(clampTrimRange(-3, 8, 12)).toEqual({
        startSec: 0,
        endSec: 8,
        spanSec: 8
      });

      expect(clampTrimRange(0, 5, 2.2)).toEqual({
        startSec: 0,
        endSec: 2.2,
        spanSec: 2.2
      });
    });
  });

  describe('formatting helpers', () => {
    it('formats bytes and durations cleanly', () => {
      expect(formatVideoBytes(0)).toBe('0 KB');
      expect(formatVideoBytes(512_000)).toBe('500 KB');
      expect(formatVideoBytes(8.5 * 1024 * 1024)).toBe('8.5 MB');
      expect(formatVideoDuration(12.34)).toBe('12.3s');
      expect(formatVideoDuration(null)).toBe('--');
    });
  });
});
