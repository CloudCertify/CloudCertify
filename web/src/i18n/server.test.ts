import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('server-only', () => ({}));
const request = vi.hoisted(() => ({
  cookie: vi.fn(),
  header: vi.fn()
}));
vi.mock('next/headers', () => ({
  cookies: async () => ({ get: request.cookie }),
  headers: async () => ({ get: request.header })
}));

import { getRequestLanguage, resolveRequestLanguage } from './server';

describe('request language', () => {
  beforeEach(() => vi.resetAllMocks());

  it('takes the supported language the browser weighs highest', () => {
    expect(resolveRequestLanguage(undefined, 'fr, en;q=0.2, pt-PT;q=0.9')).toBe('pt-BR');
  });

  it('keeps successive requests isolated, defaulting to English when nothing matches', async () => {
    request.cookie
      .mockReturnValueOnce({ value: 'pt-BR' })
      .mockReturnValueOnce(undefined)
      .mockReturnValueOnce({ value: 'invalid' });
    request.header.mockReturnValueOnce('en-US').mockReturnValueOnce('en-US').mockReturnValueOnce('fr;q=1, de, pt;q=0');
    expect(await getRequestLanguage()).toBe('pt-BR');
    expect(await getRequestLanguage()).toBe('en-US');
    expect(await getRequestLanguage()).toBe('en-US');
    expect(request.header).toHaveBeenCalledWith('accept-language');
  });
});
