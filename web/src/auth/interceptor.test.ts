import { beforeAll, describe, expect, it } from 'vitest';
import axios, { AxiosError } from 'axios';
import type { AxiosResponse, InternalAxiosRequestConfig } from 'axios';
import { apiClient } from '@/http/axios-instance';
import { registerAuthInterceptor } from './interceptor';
import { getToken, setToken } from './token';

function makeJwt(payload: object): string {
  const b64 = (obj: object) =>
    btoa(JSON.stringify(obj)).replace(/\+/g, '-').replace(/\//g, '_');
  return `${b64({ alg: 'HS256' })}.${b64(payload)}.sig`;
}

// Runs the registered request interceptors against a config, like axios does
// before dispatching, without any network involved.
async function runRequestInterceptors(): Promise<InternalAxiosRequestConfig> {
  let config = {
    headers: new axios.AxiosHeaders(),
    url: 'https://api.example/quiz'
  } as InternalAxiosRequestConfig;
  const handlers: Array<{
    fulfilled?: (c: InternalAxiosRequestConfig) => InternalAxiosRequestConfig;
  }> = [];
  (
    apiClient.interceptors.request as unknown as {
      forEach: (fn: (h: never) => void) => void;
    }
  ).forEach(h => handlers.push(h as never));
  for (const h of handlers) {
    if (h.fulfilled) config = await h.fulfilled(config);
  }
  return config;
}

beforeAll(() => {
  registerAuthInterceptor();
});

describe('auth interceptor', () => {
  it('sends no header and drops the token when expired', async () => {
    setToken(makeJwt({ exp: Math.floor(Date.now() / 1000) - 3600 }));
    const config = await runRequestInterceptors();
    expect(config.headers.get('Authorization')).toBeFalsy();
    expect(localStorage.getItem('cloudcertify:token')).toBeNull();
  });

  it('drops the session when the API answers 401', async () => {
    setToken(makeJwt({ exp: Math.floor(Date.now() / 1000) + 3600 }));
    const unauthorized = new AxiosError('Unauthorized', undefined, undefined, undefined, {
      status: 401
    } as AxiosResponse);
    await expect(
      apiClient.get('/me', { adapter: () => Promise.reject(unauthorized) })
    ).rejects.toBe(unauthorized);
    expect(getToken()).toBeNull();
  });
});
