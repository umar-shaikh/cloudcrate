import { afterEach, describe, expect, it, vi } from 'vitest';
import { EnumLabelPipe } from './enum-label.pipe';
import { TimeAgoPipe } from './time-ago.pipe';

describe('EnumLabelPipe', () => {
  const pipe = new EnumLabelPipe();

  it('uses readable overrides for known enum values', () => {
    expect(pipe.transform('KubernetesApiUnavailable')).toBe('Kubernetes API unavailable');
    expect(pipe.transform('ManualDelete')).toBe('Manual delete');
  });

  it('splits other PascalCase values', () => {
    expect(pipe.transform('Provisioning')).toBe('Provisioning');
    expect(pipe.transform('SomeNewValue')).toBe('Some New Value');
  });

  it('renders an em dash for empty values', () => {
    expect(pipe.transform(null)).toBe('—');
    expect(pipe.transform('')).toBe('—');
  });
});

describe('TimeAgoPipe', () => {
  const pipe = new TimeAgoPipe();

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('formats past and future timestamps', () => {
    const now = Date.UTC(2026, 0, 1, 12, 0, 0);
    vi.spyOn(Date, 'now').mockReturnValue(now);

    expect(pipe.transform(new Date(now - 10_000).toISOString())).toBe('just now');
    expect(pipe.transform(new Date(now - 5 * 60_000).toISOString())).toBe('5m ago');
    expect(pipe.transform(new Date(now - 3 * 3_600_000).toISOString())).toBe('3h ago');
    expect(pipe.transform(new Date(now + 2 * 86_400_000).toISOString())).toBe('in 2d');
  });

  it('returns an em dash for missing or invalid values', () => {
    expect(pipe.transform(null)).toBe('—');
    expect(pipe.transform('not-a-date')).toBe('—');
  });
});
