import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthState } from './auth-state';
import { AuthService } from './auth.service';

describe('AuthService', () => {
  let auth: AuthService;
  let state: AuthState;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    state = TestBed.inject(AuthState);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
  });

  it('authenticates with a POST and updates shared state', () => {
    auth.login('operator-key').subscribe((response) => {
      expect(response).toEqual({ authenticated: true, user: 'operator' });
    });

    const request = http.expectOne('/api/auth/login');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ key: 'operator-key' });
    request.flush({ authenticated: true, user: 'operator' });

    expect(state.status()).toBe('authenticated');
    expect(state.user()).toBe('operator');
  });

  it('clears state when logout succeeds', () => {
    state.markAuthenticated('operator');
    auth.logout().subscribe();

    http.expectOne('/api/auth/logout').flush(null);

    expect(state.status()).toBe('anonymous');
    expect(state.user()).toBeNull();
  });

  it('caches concurrent session checks', () => {
    let firstResult: boolean | undefined;
    let secondResult: boolean | undefined;

    auth.checkSession().subscribe((value) => (firstResult = value));
    auth.checkSession().subscribe((value) => (secondResult = value));

    const requests = http.match('/api/auth/me');
    expect(requests).toHaveLength(1);
    requests[0].flush({ authenticated: true, user: 'operator' });

    expect(firstResult).toBe(true);
    expect(secondResult).toBe(true);
    expect(state.status()).toBe('authenticated');
  });

  it('marks the session anonymous when the probe fails', () => {
    let result: boolean | undefined;

    auth.checkSession(true).subscribe((value) => (result = value));

    http.expectOne('/api/auth/me').flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(result).toBe(false);
    expect(state.status()).toBe('anonymous');
  });

  it('skips the network probe once authenticated unless forced', () => {
    state.markAuthenticated('operator');

    let result: boolean | undefined;
    auth.checkSession().subscribe((value) => (result = value));

    expect(result).toBe(true);
    http.expectNone('/api/auth/me');
  });
});
