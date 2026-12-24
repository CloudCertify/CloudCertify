import { describe, expect, it, vi } from 'vitest';
import {
  API_BASE_URL,
  buildLoginUrl,
  getValidToken,
  isTokenExpired,
  parseTokenFromFragment,
  sanitizeReturnTo,
  setToken
} from './token';

function makeJwt(payload: object): string {
  const b64 = (obj: object) =>
    btoa(JSON.stringify(obj)).replace(/\+/g, '-').replace(/\//g, '_');
  return `${b64({ alg: 'HS256', typ: 'JWT' })}.${b64(payload)}.signature`;
}

const futureExp = Math.floor(Date.now() / 1000) + 3600;

describe('isTokenExpired', () => {
  it('rejects a token without exp', () => {
    expect(isTokenExpired(makeJwt({ sub: '1' }))).toBe(true);
  });

  it('rejects malformed tokens', () => {
    expect(isTokenExpired('not-a-jwt')).toBe(true);
    expect(isTokenExpired('a.%%%.c')).toBe(true);
  });
});

describe('getValidToken', () => {
  it('never reads a browser token on the server', () => {
    setToken(makeJwt({ exp: futureExp }));
    const read = vi.spyOn(Storage.prototype, 'getItem');
    vi.stubGlobal('window', undefined);
    try {
      expect(getValidToken()).toBeNull();
      expect(read).not.toHaveBeenCalled();
    } finally {
      vi.unstubAllGlobals();
      read.mockRestore();
    }
  });
});

describe('buildLoginUrl', () => {
  it('builds the provider login URL with returnTo', () => {
    const url = buildLoginUrl('google', 'https://app.example/auth/callback');
    expect(url).toBe(
      `${API_BASE_URL}/auth/google/login?returnTo=${encodeURIComponent(
        'https://app.example/auth/callback'
      )}`
    );
  });

  it('omits returnTo when absent', () => {
    expect(buildLoginUrl('github')).toBe(`${API_BASE_URL}/auth/github/login`);
  });
});

describe('parseTokenFromFragment', () => {
  it('returns null for a missing token', () => {
    expect(parseTokenFromFragment('')).toBeNull();
    expect(parseTokenFromFragment('#other=1')).toBeNull();
    expect(parseTokenFromFragment('#token=')).toBeNull();
  });
});

describe('sanitizeReturnTo', () => {
  it('rejects absolute and protocol-relative URLs', () => {
    expect(sanitizeReturnTo('https://evil.example')).toBeNull();
    expect(sanitizeReturnTo('//evil.example')).toBeNull();
    expect(sanitizeReturnTo(null)).toBeNull();
  });
});
