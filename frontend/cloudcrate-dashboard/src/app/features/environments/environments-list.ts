import { DatePipe } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  Application,
  EnvironmentStatus,
  EnvironmentSummary,
  PagedResult,
} from '../../core/api/api.models';
import { CloudCrateApi, extractApiError } from '../../core/api/api.service';
import { EnumLabelPipe } from '../../core/ui/enum-label.pipe';
import { TimeAgoPipe } from '../../core/ui/time-ago.pipe';

const STATUS_OPTIONS: EnvironmentStatus[] = [
  'Pending',
  'Provisioning',
  'Ready',
  'Failed',
  'Deleting',
  'Deleted',
  'Expired',
];

@Component({
  selector: 'app-environments-list-page',
  imports: [RouterLink, FormsModule, DatePipe, EnumLabelPipe, TimeAgoPipe],
  templateUrl: './environments-list.html',
  styleUrl: './environments-list.css',
})
export class EnvironmentsListPage {
  private readonly api = inject(CloudCrateApi);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private inFlight = false;

  protected readonly statusOptions = STATUS_OPTIONS;
  protected readonly environments = signal<EnvironmentSummary[]>([]);
  protected readonly applications = signal<Application[]>([]);
  protected readonly result = signal<PagedResult<EnvironmentSummary> | null>(null);
  protected readonly loading = signal(true);
  protected readonly refreshing = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly search = signal('');
  protected readonly status = signal<EnvironmentStatus | ''>('');
  protected readonly applicationId = signal('');
  protected readonly page = signal(1);
  protected readonly pageSize = 20;

  protected readonly hasFilters = computed(
    () => this.search().trim().length > 0 || this.status() !== '' || this.applicationId() !== '',
  );

  constructor() {
    const query = this.route.snapshot.queryParamMap;
    const requestedStatus = query.get('status');
    if (requestedStatus && STATUS_OPTIONS.includes(requestedStatus as EnvironmentStatus)) {
      this.status.set(requestedStatus as EnvironmentStatus);
    }
    this.search.set(query.get('search') ?? '');
    this.applicationId.set(query.get('applicationId') ?? '');
    const requestedPage = Number(query.get('page') ?? '1');
    this.page.set(Number.isInteger(requestedPage) && requestedPage > 0 ? requestedPage : 1);

    this.loadApplications();
    this.load(true);
    const timer = setInterval(() => this.load(false), 10_000);
    this.destroyRef.onDestroy(() => clearInterval(timer));
  }

  protected applyFilters(): void {
    this.page.set(1);
    this.load(true);
  }

  protected resetFilters(): void {
    this.search.set('');
    this.status.set('');
    this.applicationId.set('');
    this.page.set(1);
    this.load(true);
  }

  protected onStatusChange(value: EnvironmentStatus | ''): void {
    this.status.set(value);
    this.page.set(1);
    this.load(true);
  }

  protected onApplicationChange(value: string): void {
    this.applicationId.set(value);
    this.page.set(1);
    this.load(true);
  }

  protected goToPage(page: number): void {
    const totalPages = this.result()?.totalPages ?? 1;
    if (page < 1 || page > totalPages || page === this.page()) {
      return;
    }
    this.page.set(page);
    this.load(true);
  }

  protected load(showLoading: boolean): void {
    if (this.inFlight) {
      return;
    }
    this.inFlight = true;
    if (showLoading) {
      this.loading.set(true);
    } else {
      this.refreshing.set(true);
    }
    this.error.set(null);

    this.api
      .getEnvironments({
        search: this.search(),
        status: this.status(),
        applicationId: this.applicationId() || undefined,
        page: this.page(),
        pageSize: this.pageSize,
      })
      .subscribe({
        next: (result) => {
          this.result.set(result);
          this.environments.set(result.items);
          this.loading.set(false);
          this.refreshing.set(false);
          this.inFlight = false;
        },
        error: (error: unknown) => {
          if (showLoading) {
            this.error.set(extractApiError(error).message);
          }
          this.loading.set(false);
          this.refreshing.set(false);
          this.inFlight = false;
        },
      });
  }

  private loadApplications(): void {
    this.api.getApplications().subscribe({
      next: (applications) => this.applications.set(applications),
      error: () => this.applications.set([]),
    });
  }
}
