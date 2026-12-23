import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/auth/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    canActivate: [guestGuard],
    title: 'Sign in · CloudCrate',
    loadComponent: () => import('./features/login/login').then((m) => m.LoginPage),
  },
  {
    path: '',
    canActivate: [authGuard],
    loadComponent: () => import('./layout/shell').then((m) => m.Shell),
    children: [
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'dashboard',
      },
      {
        path: 'dashboard',
        title: 'Overview · CloudCrate',
        loadComponent: () => import('./features/dashboard/dashboard').then((m) => m.DashboardPage),
      },
      {
        path: 'environments',
        title: 'Environments · CloudCrate',
        loadComponent: () =>
          import('./features/environments/environments-list').then((m) => m.EnvironmentsListPage),
      },
      {
        path: 'environments/new',
        title: 'Create environment · CloudCrate',
        loadComponent: () =>
          import('./features/environments/environment-create').then((m) => m.EnvironmentCreatePage),
      },
      {
        path: 'environments/:id',
        title: 'Environment · CloudCrate',
        loadComponent: () =>
          import('./features/environments/environment-detail').then((m) => m.EnvironmentDetailPage),
      },
      {
        path: 'catalog',
        title: 'Catalog · CloudCrate',
        loadComponent: () =>
          import('./features/applications/applications').then((m) => m.ApplicationsPage),
      },
      {
        path: 'activity',
        title: 'Activity · CloudCrate',
        loadComponent: () => import('./features/activity/activity').then((m) => m.ActivityPage),
      },
      {
        path: 'system',
        title: 'System · CloudCrate',
        loadComponent: () => import('./features/system/system-info').then((m) => m.SystemInfoPage),
      },
      {
        path: '**',
        title: 'Not found · CloudCrate',
        loadComponent: () => import('./features/not-found/not-found').then((m) => m.NotFoundPage),
      },
    ],
  },
];
