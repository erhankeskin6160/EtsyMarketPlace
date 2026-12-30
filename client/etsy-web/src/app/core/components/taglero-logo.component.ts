import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { CommonModule } from '@angular/common';

let nextLogoInstanceId = 0;

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'app-taglero-logo',
  standalone: true,
  imports: [CommonModule],
  template: `
    <span class="taglero-brand" [class.with-wordmark]="showWordmark">
      <svg
        class="taglero-mark"
        [attr.width]="size"
        [attr.height]="size"
        viewBox="0 0 48 48"
        fill="none"
        xmlns="http://www.w3.org/2000/svg"
        role="img"
        aria-label="Taglero">
        <defs>
          <linearGradient [attr.id]="tagGradId" x1="4" y1="4" x2="44" y2="44" gradientUnits="userSpaceOnUse">
            <stop offset="0%" stop-color="#fb923c" />
            <stop offset="55%" stop-color="#f97316" />
            <stop offset="100%" stop-color="#ea580c" />
          </linearGradient>
          <linearGradient [attr.id]="sparkGradId" x1="30" y1="10" x2="38" y2="18" gradientUnits="userSpaceOnUse">
            <stop offset="0%" stop-color="#38bdf8" />
            <stop offset="100%" stop-color="#06b6d4" />
          </linearGradient>
        </defs>
        <path
          d="M12 6H29.5C31.1 6 32.6 6.6 33.7 7.7L40.3 14.3C41.4 15.4 42 16.9 42 18.5V36C42 39.3 39.3 42 36 42H12C8.7 42 6 39.3 6 36V12C6 8.7 8.7 6 12 6Z"
          [attr.fill]="'url(#' + tagGradId + ')'" />
        <circle cx="33.5" cy="14.5" r="3" fill="#0f172a" />
        <path
          d="M33.5 10.5L34.3 13.7L37.5 14.5L34.3 15.3L33.5 18.5L32.7 15.3L29.5 14.5L32.7 13.7Z"
          [attr.fill]="'url(#' + sparkGradId + ')'" />
        <path d="M13.5 17.5H27.5V22H22.8V35H18.2V22H13.5V17.5Z" fill="#ffffff" />
      </svg>
      <span class="taglero-wordmark-group" *ngIf="showWordmark">
        <span class="taglero-wordmark">Taglero</span>
        <span class="taglero-subtitle" *ngIf="subtitle">{{ subtitle }}</span>
      </span>
    </span>
  `,
  styles: [`
    :host {
      display: inline-flex;
      align-items: center;
      flex-shrink: 0;
    }
    .taglero-brand {
      display: inline-flex;
      align-items: center;
      gap: 10px;
      line-height: 1;
    }
    .taglero-mark {
      display: block;
      flex-shrink: 0;
      filter: drop-shadow(0 2px 6px rgba(249, 115, 22, 0.28));
    }
    .taglero-wordmark-group {
      display: flex;
      flex-direction: column;
      gap: 2px;
      min-width: 0;
    }
    .taglero-wordmark {
      font-weight: 800;
      font-size: 1.05rem;
      color: var(--text-primary, #f3f6fb);
      letter-spacing: -0.03em;
      line-height: 1.1;
    }
    .taglero-subtitle {
      font-size: 0.68rem;
      color: var(--etsy-orange, #f97316);
      font-weight: 600;
      text-transform: uppercase;
      letter-spacing: 0.06em;
      line-height: 1.1;
    }
  `]
})
export class TagleroLogoComponent {
  @Input() size = 32;
  @Input() showWordmark = false;
  @Input() subtitle = '';

  private readonly instanceId = ++nextLogoInstanceId;
  readonly tagGradId = `taglero-tag-grad-${this.instanceId}`;
  readonly sparkGradId = `taglero-spark-grad-${this.instanceId}`;
}
