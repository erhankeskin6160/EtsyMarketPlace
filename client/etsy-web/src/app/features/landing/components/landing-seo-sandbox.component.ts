import { ChangeDetectionStrategy, Component, Input, computed, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterModule } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';

const SAMPLE_TITLE =
  '3D Printed Minimalist Desk Lamp, Modern Ribbed Bedside Light, Warm Ambient Table Lamp, Architectural Home Decor Gift';
const SAMPLE_TAGS =
  '3d printed lamp, desk lamp, modern table lamp, bedside light, minimalist decor, warm ambient light, ribbed lamp, housewarming gift, office desk decor, scandinavian lamp, aesthetic lighting, handmade gift, architectural lamp';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-landing-seo-sandbox',
  standalone: true,
  imports: [CommonModule, RouterModule, TranslocoDirective],
  template: `
    <div class="sandbox-card" *transloco="let t; prefix: 'landing.sandbox'">
      <div class="sandbox-bar">
        <div class="window-dots" aria-hidden="true">
          <span></span><span></span><span></span>
        </div>
        <span class="window-title">{{ t('windowTitle') }}</span>
        <span class="live-chip">{{ t('badge') }}</span>
      </div>

      <div class="sandbox-body">
        <!-- Score + Live Metrics Row -->
        <div class="score-row">
          <div class="score-block">
            <span class="score-label">{{ t('scoreLabel') }}</span>
            <div class="score-value-line">
              <strong class="score-number" [class.score-good]="seoScore() >= 85" [class.score-warn]="seoScore() >= 55 && seoScore() < 85" [class.score-bad]="seoScore() < 55">
                {{ seoScore() }} / 100
              </strong>
              <span class="mobile-status" [class.ok]="titleLength() >= 55 && titleLength() <= 140" [class.bad]="titleLength() > 140">
                @if (titleLength() > 140) {
                  {{ t('titleOver') }}
                } @else if (titleLength() >= 55) {
                  {{ t('mobileOk') }}
                } @else {
                  {{ t('mobileShort') }}
                }
              </span>
            </div>
          </div>

          <button type="button" class="btn-reset" (click)="resetSample()">
            <i class="fa-solid fa-rotate-left" aria-hidden="true"></i>
            <span>{{ t('resetExample') }}</span>
          </button>
        </div>

        <!-- Title Input -->
        <div class="field-group">
          <div class="field-head">
            <label for="landing-seo-title">{{ t('titleLabel') }}</label>
            <span class="char-counter" [class.over]="titleLength() > 140">{{ titleLength() }} / 140</span>
          </div>
          <input
            id="landing-seo-title"
            type="text"
            class="sandbox-input"
            [value]="title()"
            (input)="onTitleInput($event)"
            [placeholder]="t('titlePlaceholder')" />
        </div>

        <!-- Tags Input -->
        <div class="field-group">
          <div class="field-head">
            <label for="landing-seo-tags">{{ t('tagsLabel') }}</label>
            <span class="char-counter" [class.ok]="parsedTags().length === 13" [class.over]="parsedTags().length > 13">
              {{ parsedTags().length }} / 13 {{ t('tagsCount') }}
            </span>
          </div>
          <textarea
            id="landing-seo-tags"
            rows="2"
            class="sandbox-textarea"
            [value]="tagsRaw()"
            (input)="onTagsInput($event)"
            [placeholder]="t('tagsPlaceholder')"></textarea>
        </div>

        <!-- Real-Time Tag Chips -->
        <div class="tag-chips" aria-live="polite">
          @for (tag of tagEvaluations(); track $index) {
            <span class="tag-chip" [class.invalid]="tag.overLimit || tag.duplicate">
              {{ tag.value }}
              <small>({{ tag.length }})</small>
            </span>
          }
        </div>

        <!-- Diagnostics Footer -->
        <div class="diagnostics-row">
          <span class="diag-pill" [class.warn]="overLimitCount() > 0">
            {{ t('overLimitTags') }}: <strong>{{ overLimitCount() }}</strong>
          </span>
          <span class="diag-pill" [class.warn]="duplicateCount() > 0">
            {{ t('duplicateTags') }}: <strong>{{ duplicateCount() }}</strong>
          </span>
        </div>

        <a [routerLink]="isLoggedIn ? '/analytics/ai-audit' : '/auth/register'" class="sandbox-cta">
          <span>{{ t('cta') }}</span>
          <i class="fa-solid fa-arrow-right" aria-hidden="true"></i>
        </a>
      </div>
    </div>
  `,
  styles: [`
    .sandbox-card {
      background: var(--bg-card);
      border: 1px solid var(--border-color);
      border-radius: 14px;
      box-shadow: var(--shadow-md);
      overflow: hidden;
    }
    .sandbox-bar {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
      padding: 11px 16px;
      background: var(--bg-input);
      border-bottom: 1px solid var(--border-color);
    }
    .window-dots {
      display: flex;
      gap: 6px;
    }
    .window-dots span {
      width: 9px;
      height: 9px;
      border-radius: 999px;
    }
    .window-dots span:nth-child(1) { background: #ef4444; }
    .window-dots span:nth-child(2) { background: #f59e0b; }
    .window-dots span:nth-child(3) { background: #10b981; }
    .window-title {
      font-family: 'JetBrains Mono', monospace;
      font-size: 0.74rem;
      color: var(--text-muted);
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .live-chip {
      font-size: 0.7rem;
      font-weight: 700;
      color: var(--accent-brand);
      background: var(--accent-brand-soft);
      border: 1px solid var(--accent-brand-border);
      padding: 2px 9px;
      border-radius: 999px;
      white-space: nowrap;
    }
    .sandbox-body {
      padding: 16px;
      display: flex;
      flex-direction: column;
      gap: 13px;
      min-width: 0;
    }
    .score-row {
      display: flex;
      flex-wrap: wrap;
      align-items: flex-start;
      justify-content: space-between;
      gap: 10px 12px;
      padding: 12px 14px;
      border-radius: 10px;
      background: var(--bg-main);
      border: 1px solid var(--border-color);
      min-width: 0;
    }
    .score-block {
      display: flex;
      flex-direction: column;
      gap: 4px;
    }
    .score-label {
      font-size: 0.74rem;
      color: var(--text-muted);
      font-weight: 600;
    }
    .score-value-line {
      display: flex;
      flex-wrap: wrap;
      align-items: baseline;
      gap: 10px;
    }
    .score-number {
      font-size: 1.4rem;
      font-weight: 800;
      font-variant-numeric: tabular-nums;
      color: var(--text-primary);
    }
    .score-number.score-good { color: var(--status-success); }
    .score-number.score-warn { color: var(--status-warning); }
    .score-number.score-bad { color: var(--status-danger); }
    .mobile-status {
      font-size: 0.74rem;
      color: var(--text-muted);
    }
    .mobile-status.ok { color: var(--status-success); }
    .mobile-status.bad { color: var(--status-danger); }
    .btn-reset {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      padding: 6px 10px;
      border-radius: 7px;
      border: 1px solid var(--border-color);
      background: var(--bg-card);
      color: var(--text-secondary);
      font-size: 0.74rem;
      font-weight: 600;
      cursor: pointer;
      white-space: nowrap;
      transition: border-color 0.15s ease, color 0.15s ease;
    }
    .btn-reset:hover {
      border-color: var(--border-strong);
      color: var(--text-primary);
    }
    .field-group {
      display: flex;
      flex-direction: column;
      gap: 6px;
    }
    .field-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      font-size: 0.76rem;
      color: var(--text-secondary);
      font-weight: 600;
    }
    .char-counter {
      font-family: 'JetBrains Mono', monospace;
      font-variant-numeric: tabular-nums;
      color: var(--text-muted);
      white-space: nowrap;
    }
    .char-counter.ok { color: var(--status-success); }
    .char-counter.over { color: var(--status-danger); }
    .sandbox-input,
    .sandbox-textarea {
      width: 100%;
      background: var(--bg-input);
      border: 1px solid var(--border-color);
      border-radius: 8px;
      padding: 9px 11px;
      color: var(--text-main);
      font-family: inherit;
      font-size: 0.84rem;
      line-height: 1.45;
      resize: vertical;
      transition: border-color 0.15s ease;
    }
    .sandbox-input:focus,
    .sandbox-textarea:focus {
      outline: none;
      border-color: var(--etsy-orange);
    }
    .tag-chips {
      display: flex;
      flex-wrap: wrap;
      gap: 5px;
      max-height: 76px;
      overflow-y: auto;
    }
    .tag-chip {
      font-size: 0.72rem;
      padding: 3px 8px;
      border-radius: 6px;
      background: var(--bg-main);
      border: 1px solid var(--border-color);
      color: var(--text-secondary);
      font-variant-numeric: tabular-nums;
    }
    .tag-chip small {
      color: var(--text-muted);
      margin-left: 2px;
    }
    .tag-chip.invalid {
      border-color: rgba(239, 68, 68, 0.65);
      background: rgba(239, 68, 68, 0.12);
      color: #fca5a5;
    }
    .diagnostics-row {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
    }
    .diag-pill {
      font-size: 0.74rem;
      color: var(--text-muted);
      background: var(--bg-main);
      border: 1px solid var(--border-color);
      padding: 4px 10px;
      border-radius: 7px;
      font-variant-numeric: tabular-nums;
    }
    .diag-pill strong { color: var(--text-main); }
    .diag-pill.warn {
      border-color: rgba(239, 68, 68, 0.55);
      color: #fca5a5;
    }
    .diag-pill.warn strong { color: var(--status-danger); }
    .sandbox-cta {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      gap: 8px;
      width: 100%;
      padding: 10px 14px;
      border-radius: 8px;
      background: var(--etsy-orange);
      color: var(--text-primary);
      font-size: 0.85rem;
      font-weight: 700;
      text-decoration: none;
      transition: background-color 0.15s ease, transform 0.15s ease;
    }
    .sandbox-cta:hover {
      background: var(--etsy-orange-hover);
      transform: translateY(-1px);
    }
    @media (prefers-reduced-motion: reduce) {
      .sandbox-cta, .btn-reset, .sandbox-input, .sandbox-textarea {
        transition: none;
      }
      .sandbox-cta:hover {
        transform: none;
      }
    }
  `]
})
export class LandingSeoSandboxComponent {
  @Input() isLoggedIn = false;

