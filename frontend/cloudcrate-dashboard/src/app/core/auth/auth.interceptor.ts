import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthState } from './auth-state';

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const state = inject(AuthState);
  const router = inject(Router);
  const authenticatedRequest = request.clone({ withCredentials: true });

  return next(authenticatedRequest).pipe(
    catchError((error: unknown) => {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        !isLoginOrSessionProbe(authenticatedRequest.url)
      ) {
        state.markAnonymous();
        if (!router.url.startsWith('/login')) {
          void router.navigate(['/login'], {
            queryParams: { returnUrl: router.url, expired: 'true' },
          });
        }
      }
      return throwError(() => error);
    }),
  );
};

function isLoginOrSessionProbe(url: string): boolean {
  return url.startsWith('/api/auth/login') || url === '/api/auth/me';
}
