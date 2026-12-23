import { DatePipe } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import {
  Application,
  EnvironmentDetail,
  EnvironmentEvents,
  EnvironmentLogs,
  EnvironmentResources,
} from '../../core/api/api.models';
import { CloudCrateApi, extractApiError } from '../../core/api/api.service';
import { EnumLabelPipe } from '../../core/ui/enum-label.pipe';
import { TimeAgoPipe } from '../../core/ui/time-ago.pipe';

type LiveTab = 'resources' | 'events' | 'logs';

@Component({
  selector: 'app-environment-detail-page',
  imports: [RouterLink, DatePipe, EnumLabelPipe, TimeAgoPipe],
  templateUrl: './environment-detail.html',
  styleUrl: './environment-detail.css',
})
export class EnvironmentDetailPage {
  private readonly api = inject(CloudCrateApi);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly environmentId = this.route.snapshot.paramMap.get('id') ?? '';
  protected readonly environment = signal<EnvironmentDetail | null>(null);
  protected readonly application = signal<Application | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly actionError = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly actionBusy = signal<string | null>(null);
  protected readonly confirmDelete = signal(false);

  protected readonly activeTab = signal<LiveTab>('resources');
  protected readonly resources = signal<EnvironmentResources | null>(null);
  protected readonly resourcesLoading = signal(false);
  protected readonly resourcesError = signal<string | null>(null);
  protected readonly events = signal<EnvironmentEvents | null>(null);
  protected readonly eventsLoading = signal(false);
  protected readonly eventsError = signal<string | null>(null);
  protected readonly logs = signal<EnvironmentLogs | null>(null);
  protected readonly logsLoading = signal(false);
  protected readonly logsError = signal<string | null>(null);

  protected readonly redeployVersion = signal('');
  protected readonly extendMinutes = signal(60);
  protected readonly logPod = signal('');
  protected readonly logContainer = signal('');
  protected readonly logTailLines = signal(200);

  private detailInFlight = false;
  private resourcesInFlight = false;
  private eventsInFlight = false;
  private logsInFlight = false;
  private applicationInFlight = false;
  private initializedEnvironmentId: string | null = null;

  protected readonly canRestart = computed(() => {
    const environment = this.environment();
    return (
      environment !== null &&
      !environment.activeOperation &&
      this.actionBusy() === null &&
      (environment.status === 'Ready' || environment.status === 'Failed')
    );
  });

  protected readonly canRedeploy = this.canRestart;

  protected readonly canExtend = this.canRestart;

  protected readonly canDelete = computed(() => {
    const environment = this.environment();
    return (
      environment !== null &&
      !environment.activeOperation &&
      this.actionBusy() === null &&
      ['Pending', 'Provisioning', 'Ready', 'Failed', 'Expired'].includes(environment.status)
    );
  });

  protected readonly isRefreshingLive = computed(() => {
    switch (this.activeTab()) {
      case 'resources':
        return this.resourcesLoading();
      case 'events':
        return this.eventsLoading();
      case 'logs':
        return this.logsLoading();
    }
  });

  constructor() {
    const navigationState = globalThis.history?.state as { notice?: string } | null | undefined;
    if (navigationState?.notice) {
      this.notice.set(navigationState.notice);
    }

    if (!this.environmentId) {
      this.loading.set(false);
      this.error.set('Environment not found.');
    } else {
      this.loadDetail(true);
      const timer = setInterval(() => {
        if (!this.actionBusy()) {
          this.loadDetail(false);
          if (this.activeTab() === 'resources') {
            this.loadResources(false);
          }
        }
      }, 5_000);
      this.destroyRef.onDestroy(() => clearInterval(timer));
    }
  }

  protected loadDetail(showLoading: boolean): void {
    if (this.detailInFlight || !this.environmentId) {
      return;
    }
    this.detailInFlight = true;
    if (showLoading) {
      this.loading.set(true);
    }
    if (showLoading) {
      this.error.set(null);
    }

    this.api.getEnvironment(this.environmentId).subscribe({
      next: (environment) => {
        this.environment.set(environment);
        this.loading.set(false);
        this.detailInFlight = false;
        if (this.initializedEnvironmentId !== environment.id) {
          this.initializedEnvironmentId = environment.id;
          this.redeployVersion.set(environment.applicationVersion);
          this.loadApplication(environment.applicationId);
          this.loadResources(true);
        } else if (!this.redeployVersion()) {
          this.redeployVersion.set(environment.applicationVersion);
        }
      },
      error: (error: unknown) => {
        if (showLoading || !this.environment()) {
          this.error.set(extractApiError(error).message);
        }
        this.loading.set(false);
        this.detailInFlight = false;
      },
    });
  }