  readonly title = signal(SAMPLE_TITLE);
  readonly tagsRaw = signal(SAMPLE_TAGS);

  readonly titleLength = computed(() => this.title().trim().length);

  readonly parsedTags = computed(() =>
    this.tagsRaw()
      .split(',')
      .map(t => t.trim())
      .filter(t => t.length > 0)
  );

  readonly tagEvaluations = computed(() => {
    const seen = new Set<string>();
    return this.parsedTags().map(value => {
      const normalized = value.toLowerCase();
      const duplicate = seen.has(normalized);
      seen.add(normalized);
      return {
        value,
        length: value.length,
        overLimit: value.length > 20,
        duplicate
      };
    });
  });

  readonly overLimitCount = computed(() => this.tagEvaluations().filter(t => t.overLimit).length);
  readonly duplicateCount = computed(() => this.tagEvaluations().filter(t => t.duplicate).length);

  readonly seoScore = computed(() => {
    let score = 0;
    const len = this.titleLength();
    if (len >= 90 && len <= 140) score += 35;
    else if (len >= 55 && len < 90) score += 25;
    else if (len > 0 && len < 55) score += 12;

    const tags = this.parsedTags();
    const validUnique = this.tagEvaluations().filter(t => !t.overLimit && !t.duplicate).length;
    score += Math.min(13, validUnique) * 5;

    if (tags.length > 13) score -= (tags.length - 13) * 5;
    score -= this.overLimitCount() * 4;
    score -= this.duplicateCount() * 4;

    return Math.max(0, Math.min(100, score));
  });

  onTitleInput(event: Event): void {
    const target = event.target as HTMLInputElement;
    this.title.set(target.value);
  }

  onTagsInput(event: Event): void {
    const target = event.target as HTMLTextAreaElement;
    this.tagsRaw.set(target.value);
  }

  resetSample(): void {
    this.title.set(SAMPLE_TITLE);
    this.tagsRaw.set(SAMPLE_TAGS);
  }
}
