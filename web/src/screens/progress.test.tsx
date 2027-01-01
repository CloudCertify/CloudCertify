import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, screen, waitFor } from '@testing-library/react';
import { renderToString } from 'react-dom/server';
import { hydrateRoot, type Root } from 'react-dom/client';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AxiosError } from 'axios';
import { AuthProvider } from '@/auth/context';
import { getToken, setToken } from '@/auth/token';
import { apiClient } from '@/http/axios-instance';
import { LanguageProvider } from '@/i18n/context';
import { setCurrentLanguage } from '@/i18n/language';
import { en } from '@/i18n/messages/en';
import { ProgressPage } from './progress';

function makeJwt(expiresInSeconds: number): string {
  const encode = (value: object) => btoa(JSON.stringify(value)).replace(/\+/g, '-').replace(/\//g, '_');
  return `${encode({ alg: 'HS256' })}.${encode({ exp: Math.floor(Date.now() / 1000) + expiresInSeconds })}.sig`;
}

describe('ProgressPage on a hard load', () => {
  const previousAdapter = apiClient.defaults.adapter;
  let requests: string[];
  let status: number;
  let container: HTMLDivElement;
  let root: Root | undefined;

  beforeEach(() => {
    setCurrentLanguage('en-US');
    requests = [];
    status = 200;
    apiClient.defaults.adapter = async config => {
      requests.push(config.url ?? '');
      const response = { data: config.url === '/me/progress' ? [] : {}, status, statusText: '', headers: {}, config };
      if (status !== 200) throw new AxiosError('request failed', undefined, config, null, response);
      return response;
    };
  });

  afterEach(async () => {
    await act(async () => root?.unmount());
    root = undefined;
    container.remove();
    apiClient.defaults.adapter = previousAdapter;
  });

  /** Server-renders the page, hydrates it, and returns the text of everything React added since. */
  async function hardLoad() {
    const element = (
      <QueryClientProvider client={new QueryClient()}>
        <LanguageProvider><AuthProvider><ProgressPage /></AuthProvider></LanguageProvider>
      </QueryClientProvider>
    );
    container = document.createElement('div');
    container.innerHTML = renderToString(element);
    document.body.append(container);
    // Auth cannot be known on the server, so every visitor starts on the loading state.
    expect(screen.getByRole('status')).toHaveTextContent(en.common.loading);
    expect(screen.queryByText(en.progress.signInTitle)).not.toBeInTheDocument();

    const added: string[] = [];
    const observer = new MutationObserver(records => {
      for (const { addedNodes } of records) addedNodes.forEach(node => added.push(node.textContent ?? ''));
    });
    observer.observe(container, { childList: true, subtree: true });
    const recover = vi.fn();
    await act(async () => { root = hydrateRoot(container, element, { onRecoverableError: recover }); });
    expect(recover).not.toHaveBeenCalled();
    return added;
  }

  it('takes a signed-in User from loading to their Progress without the sign-in screen', async () => {
    setToken(makeJwt(3600));
    const added = await hardLoad();

    expect(await screen.findByText(en.progress.emptyTitle)).toBeVisible();
    expect(requests).toContain('/me/progress');
    expect(added.join()).toContain(en.progress.emptyTitle);
    expect(added.join()).not.toContain(en.progress.signInTitle);
  });

  it.each([
    ['signed out', null],
    ['holding an expired token', makeJwt(-60)]
  ])('takes a visitor %s to the sign-in screen without private requests', async (_, token) => {
    if (token) setToken(token);
    await hardLoad();

    expect(screen.getByText(en.progress.signInTitle)).toBeVisible();
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
    expect(getToken()).toBeNull();
    expect(requests).toEqual([]);
  });

  it('falls back to the sign-in screen when the API rejects the token', async () => {
    setToken(makeJwt(3600));
    status = 401;
    await hardLoad();

    await waitFor(() => expect(screen.getByText(en.progress.signInTitle)).toBeVisible());
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
    expect(getToken()).toBeNull();
  });
});
