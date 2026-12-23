import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, finalize, map, of, shareReplay, tap } from 'rxjs';
import { AuthStatusResponse } from '../api/api.models';
import { AuthState } from './auth-state';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly state = inject(AuthState);
  private sessionCheck$: Observable<boolean> | null = null;

  readonly status = this.state.status;
  readonly user = this.state.user;

  login(key: string): Observable<AuthStatusResponse> {
    return this.http
      .post<AuthStatusResponse>('/api/auth/login', { key })
      .pipe(tap((response) => this.state.markAuthenticated(response.user)));
  }

  logout(): Observable<void> {
    return this.http
      .post<void>('/api/auth/logout', null)
      .pipe(tap(() => this.state.markAnonymous()));
  }

  checkSession(force = false): Observable<boolean> {
    if (!force && this.state.status() === 'authenticated') {
      return of(true);
    }
    if (!force && this.sessionCheck$) {
      return this.sessionCheck$;
    }

    const request$ = this.http.get<AuthStatusResponse>('/api/auth/me').pipe(
      map((response) => {
        this.state.markAuthenticated(response.user);
        return true;
      }),
      catchError(() => {
        this.state.markAnonymous();
        return of(false);
      }),
      finalize(() => {
        this.sessionCheck$ = null;
      }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    this.sessionCheck$ = request$;
    return request$;
  }
}
