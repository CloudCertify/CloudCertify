import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { renderToString } from 'react-dom/server';
import { resetNavigation } from '@/test/navigation';
import { QuizDetailPage } from './quiz-detail';
import { AuthProvider } from '@/auth/context';
import { clearToken, setToken } from '@/auth/token';
import { LanguageProvider } from '@/i18n/context';
import { en } from '@/i18n/messages/en';
import { setCurrentLanguage } from '@/i18n/language';
import { readPayload } from '@/attempt/storage';

const toastError = vi.hoisted(() => vi.fn());

vi.mock('sonner', () => ({
  toast: { error: toastError }
}));

const {
  postQuizQuizIdStart,
  postQuizQuizIdDrillsDrillIdStart
} = vi.hoisted(() => ({
  postQuizQuizIdStart: vi.fn().mockResolvedValue({ data: { id: 1 } }),
  postQuizQuizIdDrillsDrillIdStart: vi
    .fn()
    .mockResolvedValue({ data: { id: 2, title: 'Cloud Concepts', submissionId: 9 } })
}));

vi.mock('@/http/generated/api', () => ({
  postQuizQuizIdStart: (...args: unknown[]) => postQuizQuizIdStart(...args),
  postQuizQuizIdDrillsDrillIdStart: (...args: unknown[]) =>
    postQuizQuizIdDrillsDrillIdStart(...args),
  useGetMe: () => ({ data: undefined }),
  getGetMeQueryKey: () => ['me']
}));

const quiz = {
  id: 1,
  title: 'AWS Cloud Practitioner',
  isAvailable: true,
  drills: [{
    id: 2,
    title: 'Cloud Concepts',
    domain: 'Cloud Concepts',
    drawRule: 'drill_mix',
    slug: 'cloud-concepts',
    isAvailable: true
  }]
} satisfies import('@/http/generated/api.schemas').QuizDto;

const quizWithMix = {
  ...quiz,
  drills: [
    ...quiz.drills,
    {
      id: 5,
      title: 'Mix',
      domain: null,
      drawRule: 'drill_mix',
      slug: 'aws-ccp-mix',
      isAvailable: true
    }
  ]
} satisfies import('@/http/generated/api.schemas').QuizDto;

const quizWithMistakes = {
  ...quizWithMix,
  drills: [
    ...quizWithMix.drills,
    {
      id: 6,
      title: 'Mistakes',
      domain: null,
      drawRule: 'mistakes',
      slug: 'aws-ccp-mistakes',
      isAvailable: true
    }
  ]
} satisfies import('@/http/generated/api.schemas').QuizDto;

