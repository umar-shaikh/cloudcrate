import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { forkJoin, startWith } from 'rxjs';
import { Application, PlatformLimits } from '../../core/api/api.models';
import { CloudCrateApi, extractApiError } from '../../core/api/api.service';

@Component({
  selector: 'app-environment-create-page',
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './environment-create.html',
  styleUrl: './environment-create.css',
})
export class EnvironmentCreatePage {
  private readonly api = inject(CloudCrateApi);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly applications = signal<Application[]>([]);
  protected readonly limits = signal<PlatformLimits | null>(null);
  protected readonly loadingCatalogs = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly submitting = signal(false);
  protected readonly submitError = signal<string | null>(null);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(40)]],
    applicationId: ['', [Validators.required]],
    version: ['', [Validators.required]],
    description: ['', [Validators.maxLength(500)]],
    lifetimeMinutes: [60, [Validators.required, Validators.min(15), Validators.max(10080)]],
  });

  private readonly applicationIdValue = toSignal(
    this.form.controls.applicationId.valueChanges.pipe(
      startWith(this.form.controls.applicationId.value),
    ),
    { initialValue: '' },
  );
  private readonly versionValue = toSignal(
    this.form.controls.version.valueChanges.pipe(startWith(this.form.controls.version.value)),
    { initialValue: '' },
  );

  protected readonly selectedApplication = computed(
    () =>
      this.applications().find((application) => application.id === this.applicationIdValue()) ??
      null,
  );
  protected readonly selectedVersion = computed(
    () =>
      this.selectedApplication()?.versions.find(
        (version) => version.version === this.versionValue(),
      ) ?? null,
  );

  protected readonly maxLifetimeMinutes = computed(
    () => (this.limits()?.maxLifetimeDays ?? 7) * 24 * 60,
  );

  constructor() {
    forkJoin({
      applications: this.api.getApplications(),
      info: this.api.getInfo(),
    }).subscribe({
      next: ({ applications, info }) => {
        this.applications.set(applications);
        this.limits.set(info.limits);
        this.applyLimits(info.limits);
        this.applyInitialSelection(applications);
        this.loadingCatalogs.set(false);
      },
      error: (error: unknown) => {
        this.loadError.set(extractApiError(error).message);
        this.loadingCatalogs.set(false);
      },
    });
  }

  protected onApplicationChange(applicationId: string): void {
    this.syncDefaultVersion(applicationId);
  }

  protected submit(): void {
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    this.submitting.set(true);
    this.submitError.set(null);
    this.api
      .createEnvironment({
        name: value.name.trim(),
        applicationId: value.applicationId,
        version: value.version,
        description: value.description.trim() || undefined,
        lifetimeMinutes: value.lifetimeMinutes,
      })
      .subscribe({
        next: (result) => {
          this.submitting.set(false);
          void this.router.navigate(['/environments', result.environment.id], {
            state: {
              notice: `Environment queued. ${result.operation.kind} is ${result.operation.status.toLowerCase()}.`,
            },
          });
        },
        error: (error: unknown) => {
          this.submitting.set(false);
          this.submitError.set(extractApiError(error).message);
        },
      });
  }

  private applyLimits(limits: PlatformLimits): void {
    this.form.controls.name.setValidators([
      Validators.required,
      Validators.maxLength(limits.maxEnvironmentNameLength),
    ]);
    this.form.controls.lifetimeMinutes.setValidators([
      Validators.required,
      Validators.min(limits.minLifetimeMinutes),
      Validators.max(limits.maxLifetimeDays * 24 * 60),
    ]);
    this.form.controls.name.updateValueAndValidity();
    this.form.controls.lifetimeMinutes.setValue(limits.defaultLifetimeMinutes);
    this.form.controls.lifetimeMinutes.updateValueAndValidity();
  }

  private applyInitialSelection(applications: Application[]): void {
    if (applications.length === 0) {
      return;
    }
    const query = this.route.snapshot.queryParamMap;
    const requestedApplication = query.get('applicationId');
    const requestedVersion = query.get('version');
    const application =
      applications.find((candidate) => candidate.id === requestedApplication) ?? applications[0];
    this.form.controls.applicationId.setValue(application.id);

    const version =
      application.versions.find((candidate) => candidate.version === requestedVersion) ??
      application.versions.find((candidate) => candidate.isDefault) ??
      application.versions[0];
    this.form.controls.version.setValue(version?.version ?? '');
  }

  private syncDefaultVersion(applicationId: string): void {
    const application = this.applications().find((candidate) => candidate.id === applicationId);
    const version =
      application?.versions.find((candidate) => candidate.isDefault) ?? application?.versions[0];
    this.form.controls.version.setValue(version?.version ?? '');
  }
}
