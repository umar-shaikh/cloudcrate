import { Pipe, PipeTransform } from '@angular/core';

@Pipe({ name: 'timeAgo' })
export class TimeAgoPipe implements PipeTransform {
  transform(value: string | null | undefined): string {
    if (!value) {
      return '—';
    }
    const timestamp = new Date(value).getTime();
    if (Number.isNaN(timestamp)) {
      return '—';
    }

    const deltaMs = timestamp - Date.now();
    const future = deltaMs > 0;
    const seconds = Math.round(Math.abs(deltaMs) / 1000);
    if (seconds < 45) {
      return future ? 'in a moment' : 'just now';
    }

    const minutes = Math.round(seconds / 60);
    if (minutes < 60) {
      return future ? `in ${minutes}m` : `${minutes}m ago`;
    }

    const hours = Math.round(minutes / 60);
    if (hours < 24) {
      return future ? `in ${hours}h` : `${hours}h ago`;
    }

    const days = Math.round(hours / 24);
    return future ? `in ${days}d` : `${days}d ago`;
  }
}
