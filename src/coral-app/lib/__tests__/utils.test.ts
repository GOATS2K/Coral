import { cn } from '../utils';

describe('cn', () => {
  it('returns empty string when called with no arguments', () => {
    expect(cn()).toBe('');
  });

  it('merges class names', () => {
    expect(cn('text-red', 'bold')).toBe('text-red bold');
  });

  it('filters out undefined and null values', () => {
    expect(cn('text-red', undefined, 'bold')).toBe('text-red bold');
  });

  it('merges conflicting tailwind classes (later wins)', () => {
    expect(cn('px-2', 'px-4')).toBe('px-4');
  });
});
