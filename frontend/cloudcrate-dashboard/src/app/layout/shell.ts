import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { extractApiError } from '../core/api/api.service';
import { AuthService } from '../core/auth/auth.service';
import { ThemeService } from '../core/ui/theme.service';

interface NavItem {
  path: string;
  label: string;
  icon: string;
  exact: boolean;
}

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './shell.html',
  styleUrl: './shell.css',
})
export class Shell {
  protected readonly auth = inject(AuthService);
  protected readonly theme = inject(ThemeService);
  private readonly router = inject(Router);

  protected readonly navOpen = signal(false);
  protected readonly loggingOut = signal(false);
  protected readonly logoutError = signal<string | null>(null);

  protected readonly navItems: NavItem[] = [
    { path: '/dashboard', label: 'Overview', icon: 'overview', exact: true },
    { path: '/environments', label: 'Environments', icon: 'environments', exact: false },
    { path: '/catalog', label: 'Catalog', icon: 'catalog', exact: false },
    { path: '/activity', label: 'Activity', icon: 'activity', exact: false },
    { path: '/system', label: 'System', icon: 'system', exact: false },
  ];

  protected closeNav(): void {
    this.navOpen.set(false);
  }

  protected logout(): void {
    this.loggingOut.set(true);
    this.logoutError.set(null);
    this.auth.logout().subscribe({
      next: () => {
        this.loggingOut.set(false);
        void this.router.navigate(['/login']);
      },
      error: (error: unknown) => {
        this.loggingOut.set(false);
        this.logoutError.set(extractApiError(error).message);
      },
    });
  }
}
