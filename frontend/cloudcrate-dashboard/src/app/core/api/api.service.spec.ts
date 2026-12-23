import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { CloudCrateApi, extractApiError } from './api.service';
import { Application, EnvironmentOperation, PlatformInfo } from './api.models';

describe('CloudCrateApi', () => {
  let api: CloudCrateApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(CloudCrateApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
  });

  it('adds environment filter and paging parameters', () => {
    api
      .getEnvironments({
        search: ' preview ',
        status: 'Ready',
        applicationId: 'sample-app',
        page: 2,
        pageSize: 20,
      })
      .subscribe();

    const request = http.expectOne((candidate) => candidate.url === '/api/environments');
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('search')).toBe('preview');
    expect(request.request.params.get('status')).toBe('Ready');
    expect(request.request.params.get('applicationId')).toBe('sample-app');
    expect(request.request.params.get('page')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('20');
    request.flush({ items: [], page: 2, pageSize: 20, totalCount: 0, totalPages: 0 });
  });

  it('omits blank search and handles a 202 environment operation', () => {
    const response: EnvironmentOperation = {
      environment: {
        id: 'env-1',
        name: 'preview',
        status: 'Pending',
        namespace: 'cc-preview',
        applicationId: 'sample-app',
        applicationName: 'Sample App',
        applicationVersion: '1.0.0',
        description: null,
        applicationUrl: null,
        createdAt: '2026-01-01T00:00:00Z',
        updatedAt: '2026-01-01T00:00:00Z',
        expiresAt: '2026-01-01T01:00:00Z',
        readyAt: null,
        deletionRequestedAt: null,
        deletedAt: null,
        lastError: null,
        lastErrorCategory: null,
      },
      operation: {
        id: 'op-1',
        kind: 'Provision',
        status: 'Pending',
        attemptCount: 0,
        createdAt: '2026-01-01T00:00:00Z',
        lastError: null,
      },
    };

    api
      .createEnvironment({
        name: 'preview',
        applicationId: 'sample-app',
        version: '1.0.0',
        lifetimeMinutes: 60,
      })
      .subscribe((result) => expect(result.operation.id).toBe('op-1'));

    const request = http.expectOne('/api/environments');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      name: 'preview',
      applicationId: 'sample-app',
      version: '1.0.0',
      lifetimeMinutes: 60,
    });
    request.flush(response, { status: 202, statusText: 'Accepted' });
  });

  it('encodes resource identifiers and builds log query parameters', () => {
    api
      .getEnvironmentLogs('env/with space', {
        pod: 'app-pod-0',
        container: 'web',
        tailLines: 250,
      })
      .subscribe();

    const request = http.expectOne(
      '/api/environments/env%2Fwith%20space/logs?pod=app-pod-0&container=web&tailLines=250',
    );
    expect(request.request.method).toBe('GET');
    request.flush({
      clusterReachable: true,
      error: null,
      podName: 'app-pod-0',
      container: 'web',
      logs: 'ready',
      truncated: false,
    });
  });

  it('loads applications and platform info', () => {
    const applications: Application[] = [];
    api.getApplications().subscribe((value) => expect(value).toEqual(applications));
    http.expectOne('/api/applications').flush(applications);

    const info = { service: 'CloudCrate.Api' } as PlatformInfo;
    api.getInfo().subscribe((value) => expect(value.service).toBe('CloudCrate.Api'));
    http.expectOne('/api/info').flush(info);
  });
});

describe('extractApiError', () => {
  it('reads ProblemDetails detail and stable code', () => {
    const error = new HttpErrorResponse({
      status: 409,
      error: {
        code: 'environment_conflict',
        title: 'Conflict',
        detail: 'An environment with this name already exists.',
      },
    });

    expect(extractApiError(error)).toEqual({
      status: 409,
      code: 'environment_conflict',
      title: 'Conflict',
      message: 'An environment with this name already exists.',
    });
  });

  it('falls back to the status title when no detail is present', () => {
    const error = new HttpErrorResponse({ status: 404, error: {} });

    expect(extractApiError(error)).toEqual({
      status: 404,
      code: null,
      title: 'Not found',
      message: 'Not found',
    });
  });

  it('returns a connection message for network failures', () => {
    const error = new HttpErrorResponse({ status: 0 });

    expect(extractApiError(error).message).toContain('Unable to reach');
  });

  it('normalizes unexpected errors', () => {
    expect(extractApiError(new Error('boom')).message).toBe('boom');
    expect(extractApiError('nope').message).toBe('An unexpected error occurred.');
  });
});
