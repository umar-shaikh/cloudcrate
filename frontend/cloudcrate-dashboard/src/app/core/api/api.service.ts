import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  ActivityItem,
  ActivityListQuery,
  Application,
  CreateEnvironmentRequest,
  Dashboard,
  EnvironmentDetail,
  EnvironmentEvents,
  EnvironmentListQuery,
  EnvironmentLogs,
  EnvironmentOperation,
  EnvironmentResources,
  EnvironmentSummary,
  PagedResult,
  PlatformInfo,
} from './api.models';

export interface ApiErrorInfo {
  status: number;
  code: string | null;
  title: string;
  message: string;
}

const BASE = '/api';

@Injectable({ providedIn: 'root' })
export class CloudCrateApi {
  private readonly http = inject(HttpClient);

  getDashboard(): Observable<Dashboard> {
    return this.http.get<Dashboard>(`${BASE}/dashboard`);
  }

  getApplications(): Observable<Application[]> {
    return this.http.get<Application[]>(`${BASE}/applications`);
  }

  getApplication(id: string): Observable<Application> {
    return this.http.get<Application>(`${BASE}/applications/${encodeURIComponent(id)}`);
  }

  getEnvironments(query: EnvironmentListQuery = {}): Observable<PagedResult<EnvironmentSummary>> {
    let params = new HttpParams();
    if (query.search?.trim()) {
      params = params.set('search', query.search.trim());
    }
    if (query.status) {
      params = params.set('status', query.status);
    }
    if (query.applicationId) {
      params = params.set('applicationId', query.applicationId);
    }
    if (query.page !== undefined) {
      params = params.set('page', query.page);
    }
    if (query.pageSize !== undefined) {
      params = params.set('pageSize', query.pageSize);
    }
    return this.http.get<PagedResult<EnvironmentSummary>>(`${BASE}/environments`, { params });
  }

  getEnvironment(id: string): Observable<EnvironmentDetail> {
    return this.http.get<EnvironmentDetail>(`${BASE}/environments/${encodeURIComponent(id)}`);
  }

  createEnvironment(request: CreateEnvironmentRequest): Observable<EnvironmentOperation> {
    return this.http.post<EnvironmentOperation>(`${BASE}/environments`, request);
  }

  deleteEnvironment(id: string): Observable<EnvironmentOperation> {
    return this.http.delete<EnvironmentOperation>(`${BASE}/environments/${encodeURIComponent(id)}`);
  }

  restartEnvironment(id: string): Observable<EnvironmentOperation> {
    return this.http.post<EnvironmentOperation>(
      `${BASE}/environments/${encodeURIComponent(id)}/restart`,
      {},
    );
  }

  redeployEnvironment(id: string, version?: string): Observable<EnvironmentOperation> {
    return this.http.post<EnvironmentOperation>(
      `${BASE}/environments/${encodeURIComponent(id)}/redeploy`,
      version ? { version } : {},
    );
  }

  extendEnvironment(id: string, additionalMinutes: number): Observable<EnvironmentDetail> {
    return this.http.post<EnvironmentDetail>(
      `${BASE}/environments/${encodeURIComponent(id)}/extend`,
      { additionalMinutes },
    );
  }

  getEnvironmentResources(id: string): Observable<EnvironmentResources> {
    return this.http.get<EnvironmentResources>(
      `${BASE}/environments/${encodeURIComponent(id)}/resources`,
    );
  }

  getEnvironmentEvents(id: string): Observable<EnvironmentEvents> {
    return this.http.get<EnvironmentEvents>(
      `${BASE}/environments/${encodeURIComponent(id)}/events`,
    );
  }

  getEnvironmentLogs(
    id: string,
    options: { pod?: string; container?: string; tailLines?: number } = {},
  ): Observable<EnvironmentLogs> {
    let params = new HttpParams();
    if (options.pod) {
      params = params.set('pod', options.pod);
    }
    if (options.container) {
      params = params.set('container', options.container);
    }
    if (options.tailLines !== undefined) {
      params = params.set('tailLines', options.tailLines);
    }
    return this.http.get<EnvironmentLogs>(`${BASE}/environments/${encodeURIComponent(id)}/logs`, {
      params,
    });
  }

  getActivity(query: ActivityListQuery = {}): Observable<PagedResult<ActivityItem>> {
    let params = new HttpParams();
    if (query.type) {
      params = params.set('type', query.type);
    }
    if (query.environmentId) {
      params = params.set('environmentId', query.environmentId);
    }
    if (query.page !== undefined) {
      params = params.set('page', query.page);
    }
    if (query.pageSize !== undefined) {
      params = params.set('pageSize', query.pageSize);
    }
    return this.http.get<PagedResult<ActivityItem>>(`${BASE}/activity`, { params });
  }

  getInfo(): Observable<PlatformInfo> {
    return this.http.get<PlatformInfo>(`${BASE}/info`);
  }
}

export function extractApiError(error: unknown): ApiErrorInfo {
  if (error instanceof HttpErrorResponse) {
    const body = toRecord(error.error);
    const code = asString(body?.['code']);
    const detail = asString(body?.['detail']);
    const title = asString(body?.['title']) ?? defaultTitle(error.status);
    const fallback =
      error.status === 0
        ? 'Unable to reach the CloudCrate API. Check your connection and try again.'
        : `Request failed with status ${error.status}.`;
    return {
      status: error.status,
      code,
      title,
      message: detail ?? (error.status === 0 ? fallback : title),
    };
  }

  return {
    status: 0,
    code: null,
    title: 'Unexpected error',
    message: error instanceof Error ? error.message : 'An unexpected error occurred.',
  };
}

function toRecord(value: unknown): Record<string, unknown> | null {
  return typeof value === 'object' && value !== null ? (value as Record<string, unknown>) : null;
}

function asString(value: unknown): string | null {
  return typeof value === 'string' && value.trim().length > 0 ? value : null;
}

function defaultTitle(status: number): string {
  if (status === 0) {
    return 'Connection failed';
  }
  if (status === 400) {
    return 'Invalid request';
  }
  if (status === 401) {
    return 'Unauthorized';
  }
  if (status === 403) {
    return 'Forbidden';
  }
  if (status === 404) {
    return 'Not found';
  }
  if (status === 409) {
    return 'Conflict';
  }
  if (status === 429) {
    return 'Too many requests';
  }
  return 'Request failed';
}
