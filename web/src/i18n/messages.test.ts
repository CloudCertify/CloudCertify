import { describe, expect, it } from 'vitest';
import { en } from './messages/en';
import { pt } from './messages/pt';

function shape(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(shape);
  if (value !== null && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([key, child]) => [key, shape(child)]));
  }
  if (typeof value === 'string') expect(value.trim()).not.toBe('');
  return typeof value;
}

describe('message dictionaries', () => {
  it('keeps keys, leaf types and translated list lengths in parity', () => {
    expect(shape(pt)).toEqual(shape(en));
  });
});