function makeJwt(payload: object): string {
  const b64 = (obj: object) =>
    btoa(JSON.stringify(obj)).replace(/\+/g, '-').replace(/\//g, '_');
  return `${b64({ alg: 'HS256' })}.${b64(payload)}.sig`;
}

function renderPage(page: import('@/http/generated/api.schemas').QuizDto = quiz) {
  const location = resetNavigation('/quiz/1');
  render(
    <QueryClientProvider client={new QueryClient()}>
      <LanguageProvider>
      <AuthProvider>
        <QuizDetailPage quiz={page} />
      </AuthProvider>
      </LanguageProvider>
    </QueryClientProvider>
  );
  return location;
}

describe('QuizDetailPage start flow', () => {
  beforeEach(() => {
    clearToken();
    setCurrentLanguage('en-US');
    toastError.mockReset();
    postQuizQuizIdStart.mockReset();
    postQuizQuizIdDrillsDrillIdStart.mockReset();
    postQuizQuizIdStart.mockResolvedValue({ data: { id: 1 } });
    postQuizQuizIdDrillsDrillIdStart.mockResolvedValue({
      data: { id: 2, title: 'Cloud Concepts', submissionId: 9 }
    });
  });

  it('starts an Exam for a visitor and offers the email again on the next visit', async () => {
    const location = renderPage();
    fireEvent.change(screen.getByLabelText(/your email/i), { target: { value: 'saved@example.com' } });
    const exam = screen.getByRole('button', { name: en.quizDetail.examTitle });
    fireEvent.click(exam);
    await waitFor(() => expect(location.push).toHaveBeenCalledWith('/quiz/1/session'));
    expect(postQuizQuizIdStart).toHaveBeenCalledWith(1, { email: 'saved@example.com' });
    // Still busy: the page is on its way out, and a second click must not start again.
    await act(async () => {});
    expect(exam).toHaveAttribute('aria-disabled', 'true');
    expect(readPayload({ quizId: 1 })).toMatchObject({ mode: 'exam', email: 'saved@example.com' });
    cleanup();

    const html = renderToString(
      <QueryClientProvider client={new QueryClient()}>
        <LanguageProvider>
          <AuthProvider><QuizDetailPage quiz={quiz} /></AuthProvider>
        </LanguageProvider>
      </QueryClientProvider>
    );
    expect(html).not.toContain('saved@example.com');
    renderPage();
    expect(screen.getByLabelText(/your email/i)).toHaveValue('saved@example.com');
  });

  it.each(['exam', 'drill'] as const)('keeps %s focus through a failed start and blocks repeat starts', async mode => {
    let fail: (error: Error) => void = () => {};
    const request = mode === 'exam' ? postQuizQuizIdStart : postQuizQuizIdDrillsDrillIdStart;
    request.mockReturnValue(new Promise((_, reject) => { fail = reject; }));
    renderPage();
    fireEvent.change(screen.getByLabelText(/your email/i), { target: { value: 'visitor@example.com' } });
    const exam = screen.getByRole('button', { name: en.quizDetail.examTitle });
    const drill = screen.getByRole('button', { name: 'Cloud Concepts' });
    const start = mode === 'exam' ? exam : drill;
    start.focus();
    fireEvent.click(start);
    expect(start).not.toBeDisabled();
    expect(start).toHaveAttribute('aria-disabled', 'true');
    fireEvent.click(start);
    fireEvent.click(mode === 'exam' ? drill : exam);
    expect(postQuizQuizIdStart).toHaveBeenCalledTimes(mode === 'exam' ? 1 : 0);
    expect(postQuizQuizIdDrillsDrillIdStart).toHaveBeenCalledTimes(mode === 'drill' ? 1 : 0);
    fail(axiosStatus(500));
    await waitFor(() => expect(start).not.toHaveAttribute('aria-disabled'));
    expect(toastError.mock.calls).toEqual([
      [mode === 'exam' ? en.attempt.startExamError : en.attempt.startDrillError]
    ]);
    expect(start).toHaveFocus();
  });

  it('focuses invalid email and connects its error to the field', () => {
    renderPage();
    const input = screen.getByRole('textbox', { name: en.quizDetail.emailLabel });
    expect(input).toHaveAttribute('autocomplete', 'email');
    fireEvent.click(screen.getByRole('button', { name: en.quizDetail.examTitle }));
    expect(input).toHaveFocus();
    expect(input).toHaveAttribute('aria-invalid', 'true');
    expect(input).toHaveAccessibleDescription(en.quizDetail.emailInvalid);
    expect(screen.getByRole('alert')).toHaveTextContent(en.quizDetail.emailInvalid);
    expect(postQuizQuizIdStart).not.toHaveBeenCalled();
    fireEvent.change(input, { target: { value: 'visitor@example.com' } });
    expect(input).not.toHaveAttribute('aria-invalid');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('hides the email input for logged-in Users and omits email from the request', async () => {
    setToken(makeJwt({ exp: Math.floor(Date.now() / 1000) + 3600 }));
    renderPage();

    expect(screen.queryByLabelText(/your email/i)).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: en.quizDetail.examTitle }));

    await waitFor(() => {
      expect(postQuizQuizIdStart).toHaveBeenCalledWith(1, {});
    });
  });

  it('locks the Exam of an unavailable Quiz for mouse and keyboard, and leaves an available one open', async () => {
    const examOf = (page: import('@/http/generated/api.schemas').QuizDto) => {
      renderPage(page);
      fireEvent.change(screen.getByLabelText(/your email/i), { target: { value: 'visitor@example.com' } });
      return screen.getByRole('button', { name: en.quizDetail.examTitle });
    };

    const locked = examOf({ ...quiz, isAvailable: false });
    expect(locked).toBeDisabled();
    expect(locked.querySelector('.lucide-lock')).toBeInTheDocument();
    fireEvent.click(locked);
    // Enter and Space only reach a focused button, and a disabled one takes no focus.
    locked.focus();
    expect(locked).not.toHaveFocus();
    expect(postQuizQuizIdStart).not.toHaveBeenCalled();
    expect(toastError).not.toHaveBeenCalled();
    cleanup();

    const open = examOf(quiz);
    expect(open).toBeEnabled();
    expect(open.querySelector('.lucide-lock')).not.toBeInTheDocument();
    open.focus();
    expect(open).toHaveFocus();
    fireEvent.click(open);
    await waitFor(() => expect(postQuizQuizIdStart).toHaveBeenCalledOnce());
  });

  it('says there is nothing to review when the start answers 409', async () => {
    postQuizQuizIdDrillsDrillIdStart.mockRejectedValue(axiosStatus(409));
    await startDrillAsVisitor();

    await waitFor(() => {
      expect(toastError).toHaveBeenCalledWith(en.drill.nothingToReview);
    });
  });

  it('asks the visitor to sign in when the start answers 401', async () => {
    postQuizQuizIdDrillsDrillIdStart.mockRejectedValue(axiosStatus(401));
    await startDrillAsVisitor();

    await waitFor(() => {
      expect(toastError).toHaveBeenCalledWith(en.drill.signInRequired);
    });
  });
});

