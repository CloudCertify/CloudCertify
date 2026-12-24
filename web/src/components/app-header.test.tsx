import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AuthProvider } from '@/auth/context';
import { clearToken, setToken } from '@/auth/token';
import { LanguageProvider } from '@/i18n/context';
import { LANGUAGE_STORAGE_KEY, setCurrentLanguage } from '@/i18n/language';
import { AppHeader } from './app-header';

const me = vi.hoisted(() => ({
  data: {
    data: {
      id: 7,
      displayName: 'Ada Lovelace',
      email: 'ada@example.com',
      avatarUrl: null
    }
  }
}));

vi.mock('@/http/generated/api', () => ({
  useGetMe: () => me,
  getGetMeQueryKey: () => ['/me']
}));

function makeJwt(payload: object): string {
  const encode = (value: object) =>
    btoa(JSON.stringify(value)).replace(/\+/g, '-').replace(/\//g, '_');
  return `${encode({ alg: 'HS256' })}.${encode(payload)}.sig`;
}

function renderHeader({
  authenticated = false,
  languageLocked
}: {
  authenticated?: boolean;
  languageLocked?: boolean;
} = {}) {
  if (authenticated) {
    setToken(makeJwt({ exp: Math.floor(Date.now() / 1000) + 3600 }));
  }

  const result = render(
    <QueryClientProvider client={new QueryClient()}>
      <LanguageProvider>
        <AuthProvider>
          <AppHeader
            languageLocked={languageLocked}
            anonymousActions={<a href='/dashboard'>Dashboard</a>}
            links={[{ href: '#certifications', label: 'Certifications' }]}
          />
        </AuthProvider>
      </LanguageProvider>
    </QueryClientProvider>
  );

  return result;
}

function openMenu() {
  const trigger = screen.getByRole('button', {
    name: /profile menu for Ada Lovelace|menu do perfil de Ada Lovelace/i
  });
  fireEvent.keyDown(trigger, { key: 'Enter' });
  return trigger;
}

beforeEach(() => {
  clearToken();
  setCurrentLanguage('en-US');
});

describe('AppHeader', () => {
  it('changes language without closing the profile menu', () => {
    renderHeader({ authenticated: true });
    const trigger = openMenu();

    fireEvent.click(screen.getByRole('menuitemradio', { name: 'PT: Português' }));

    expect(localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe('pt-BR');
    expect(trigger).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByRole('menuitem', { name: 'Progresso' })).toBeVisible();
    expect(within(screen.getByRole('menu')).getByText('Ada Lovelace')).toBeVisible();
  });

  it('collapses authenticated account controls into a profile menu', () => {
    renderHeader({ authenticated: true });

    const trigger = screen.getByRole('button', {
      name: 'Profile menu for Ada Lovelace'
    });
    expect(trigger).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('group', { name: 'Change language' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Dashboard' })).not.toBeInTheDocument();

    fireEvent.keyDown(trigger, { key: 'Enter' });

    expect(trigger).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByText('Ada Lovelace')).toBeVisible();
    expect(screen.getByText('ada@example.com')).toBeVisible();
    expect(screen.getByRole('menuitem', { name: 'Dashboard' })).toHaveAttribute(
      'href',
      '/dashboard'
    );
    expect(screen.getByRole('menuitem', { name: 'Progress' })).toHaveAttribute(
      'href',
      '/progress'
    );
    expect(screen.getByRole('menuitem', { name: 'Log out' })).toBeVisible();
  });

  it('locks language controls both standalone and inside the profile menu', () => {
    const { unmount } = renderHeader({ languageLocked: true });
    expect(screen.getByRole('button', { name: 'PT: Português' })).toBeDisabled();
    unmount();

    renderHeader({ authenticated: true, languageLocked: true });
    openMenu();
    expect(
      screen.getByRole('menuitemradio', { name: 'PT: Português' })
    ).toHaveAttribute('aria-disabled', 'true');
    expect(screen.getByRole('group', { name: 'Change language' })).toHaveAttribute(
      'title',
      expect.stringContaining('fixed for this attempt')
    );
  });

  it('ends the session from the profile menu', async () => {
    renderHeader({ authenticated: true });
    openMenu();
    fireEvent.click(screen.getByRole('menuitem', { name: 'Log out' }));

    await waitFor(() =>
      expect(screen.queryByRole('button', { name: /profile menu/i })).not.toBeInTheDocument()
    );
    expect(screen.getByRole('group', { name: 'Change language' })).toBeVisible();
  });

  describe('mobile sidebar', () => {
    function openSidebar() {
      fireEvent.click(screen.getByRole('button', { name: 'Open menu' }));
      return within(screen.getByRole('dialog', { name: 'Menu' }));
    }

    it('lists section links and anonymous actions, and switches the language, when anonymous', () => {
      renderHeader();
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
      const sidebar = openSidebar();

      expect(sidebar.getByRole('link', { name: 'Certifications' })).toBeVisible();
      expect(sidebar.getByRole('link', { name: 'Dashboard' })).toBeVisible();
      expect(sidebar.getByRole('group', { name: 'Change language' })).toBeVisible();
      expect(sidebar.getByRole('button', { name: 'EN: English' })).toHaveAttribute('aria-pressed', 'true');

      fireEvent.click(sidebar.getByRole('button', { name: 'PT: Português' }));

      expect(sidebar.getByRole('button', { name: 'PT: Português' })).toHaveAttribute('aria-pressed', 'true');
      expect(localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe('pt-BR');
      expect(document.documentElement.lang).toBe('pt-BR');
    });

    it('flattens the profile menu when authenticated', async () => {
      renderHeader({ authenticated: true });
      const sidebar = openSidebar();

      expect(sidebar.getByText('ada@example.com')).toBeVisible();
      expect(sidebar.getByRole('link', { name: 'Progress' })).toHaveAttribute(
        'href',
        '/progress'
      );
      fireEvent.click(sidebar.getByRole('button', { name: 'Log out' }));

      await waitFor(() =>
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
      );
      expect(screen.queryByRole('button', { name: /profile menu/i })).not.toBeInTheDocument();
    });

    it('closes after following a section link', async () => {
      renderHeader();
      const sidebar = openSidebar();

      fireEvent.click(sidebar.getByRole('link', { name: 'Certifications' }));

      await waitFor(() =>
        expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
      );
    });
  });
});
