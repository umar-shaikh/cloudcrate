import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Dashboard } from '../../core/api/api.models';
import { CloudCrateApi, extractApiError } from '../../core/api/api.service';
import { EnumLabelPipe } from '../../core/ui/enum-label.pipe';
import { TimeAgoPipe } from '../../core/ui/time-ago.pipe';

@Component({
  selector: 'app-dashboard-page',
  imports: [RouterLink, EnumLabelPipe, TimeAgoPipe],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.css',
})
export class DashboardPage {
  private readonly api = inject(CloudCrateApi);
  private readonly destroyRef = inject(DestroyRef);
  private inFlight = false;

  protected readonly dashboard = signal<Dashboard | null>(null);
  protected readonly loading = signal(true);
  protected readonly refreshing = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly statusBars = computed(() =>
    (this.dashboard()?.statusDistribution ?? [])
      .filter((entry) => entry.count > 0)
      .map((entry) => ({
        ...entry,
        percent: this.percent(entry.count),
      })),
  );

  constructor() {
    this.load(true);
    const timer = setInterval(() => this.load(false), 10_000);
    this.destroyRef.onDestroy(() => clearInterval(timer));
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

    this.api.getDashboard().subscribe({
      next: (dashboard) => {
        this.dashboard.set(dashboard);
        this.loading.set(false);
        this.refreshing.set(false);
        this.inFlight = false;
      },
      error: (error: unknown) => {
        if (showLoading || !this.dashboard()) {
          this.error.set(extractApiError(error).message);
        }
        this.loading.set(false);
        this.refreshing.set(false);
        this.inFlight = false;
      },
    });
  }

  private percent(count: number): number {
    const total = this.dashboard()?.totalEnvironments ?? 0;
    if (total <= 0) {
      return 0;
    }
    return Math.round((count / total) * 100);
  }
}
