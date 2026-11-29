import { inject, Injectable } from '@angular/core';
import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Translation, TranslocoLoader } from '@jsverse/transloco';
import { Observable } from 'rxjs';

@Injectable({ providedIn: 'root' })
export class TranslocoHttpLoader implements TranslocoLoader {
  private readonly http = inject(HttpClient);
  private readonly cacheBust = Date.now().toString(36);

  getTranslation(lang: string): Observable<Translation> {
    const headers = new HttpHeaders({
      'X-Suppress-Error-Toast': 'true',
      'Cache-Control': 'no-cache'
    });
    return this.http.get<Translation>(`/i18n/${lang}.json?v=${this.cacheBust}`, { headers });
  }
}
