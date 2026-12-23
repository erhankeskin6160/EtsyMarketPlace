import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { FeatureFlagService } from '../services/feature-flag.service';

export function featureFlagGuard(featureKey: string, fallbackAllowed = false): CanActivateFn {
  return () => {
    const flagService = inject(FeatureFlagService);
    const router = inject(Router);

    return flagService.ensureLoaded().pipe(
      map(() => {
        if (flagService.isEnabled(featureKey, fallbackAllowed)) {
          return true;
        }
        return router.createUrlTree(['/dashboard']);
      }),
      catchError(() => of(fallbackAllowed ? true : router.createUrlTree(['/dashboard'])))
    );
  };
}
