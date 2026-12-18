import { Injectable } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideTransloco, Translation, TranslocoLoader, TranslocoService } from '@jsverse/transloco';
import { Observable, of } from 'rxjs';
import { StagedListingVideo } from '../../../core/utils/listing-video-media.util';
import { ListingVideoUploaderComponent } from './listing-video-uploader.component';

const TRANSLATIONS: Record<string, Translation> = {
  tr: {
    videoUploader: {
      badgeLabel: 'VİDEO',
      readingMeta: 'Okunuyor...',
      addTitle: 'Video Ekle',
      dropSubtitle: 'Sürükle-bırak veya seç',
      specShort: 'MP4/MOV · 3–15s · ≤100MB',
      mutedRuleBadge: 'Etsy videoyu sessiz oynatır',
      previewTooltip: 'Önizle',
      trimTooltip: 'Kırp',
      replaceTooltip: 'Değiştir',
      removeTooltip: 'Kaldır',
      trimQuickCta: '3–15s Kırp',
      lowResWarning: 'Düşük çözünürlük',
      modalTitle: 'Ürün Videosu Önizleme',
      closeModalBtn: 'Kapat',
      resUnknown: 'Bilinmiyor',
      lowResShort: 'Düşük',
      durationOkBadge: 'Etsy 3–15s Uygun',
      durationTooLongBadge: '15 sn üzeri',
      durationTooShortBadge: '3 sn altı',
      durationUnknownBadge: 'Bilinmiyor',
      trimmerTitle: '3–15 sn Kırpıcı',
      trimmerDesc: 'Başlangıç ve bitişi seçin',
      trimStartLabel: 'Başlangıç',
      trimEndLabel: 'Bitiş',
      trimmingProgress: '%{{pct}}',
      cancelTrimBtn: 'İptal',
      playSelectionBtn: 'Oynat',
      trimmingBtn: 'Kırpılıyor',
      trimApplyBtn: 'Uygula',
      tooShortNotice: '3 saniyeden kısa',
      keepCloseBtn: 'Kapat',
      errTooLarge: '100 MB sınırı aşıldı',
      errEmpty: 'Dosya boş',
      errFormat: 'Geçersiz format'
    }
  },
  en: {
    videoUploader: {
      badgeLabel: 'VIDEO',
      readingMeta: 'Reading...',
      addTitle: 'Add Video',
      dropSubtitle: 'Drag & drop or pick',
      specShort: 'MP4/MOV · 3–15s · ≤100MB',
      mutedRuleBadge: 'Etsy plays videos muted',
      previewTooltip: 'Preview',
      trimTooltip: 'Trim',
      replaceTooltip: 'Replace',
      removeTooltip: 'Remove',
      trimQuickCta: 'Trim 3–15s',
      lowResWarning: 'Low resolution',
      modalTitle: 'Product Video Preview',
      closeModalBtn: 'Close',
      resUnknown: 'Unknown',
      lowResShort: 'Low res',
      durationOkBadge: 'Etsy 3–15s Compliant',
      durationTooLongBadge: 'Over 15s',
      durationTooShortBadge: 'Under 3s',
      durationUnknownBadge: 'Unknown',
      trimmerTitle: '3–15s Trimmer',
      trimmerDesc: 'Pick start and end',
      trimStartLabel: 'Start',
      trimEndLabel: 'End',
      trimmingProgress: '{{pct}}%',
      cancelTrimBtn: 'Cancel',
      playSelectionBtn: 'Play',
      trimmingBtn: 'Trimming',
      trimApplyBtn: 'Apply',
      tooShortNotice: 'Under 3s',
      keepCloseBtn: 'Close',
      errTooLarge: '100 MB limit exceeded',
      errEmpty: 'File is empty',
      errFormat: 'Invalid format'
    }
  }
};