describe('QuizDetailPage whole-Quiz Mix', () => {
  beforeEach(() => {
    clearToken();
    setCurrentLanguage('en-US');
    postQuizQuizIdDrillsDrillIdStart.mockReset();
    postQuizQuizIdDrillsDrillIdStart.mockResolvedValue({
      data: { id: 5, title: 'Mix', submissionId: 9 }
    });
  });

  it('keeps Mistakes apart from the Domain drills', () => {
    renderPage(quizWithMistakes);

    const domains = screen.getByRole('group', { name: en.quizDetail.domainHeading });
    expect(within(domains).getByRole('button', { name: 'Cloud Concepts' })).toBeInTheDocument();
    expect(
      within(domains).queryByRole('button', { name: en.quizDetail.reviewMistakes })
    ).not.toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: en.quizDetail.reviewMistakes })
    ).toBeInTheDocument();
  });

  it('drops the domain heading when the Quiz has no Domain drills', () => {
    renderPage({ ...quizWithMix, drills: quizWithMix.drills.filter(d => d.domain == null) });

    expect(screen.getByRole('button', { name: en.quizDetail.mixTitle })).toBeInTheDocument();
    expect(screen.queryByText(en.quizDetail.domainHeading)).not.toBeInTheDocument();
  });

  it('starts the Mix on the same drill route as any drill', async () => {
    const location = renderPage(quizWithMix);
    fireEvent.change(screen.getByLabelText(/your email/i), {
      target: { value: 'visitor@example.com' }
    });
    fireEvent.click(screen.getByRole('button', { name: en.quizDetail.mixTitle }));

    await waitFor(() => {
      expect(postQuizQuizIdDrillsDrillIdStart).toHaveBeenCalledWith(1, 5, {
        email: 'visitor@example.com'
      });
    });
    expect(location.push).toHaveBeenCalledWith('/quiz/1/drill/5/session');
  });
});

function axiosStatus(status: number) {
  return Object.assign(new Error('request failed'), {
    isAxiosError: true,
    response: { status }
  });
}

async function startDrillAsVisitor() {
  renderPage();
  fireEvent.change(screen.getByLabelText(/your email/i), {
    target: { value: 'visitor@example.com' }
  });
  fireEvent.click(screen.getByRole('button', { name: 'Cloud Concepts' }));
}
