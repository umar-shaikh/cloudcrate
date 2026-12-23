import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { of, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { CloudCrateApi } from '../../core/api/api.service';
import { Dashboard } from '../../core/api/api.models';
import { DashboardPage } from './dashboard';

const dashboard: Dashboard = {
  totalEnvironments: 6,
  activeEnvironments: 3,
  provisioningEnvironments: 1,
  failedEnvironments: 1,
  recentlyTerminatedEnvironments: 2,
  cleanupFailures: 1,
  statusDistribution: [
    { status: 'Ready', count: 3 },
    { status: 'Failed', count: 1 },
  ],
  recentActivity: [
    {
      id: 3,
      environmentId: 'env-1',
      environmentName: 'checkout-preview',
      type: 'ProvisioningSucceeded',
      severity: 'Info',
      message: 'Environment became ready.',
      detailsJson: null,
      createdAt: '2026-01-01T00:00:00Z',
    },
  ],
  recentlyTerminated: [
    {
      id: 'env-2',
      name: 'old-preview',
      status: 'Deleted',
      namespace: 'cc-old-preview',
      applicationId: 'sample-app',
      applicationName: 'Sample App',
      applicationVersion: '1.1.0',
      description: null,
      applicationUrl: null,
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-01-01T01:00:00Z',
      expiresAt: '2026-01-01T02:00:00Z',
      readyAt: null,
      deletionRequestedAt: '2026-01-01T01:00:00Z',
      deletedAt: '2026-01-01T01:01:00Z',
      lastError: null,
      lastErrorCategory: null,
    },
  ],
};

describe('DashboardPage', () => {
  let fixture: ComponentFixture<DashboardPage>;
  let getDashboard: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    getDashboard = vi.fn(() => of(dashboard));
    await TestBed.configureTestingModule({
      imports: [DashboardPage],
      providers: [provideRouter([]), { provide: CloudCrateApi, useValue: { getDashboard } }],
    }).compileComponents();

    fixture = TestBed.createComponent(DashboardPage);
    fixture.detectChanges();
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
  });

  it('renders summary metrics, status bars, activity and recently terminated rows', () => {
    const text = fixture.nativeElement.textContent as string;

    expect(text).toContain('Operational overview');
    expect(text).toContain('Total environments');
    expect(text).toContain('checkout-preview');
    expect(text).toContain('Environment became ready.');
    expect(text).toContain('old-preview');

    const pills = Array.from(
      fixture.nativeElement.querySelectorAll('.status-pill') as NodeListOf<HTMLElement>,
    ).map((element) => element.textContent?.trim());
    expect(pills).toContain('Ready');
    expect(pills).toContain('Failed');
    expect(pills).toContain('Deleted');

    const readyFill = fixture.nativeElement.querySelector('.fill-ready') as HTMLElement | null;
    expect(readyFill).toBeTruthy();
    expect(getDashboard).toHaveBeenCalledTimes(1);
  });

  it('hides zero-count statuses and shows the empty distribution state', () => {
    getDashboard.mockReturnValue(
      of({
        ...dashboard,
        totalEnvironments: 0,
        activeEnvironments: 0,
        provisioningEnvironments: 0,
        failedEnvironments: 0,
        recentlyTerminatedEnvironments: 0,
        cleanupFailures: 0,
        statusDistribution: [{ status: 'Ready' as const, count: 0 }],
        recentActivity: [],
        recentlyTerminated: [],
      }),
    );

    const emptyFixture = TestBed.createComponent(DashboardPage);
    emptyFixture.detectChanges();
    emptyFixture.detectChanges();

    const text = emptyFixture.nativeElement.textContent as string;
    expect(text).toContain('No environment data yet');
    expect(emptyFixture.nativeElement.querySelector('.status-bar-row')).toBeNull();
    emptyFixture.destroy();
  });

  it('shows an error state when loading the dashboard fails', () => {
    getDashboard.mockReturnValue(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 503,
            error: { code: 'database_unavailable', detail: 'Database is unavailable.' },
          }),
      ),
    );

    const failedFixture = TestBed.createComponent(DashboardPage);
    failedFixture.detectChanges();
    failedFixture.detectChanges();

    const alert = failedFixture.nativeElement.querySelector('.alert-error') as HTMLElement | null;
    expect(alert?.textContent).toContain('Database is unavailable.');
    failedFixture.destroy();
  });
});
