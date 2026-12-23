import { Injectable, signal } from '@angular/core';

export type AuthStatus = 'unknown' | 'authenticated' | 'anonymous';

@Injectable({ providedIn: 'root' })
export class AuthState {
  private readonly statusSignal = signal<AuthStatus>('unknown');
  private readonly userSignal = signal<string | null>(null);

  readonly status = this.statusSignal.asReadonly();
  readonly user = this.userSignal.asReadonly();

  markAuthenticated(user: string | null): void {
    this.statusSignal.set('authenticated');
    this.userSignal.set(user ?? 'operator');
  }

  markAnonymous(): void {
    this.statusSignal.set('anonymous');
    this.userSignal.set(null);
  }
}
