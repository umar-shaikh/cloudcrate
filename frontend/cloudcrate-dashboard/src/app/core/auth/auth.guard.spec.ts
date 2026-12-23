import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Observable, of } from 'rxjs';
import { AuthState } from './auth-state';
import { authGuard, guestGuard } from './auth.guard';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

describe('auth guards', () => {
  const route = {} as ActivatedRouteSnapshot;
  const state = { url: '/environments' } as RouterStateSnapshot;
  let checkSession: ReturnType<typeof vi.fn>;
  let createUrlTree: ReturnType<typeof vi.fn>;
  let router: { createUrlTree: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    checkSession = vi.fn();
    createUrlTree = vi.fn(
      (commands: unknown[], extras: unknown) => ({ commands, extras }) as unknown as UrlTree,
    );
    router = { createUrlTree };
    TestBed.configureTestingModule({
      providers: [
        { provide: AuthService, useValue: { checkSession } },
        { provide: Router, useValue: router },
      ],
    });
  });

  it('allows authenticated users', () => {
    checkSession.mockReturnValue(of(true));
    let result: boolean | UrlTree | undefined;
    TestBed.runInInjectionContext(() => {
      (authGuard(route, state) as Observable<boolean | UrlTree>).subscribe(
        (value) => (result = value),
      );
    });
    expect(result).toBe(true);
  });

  it('redirects anonymous users to login with a return URL', () => {
    checkSession.mockReturnValue(of(false));
    let result: boolean | UrlTree | undefined;
    TestBed.runInInjectionContext(() => {
      (authGuard(route, state) as Observable<boolean | UrlTree>).subscribe(
        (value) => (result = value),
      );
    });
    expect(createUrlTree).toHaveBeenCalledWith(['/login'], {
      queryParams: { returnUrl: '/environments' },
    });
    expect(result).toMatchObject({
      commands: ['/login'],
      extras: { queryParams: { returnUrl: '/environments' } },
    });
  });

  it('redirects authenticated users away from the login page', () => {
    checkSession.mockReturnValue(of(true));
    let result: boolean | UrlTree | undefined;
    TestBed.runInInjectionContext(() => {
      (guestGuard(route, state) as Observable<boolean | UrlTree>).subscribe(
        (value) => (result = value),
      );
    });
    expect(createUrlTree).toHaveBeenCalledWith(['/dashboard']);
    expect(result).toMatchObject({ commands: ['/dashboard'] });
  });

  it('allows anonymous users onto the login page', () => {
    checkSession.mockReturnValue(of(false));
    let result: boolean | UrlTree | undefined;
    TestBed.runInInjectionContext(() => {
      (guestGuard(route, state) as Observable<boolean | UrlTree>).subscribe(
        (value) => (result = value),
      );
    });
    expect(result).toBe(true);
  });
});

describe('authInterceptor', () => {
  let http: HttpTestingController;
  let client: HttpClient;
  let state: AuthState;
  let navigate: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    navigate = vi.fn().mockResolvedValue(true);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        {
          provide: Router,
          useValue: { url: '/environments', navigate },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    client = TestBed.inject(HttpClient);
    state = TestBed.inject(AuthState);
  });

  afterEach(() => {
    http.verify();
  });

  it('sends credentials and redirects on 401 for normal API calls', () => {
    let failed = false;
    client.get('/api/environments').subscribe({ error: () => (failed = true) });

    const request = http.expectOne('/api/environments');
    expect(request.request.withCredentials).toBe(true);
    request.flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(failed).toBe(true);
    expect(state.status()).toBe('anonymous');
    expect(navigate).toHaveBeenCalledWith(['/login'], {
      queryParams: { returnUrl: '/environments', expired: 'true' },
    });
  });

  it.each(['/api/auth/login', '/api/auth/me'])('does not redirect on 401 from %s', (url) => {
    client.post(url, {}).subscribe({ error: () => undefined });
    http.expectOne(url).flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(navigate).not.toHaveBeenCalled();
  });
});
