import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { PlatformInfo } from '../../core/api/api.models';
import { CloudCrateApi, extractApiError } from '../../core/api/api.service';
import { EnumLabelPipe } from '../../core/ui/enum-label.pipe';
import { TimeAgoPipe } from '../../core/ui/time-ago.pipe';

@Component({
  selector: 'app-system-info-page',
  imports: [DatePipe, EnumLabelPipe, TimeAgoPipe],
  templateUrl: './system-info.html',
  styleUrl: './system-info.css',
})
export class SystemInfoPage {
  private readonly api = inject(CloudCrateApi);

  protected readonly info = signal<PlatformInfo | null>(null);
  protected readonly loading = signal(true);
  protected readonly refreshing = signal(false);
  protected readonly error = signal<string | null>(null);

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

    this.api.getInfo().subscribe({
      next: (info) => {
        this.info.set(info);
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

  protected componentTone(status: string): string {
    if (status === 'Available') {
      return 'component-available';
    }
    if (status === 'NotConfigured') {
      return 'component-unconfigured';
    }
    return 'component-unavailable';
  }
}
