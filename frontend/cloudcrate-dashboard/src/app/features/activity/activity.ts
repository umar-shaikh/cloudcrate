import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ActivityItem, ActivityType, PagedResult } from '../../core/api/api.models';
import { CloudCrateApi, extractApiError } from '../../core/api/api.service';
import { EnumLabelPipe } from '../../core/ui/enum-label.pipe';
import { TimeAgoPipe } from '../../core/ui/time-ago.pipe';

const ACTIVITY_TYPES: ActivityType[] = [
  'Created',
  'ProvisioningStarted',
  'ProvisioningSucceeded',
  'ProvisioningFailed',
  'BecameUnhealthy',
  'Recovered',
  'Restarted',
  'Redeployed',
  'Extended',
  'DeletionRequested',
  'Expired',
  'CleanupSucceeded',
  'CleanupFailed',
  'ManualDelete',
];

@Component({
  selector: 'app-activity-page',
  imports: [RouterLink, FormsModule, DatePipe, EnumLabelPipe, TimeAgoPipe],
  templateUrl: './activity.html',
  styleUrl: './activity.css',
})
export class ActivityPage {
  private readonly api = inject(CloudCrateApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private inFlight = false;

  protected readonly types = ACTIVITY_TYPES;
  protected readonly items = signal<ActivityItem[]>([]);
  protected readonly result = signal<PagedResult<ActivityItem> | null>(null);
  protected readonly loading = signal(true);
  protected readonly refreshing = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly type = signal<ActivityType | ''>('');
  protected readonly environmentId = signal('');
  protected readonly environmentName = signal<string | null>(null);
  protected readonly page = signal(1);
  protected readonly pageSize = 25;

  constructor() {
    const query = this.route.snapshot.queryParamMap;
    const requestedType = query.get('type');
    if (requestedType && ACTIVITY_TYPES.includes(requestedType as ActivityType)) {
      this.type.set(requestedType as ActivityType);
    }
    const requestedEnvironment = query.get('environmentId') ?? '';
    this.environmentId.set(requestedEnvironment);
    if (requestedEnvironment) {
      this.loadEnvironmentName(requestedEnvironment);
    }
    const requestedPage = Number(query.get('page') ?? '1');
    this.page.set(Number.isInteger(requestedPage) && requestedPage > 0 ? requestedPage : 1);
    this.load(true);
  }

  protected onTypeChange(value: ActivityType | ''): void {
    this.type.set(value);
    this.page.set(1);
    this.load(true);
  }

  protected clearEnvironmentFilter(): void {
    this.environmentId.set('');
    this.environmentName.set(null);
    this.page.set(1);
    void this.router.navigate(['/activity']);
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
      .getActivity({
        type: this.type(),
        environmentId: this.environmentId() || undefined,
        page: this.page(),
        pageSize: this.pageSize,
      })
      .subscribe({
        next: (result) => {
          this.result.set(result);
          this.items.set(result.items);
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

  private loadEnvironmentName(id: string): void {
    this.api.getEnvironment(id).subscribe({
      next: (environment) => this.environmentName.set(environment.name),
      error: () => this.environmentName.set(null),
    });
  }
}
