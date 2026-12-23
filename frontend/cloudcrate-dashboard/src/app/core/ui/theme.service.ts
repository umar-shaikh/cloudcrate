import { Injectable, signal } from '@angular/core';

export type Theme = 'dark' | 'light';

const STORAGE_KEY = 'cloudcrate.theme';
const META_THEME_COLORS: Record<Theme, string> = {
  dark: '#070b14',
  light: '#f4f7fb',
};

function isTheme(value: string | null): value is Theme {
  return value === 'dark' || value === 'light';
}

export function readInitialTheme(): Theme {
  if (typeof window === 'undefined') {
    return 'dark';
  }

  try {
    const stored = window.localStorage.getItem(STORAGE_KEY);
    if (isTheme(stored)) {
      return stored;
    }
  } catch {
    // Storage can be unavailable in locked-down browser contexts.
  }

  return 'dark';
}

export function applyTheme(theme: Theme): void {
  if (typeof document === 'undefined') {
    return;
  }

  document.documentElement.dataset['theme'] = theme;
  document
    .querySelector('meta[name="theme-color"]')
    ?.setAttribute('content', META_THEME_COLORS[theme]);
}

export function initializeTheme(): void {
  applyTheme(readInitialTheme());
}

@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly current = signal<Theme>(readInitialTheme());

  readonly theme = this.current.asReadonly();

  constructor() {
    applyTheme(this.current());
  }

  toggle(): void {
    this.set(this.current() === 'dark' ? 'light' : 'dark');
  }

  set(theme: Theme): void {
    this.current.set(theme);
    applyTheme(theme);

    try {
      window.localStorage.setItem(STORAGE_KEY, theme);
    } catch {
      // The selected theme still applies for the current session.
    }
  }
}
