import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ThemeService, initializeTheme } from './theme.service';

describe('ThemeService', () => {
  beforeEach(() => {
    window.localStorage.clear();
    delete document.documentElement.dataset['theme'];
  });

  afterEach(() => {
    window.localStorage.clear();
    delete document.documentElement.dataset['theme'];
  });

  it('defaults to dark mode and applies the theme attribute', () => {
    const service = new ThemeService();

    expect(service.theme()).toBe('dark');
    expect(document.documentElement.dataset['theme']).toBe('dark');
  });

  it('toggles themes, applies them and persists the choice', () => {
    const service = new ThemeService();

    service.toggle();

    expect(service.theme()).toBe('light');
    expect(document.documentElement.dataset['theme']).toBe('light');
    expect(window.localStorage.getItem('cloudcrate.theme')).toBe('light');

    service.toggle();

    expect(service.theme()).toBe('dark');
    expect(document.documentElement.dataset['theme']).toBe('dark');
    expect(window.localStorage.getItem('cloudcrate.theme')).toBe('dark');
  });

  it('restores the saved theme before the app renders', () => {
    window.localStorage.setItem('cloudcrate.theme', 'light');

    initializeTheme();

    expect(document.documentElement.dataset['theme']).toBe('light');
    expect(new ThemeService().theme()).toBe('light');
  });
});
