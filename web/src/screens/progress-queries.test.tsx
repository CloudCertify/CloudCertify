import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AxiosError, type InternalAxiosRequestConfig } from 'axios';
import { ProgressPage } from './progress';
import { AuthProvider } from '@/auth/context';
import { clearToken, setToken } from '@/auth/token';
import { useAuth } from '@/auth/use-auth';
import { apiClient } from '@/http/axios-instance';
import type { MeDto, ProgressDto, QuizDto } from '@/http/generated/api.schemas';
import { LanguageProvider } from '@/i18n/context';
import { setCurrentLanguage } from '@/i18n/language';
import { en } from '@/i18n/messages/en';
import { pt } from '@/i18n/messages/pt';
import { useI18n } from '@/i18n/use-i18n';

const me: MeDto = { id: 1, displayName: 'Ada', email: 'ada@example.com' };
const quizzes: QuizDto[] = [{ id: 7, title: 'Cloud Practitioner', drills: [] }, { id: 8, title: 'AI Practitioner', drills: [] }];
const progress: ProgressDto = { domains: [], trend: [], finishedExams: 0, finishedDrills: 3, lead: null };

type Reply = { status: number; data?: unknown };

function Controls() {
  const { logout, user } = useAuth();
  const { setLanguage } = useI18n();
  return (
    <>
      <output aria-label='user'>{user?.displayName ?? 'nobody'}</output>
      <button onClick={logout}>probe sign out</button>
      <button onClick={() => setLanguage('pt-BR')}>probe portuguese</button>
    </>
  );
}

/** The real generated client and hooks: only the network under axios is faked. */
describe('ProgressPage queries', () => {
  const previousAdapter = apiClient.defaults.adapter;
  let replies: Record<string, Reply>;
  let requests: InternalAxiosRequestConfig[];

  const requested = (url: string, language = 'en-US') =>
    requests.filter(r => r.url === url && r.headers.get('Accept-Language') === language).length;

  beforeEach(() => {
    setCurrentLanguage('en-US');
    const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 3600 }));
    setToken(`e30.${payload}.sig`);
    requests = [];
    replies = {
      '/me': { status: 200, data: me },
      '/me/progress': { status: 200, data: quizzes },
      '/me/progress/7': { status: 200, data: progress },
      '/me/progress/8': { status: 200, data: { ...progress, finishedDrills: 5 } }
    };
    apiClient.defaults.adapter = async config => {
      requests.push(config);
      const { status, data } = replies[config.url ?? ''] ?? { status: 404 };
      const response = { status, data, statusText: '', headers: {}, config };
      if (status >= 400) throw new AxiosError('failed', undefined, config, undefined, response);
      return response;
    };
  });

  afterEach(() => {
    apiClient.defaults.adapter = previousAdapter;
    clearToken();
  });

  // Sign-out clears private data by these keys (auth/context.tsx), so they are part of the contract.
  const cachedKeys = (queryClient: QueryClient) =>
    queryClient.getQueryCache().getAll().filter(q => q.state.data !== undefined).map(q => q.queryKey).sort();

  function renderPage() {
    const queryClient = new QueryClient();
    render(
      <QueryClientProvider client={queryClient}>
        <LanguageProvider>
          <AuthProvider><Controls /><ProgressPage /></AuthProvider>
        </LanguageProvider>
      </QueryClientProvider>
    );
    return queryClient;
  }

  it('loads the first Quiz, then the one picked, and drops private data on sign-out', async () => {
    const queryClient = renderPage();
    expect(await screen.findByText(en.common.loading)).toBeInTheDocument();
    expect(await screen.findByText(en.progress.finishedDrills(3))).toBeInTheDocument();
    await waitFor(() => expect(screen.getByLabelText('user')).toHaveTextContent('Ada'));
    expect(requests.map(r => r.url).sort()).toEqual(['/me', '/me/progress', '/me/progress/7']);

    fireEvent.change(screen.getByLabelText(en.progress.quizSelector), { target: { value: '8' } });
    expect(await screen.findByText(en.progress.finishedDrills(5))).toBeInTheDocument();
    expect(cachedKeys(queryClient)).toEqual([
      ['/me'], ['/me/progress'], ['/me/progress/7'], ['/me/progress/8']
    ]);

    const sent = requests.length;
    fireEvent.click(screen.getByText('probe sign out'));
    expect(await screen.findByText(en.progress.signInTitle)).toBeInTheDocument();
    expect(screen.getByLabelText('user')).toHaveTextContent('nobody');
    expect(cachedKeys(queryClient)).toEqual([]);
    expect(requests).toHaveLength(sent);
  });

  it('fetches everything on screen again when the language changes', async () => {
    renderPage();
    await screen.findByText(en.progress.finishedDrills(3));
    await waitFor(() => expect(screen.getByLabelText('user')).toHaveTextContent('Ada'));
    replies['/me/progress/7'] = { status: 200, data: { ...progress, finishedDrills: 4 } };
    fireEvent.click(screen.getByText('probe portuguese'));
    expect(await screen.findByText(pt.progress.finishedDrills(4))).toBeInTheDocument();
    for (const url of ['/me', '/me/progress', '/me/progress/7']) {
      expect(requested(url, 'pt-BR')).toBe(1);
    }
  });

  it.each([
    ['/me/progress', en.progress.loadErrorBody],
    ['/me/progress/7', en.progress.detailErrorBody]
  ])('shows a failed %s once and recovers on retry', async (url, message) => {
    const ok = replies[url]!;
    replies[url] = { status: 500 };
    renderPage();
    expect(await screen.findByText(message)).toBeInTheDocument();
    expect(requested(url)).toBe(1);
    replies[url] = ok;
    fireEvent.click(screen.getByRole('button', { name: en.common.tryAgain }));
    expect(await screen.findByText(en.progress.finishedDrills(3))).toBeInTheDocument();
    expect(requested(url)).toBe(2);
  });

  it('never asks for a Quiz when the history is empty', async () => {
    replies['/me/progress'] = { status: 200, data: [] };
    renderPage();
    expect(await screen.findByText(en.progress.emptyTitle)).toBeInTheDocument();
    expect(requests.filter(r => r.url?.startsWith('/me/progress/'))).toEqual([]);
  });

  it('gates the page when the session is rejected', async () => {
    replies['/me/progress'] = { status: 401 };
    renderPage();
    await waitFor(() => expect(requested('/me/progress')).toBe(1));
    expect(await screen.findByText(en.progress.signInTitle)).toBeInTheDocument();
  });
});
