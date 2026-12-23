import { FormGroup } from '@angular/forms';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { of } from 'rxjs';
import { Application, EnvironmentOperation, PlatformInfo } from '../../core/api/api.models';
import { CloudCrateApi } from '../../core/api/api.service';
import { EnvironmentCreatePage } from './environment-create';

interface EnvironmentCreateHarness {
  form: FormGroup;
  submit(): void;
}

const applications: Application[] = [
  {
    id: 'sample-app',
    name: 'Sample App',
    description: 'Demo application.',
    repositoryUrl: 'https://example.test/sample-app',
    createdAt: '2026-01-01T00:00:00Z',
    versions: [
      {
        id: 'v1',
        version: '1.0.0',
        imageRepository: 'registry.example.test/sample-app',
        imageTag: '1.0.0',
        port: 8080,
        replicas: 1,
        cpuRequest: '100m',
        memoryRequest: '128Mi',
        cpuLimit: '500m',
        memoryLimit: '256Mi',
        healthPath: '/health',
        readinessPath: '/ready',
        isDefault: true,
      },
      {
        id: 'v2',
        version: '1.1.0',
        imageRepository: 'registry.example.test/sample-app',
        imageTag: '1.1.0',
        port: 8080,
        replicas: 1,
        cpuRequest: '100m',
        memoryRequest: '128Mi',
        cpuLimit: '500m',
        memoryLimit: '256Mi',
        healthPath: '/health',
        readinessPath: '/ready',
        isDefault: false,
      },
    ],
  },
];

const created: EnvironmentOperation = {
  environment: {
    id: 'env-new',
    name: 'checkout-preview',
    status: 'Pending',
    namespace: 'cc-checkout-preview',
    applicationId: 'sample-app',
    applicationName: 'Sample App',
    applicationVersion: '1.1.0',
    description: 'Testing checkout',
    applicationUrl: null,
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
    expiresAt: '2026-01-01T01:30:00Z',
    readyAt: null,
    deletionRequestedAt: null,
    deletedAt: null,
    lastError: null,
    lastErrorCategory: null,
  },
  operation: {
    id: 'op-new',
    kind: 'Provision',
    status: 'Pending',
    attemptCount: 0,
    createdAt: '2026-01-01T00:00:00Z',
    lastError: null,
  },
};

const info = {
  limits: {
    minLifetimeMinutes: 15,
    defaultLifetimeMinutes: 90,
    maxLifetimeDays: 7,
    maxEnvironmentNameLength: 40,
    maxPageSize: 100,
  },
} as PlatformInfo;

describe('EnvironmentCreatePage', () => {
  let fixture: ComponentFixture<EnvironmentCreatePage>;
  let harness: EnvironmentCreateHarness;
  let createEnvironment: ReturnType<typeof vi.fn>;
  let getApplications: ReturnType<typeof vi.fn>;
  let getInfo: ReturnType<typeof vi.fn>;
  let router: Router;

  beforeEach(async () => {
    createEnvironment = vi.fn(() => of(created));
    getApplications = vi.fn(() => of(applications));
    getInfo = vi.fn(() => of(info));

    await TestBed.configureTestingModule({
      imports: [EnvironmentCreatePage],
      providers: [
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              queryParamMap: convertToParamMap({
                applicationId: 'sample-app',
                version: '1.1.0',
              }),
            },
          },
        },
        {
          provide: CloudCrateApi,
          useValue: { getApplications, getInfo, createEnvironment },
        },
      ],
    }).compileComponents();

    router = TestBed.inject(Router);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);

    fixture = TestBed.createComponent(EnvironmentCreatePage);
    fixture.detectChanges();
    harness = fixture.componentInstance as unknown as EnvironmentCreateHarness;
  });

  afterEach(() => {
    fixture.destroy();
    vi.restoreAllMocks();
  });

  it('applies catalog links and platform limits from the API', () => {
    expect(getApplications).toHaveBeenCalledTimes(1);
    expect(getInfo).toHaveBeenCalledTimes(1);
    expect(harness.form.controls['applicationId'].value).toBe('sample-app');
    expect(harness.form.controls['version'].value).toBe('1.1.0');
    expect(harness.form.controls['lifetimeMinutes'].value).toBe(90);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Sample App');
    expect(text).toContain('Version 1.1.0');
    expect(text).toContain('registry.example.test/sample-app:1.1.0');
  });

  it('submits a trimmed request and navigates to the new environment', () => {
    harness.form.controls['name'].setValue('  checkout-preview  ');
    harness.form.controls['description'].setValue('  Testing checkout  ');

    harness.submit();

    expect(createEnvironment).toHaveBeenCalledWith({
      name: 'checkout-preview',
      applicationId: 'sample-app',
      version: '1.1.0',
      description: 'Testing checkout',
      lifetimeMinutes: 90,
    });
    expect(router.navigate).toHaveBeenCalledWith(['/environments', 'env-new'], {
      state: { notice: 'Environment queued. Provision is pending.' },
    });
  });

  it('does not submit an invalid form', () => {
    harness.submit();

    expect(createEnvironment).not.toHaveBeenCalled();
    expect(harness.form.controls['name'].touched).toBe(true);
  });
});