  protected loadResources(showLoading = true): void {
    if (this.resourcesInFlight || !this.environmentId) {
      return;
    }
    this.resourcesInFlight = true;
    if (showLoading) {
      this.resourcesLoading.set(true);
      this.resourcesError.set(null);
    }

    this.api.getEnvironmentResources(this.environmentId).subscribe({
      next: (resources) => {
        this.resources.set(resources);
        this.resourcesLoading.set(false);
        this.resourcesError.set(null);
        this.resourcesInFlight = false;
      },
      error: (error: unknown) => {
        this.resourcesError.set(extractApiError(error).message);
        this.resourcesLoading.set(false);
        this.resourcesInFlight = false;
      },
    });
  }

  protected loadEvents(): void {
    if (this.eventsInFlight || !this.environmentId) {
      return;
    }
    this.eventsInFlight = true;
    this.eventsLoading.set(true);
    this.eventsError.set(null);

    this.api.getEnvironmentEvents(this.environmentId).subscribe({
      next: (events) => {
        this.events.set(events);
        this.eventsLoading.set(false);
        this.eventsInFlight = false;
      },
      error: (error: unknown) => {
        this.eventsError.set(extractApiError(error).message);
        this.eventsLoading.set(false);
        this.eventsInFlight = false;
      },
    });
  }

  protected loadLogs(): void {
    if (this.logsInFlight || !this.environmentId) {
      return;
    }
    this.logsInFlight = true;
    this.logsLoading.set(true);
    this.logsError.set(null);

    const tail = Number.isFinite(this.logTailLines())
      ? Math.min(500, Math.max(1, Math.round(this.logTailLines())))
      : 200;
    this.api
      .getEnvironmentLogs(this.environmentId, {
        pod: this.logPod() || undefined,
        container: this.logContainer().trim() || undefined,
        tailLines: tail,
      })
      .subscribe({
        next: (logs) => {
          this.logs.set(logs);
          this.logsLoading.set(false);
          this.logsInFlight = false;
        },
        error: (error: unknown) => {
          this.logsError.set(extractApiError(error).message);
          this.logsLoading.set(false);
          this.logsInFlight = false;
        },
      });
  }

  protected selectTab(tab: LiveTab): void {
    this.activeTab.set(tab);
    if (tab === 'resources' && !this.resources()) {
      this.loadResources(true);
    } else if (tab === 'events' && !this.events()) {
      this.loadEvents();
    } else if (tab === 'logs' && !this.logs()) {
      this.loadLogs();
    }
  }

  protected refreshAll(): void {
    this.loadDetail(false);
    this.loadResources(false);
    this.refreshLive();
  }

  protected refreshLive(): void {
    switch (this.activeTab()) {
      case 'resources':
        this.loadResources(true);
        break;
      case 'events':
        this.loadEvents();
        break;
      case 'logs':
        this.loadLogs();
        break;
    }
  }

  protected restart(): void {
    this.runAction(
      'restart',
      this.api.restartEnvironment(this.environmentId),
      'Restart queued for the worker.',
    );
  }

  protected redeploy(): void {
    this.runAction(
      'redeploy',
      this.api.redeployEnvironment(this.environmentId, this.redeployVersion() || undefined),
      'Redeploy queued for the worker.',
    );
  }

  protected extend(): void {
    const minutes = Math.round(this.extendMinutes());
    if (!Number.isFinite(minutes) || minutes < 1) {
      this.actionError.set('Additional minutes must be at least 1.');
      return;
    }
    if (minutes > 100_000) {
      this.actionError.set('Additional minutes is too large.');
      return;
    }
    this.runAction(
      'extend',
      this.api.extendEnvironment(this.environmentId, minutes),
      `Expiration extended by ${minutes} minutes.`,
    );
  }

  protected deleteEnvironment(): void {
    this.confirmDelete.set(false);
    this.runAction(
      'delete',
      this.api.deleteEnvironment(this.environmentId),
      'Deletion queued. Cleanup runs asynchronously in the worker.',
    );
  }

  protected setTailLines(value: string): void {
    const parsed = Number.parseInt(value, 10);
    this.logTailLines.set(Number.isFinite(parsed) ? parsed : 200);
  }

  private runAction(action: string, request: Observable<unknown>, successMessage: string): void {
    if (!this.environmentId) {
      return;
    }
    this.actionBusy.set(action);
    this.actionError.set(null);
    this.notice.set(null);
    request.subscribe({
      next: () => {
        this.actionBusy.set(null);
        this.notice.set(successMessage);
        this.loadDetail(false);
        this.loadResources(false);
      },
      error: (error: unknown) => {
        this.actionBusy.set(null);
        this.actionError.set(extractApiError(error).message);
      },
    });
  }

  private loadApplication(applicationId: string): void {
    if (this.application()?.id === applicationId || this.applicationInFlight) {
      return;
    }
    this.applicationInFlight = true;
    this.api.getApplication(applicationId).subscribe({
      next: (application) => {
        this.application.set(application);
        this.applicationInFlight = false;
      },
      error: () => {
        this.applicationInFlight = false;
      },
    });
  }
}
