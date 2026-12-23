import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Application } from '../../core/api/api.models';
import { CloudCrateApi, extractApiError } from '../../core/api/api.service';

@Component({
  selector: 'app-applications-page',
  imports: [RouterLink],
  templateUrl: './applications.html',
  styleUrl: './applications.css',
})
export class ApplicationsPage {
  private readonly api = inject(CloudCrateApi);

  protected readonly applications = signal<Application[]>([]);
  protected readonly loading = signal(true);
  protected readonly refreshing = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly query = signal('');

  protected readonly filteredApplications = computed(() => {
    const term = this.query().trim().toLowerCase();
    if (!term) {
      return this.applications();
    }
    return this.applications().filter((application) => {
      const haystack = [
        application.name,
        application.description,
        application.id,
        ...application.versions.map((version) => version.version),
      ]
        .join(' ')
        .toLowerCase();
      return haystack.includes(term);
    });
  });

  constructor() {
    this.load(true);
  }

  protected load(showLoading: boolean): void {
    if (showLoading) {
      this.loading.set(true);
    } else {
      this.refreshing.set(true);
    }
    this.error.set(null);

    this.api.getApplications().subscribe({
      next: (applications) => {
        this.applications.set(applications);
        this.loading.set(false);
        this.refreshing.set(false);
      },
      error: (error: unknown) => {
        this.error.set(extractApiError(error).message);
        this.loading.set(false);
        this.refreshing.set(false);
      },
    });
  }
}