@Injectable()
class VideoSpecTranslocoLoader implements TranslocoLoader {
  getTranslation(lang: string): Observable<Translation> {
    const clean = lang.replace(/^listings\//, '').split('/')[0] || 'en';
    if (lang.startsWith('listings/')) {
      return of(TRANSLATIONS[clean] || TRANSLATIONS['en']);
    }
    return of({ listings: TRANSLATIONS[clean] || TRANSLATIONS['en'] });
  }
}

describe('ListingVideoUploaderComponent', () => {
  let fixture: ComponentFixture<ListingVideoUploaderComponent>;
  let component: ListingVideoUploaderComponent;
  let transloco: TranslocoService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ListingVideoUploaderComponent],
      providers: [
        provideTransloco({
          config: {
            availableLangs: ['tr', 'en'],
            defaultLang: 'tr',
            reRenderOnLangChange: true,
            missingHandler: { logMissingKey: false }
          },
          loader: VideoSpecTranslocoLoader
        })
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(ListingVideoUploaderComponent);
    component = fixture.componentInstance;
    transloco = TestBed.inject(TranslocoService);
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture?.destroy();
  });

  it('renders empty square video tile in both TR and EN', () => {
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('Video Ekle');
    expect(el.textContent).toContain('0/1');

    transloco.setActiveLang('en');
    fixture.detectChanges();
    expect(el.textContent).toContain('Add Video');
    expect(el.textContent).toContain('MP4/MOV · 3–15s · ≤100MB');
  });

  it('displays filled video tile with duration pill and 3-15s amber warning CTA for >15s clips', () => {
    const mockFile = new Blob(['video-bytes'], { type: 'video/mp4' });
    const staged: StagedListingVideo = {
      file: mockFile,
      fileName: 'long-showcase.mp4',
      sizeBytes: 5_200_000,
      durationSec: 22.4,
      width: 1080,
      height: 1080,
      mimeType: 'video/mp4',
      isTrimmed: false
    };

    fixture.componentRef.setInput('video', staged);
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.filled-video-tile.status-warn')).toBeTruthy();
    expect(el.textContent).toContain('22.4s');
    expect(el.textContent).toContain('3–15s Kırp');
    expect(el.querySelectorAll('.btn-v-action').length).toBe(4);
  });

  it('emits localized validationError and does not emit videoChange for unsupported or oversized files', async () => {
    const errorSpy = jasmine.createSpy('validationError');
    const changeSpy = jasmine.createSpy('videoChange');
    component.validationError.subscribe(errorSpy);
    component.videoChange.subscribe(changeSpy);

    const badFormat = new File(['abc'], 'virus.exe', { type: 'application/octet-stream' });
    await component.handleIncomingFile(badFormat);

    expect(errorSpy).toHaveBeenCalledWith('Geçersiz format');
    expect(changeSpy).not.toHaveBeenCalled();

    const tooLargeFile = { name: 'giant.mp4', size: 105 * 1024 * 1024, type: 'video/mp4' } as File;
    await component.handleIncomingFile(tooLargeFile);
    expect(errorSpy).toHaveBeenCalledWith('100 MB sınırı aşıldı');
    expect(changeSpy).not.toHaveBeenCalled();
  });

  it('revokes ObjectURL and emits null when remove button is clicked', () => {
    const revokeSpy = spyOn(URL, 'revokeObjectURL').and.callThrough();
    const changeSpy = jasmine.createSpy('videoChange');
    component.videoChange.subscribe(changeSpy);

    const staged: StagedListingVideo = {
      file: new Blob(['data'], { type: 'video/mp4' }),
      fileName: 'clip.mp4',
      sizeBytes: 1_500_000,
      durationSec: 8.5,
      width: 1080,
      height: 1080,
      mimeType: 'video/mp4',
      isTrimmed: false
    };
    fixture.componentRef.setInput('video', staged);
    fixture.detectChanges();

    const delBtn = fixture.nativeElement.querySelector('.btn-v-action.delete') as HTMLButtonElement;
    expect(delBtn).toBeTruthy();
    delBtn.click();

    expect(changeSpy).toHaveBeenCalledWith(null);
    expect(revokeSpy).toHaveBeenCalled();
  });
});
