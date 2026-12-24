import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { en } from '@/i18n/messages/en';
import { ConfirmFinishDialog } from './confirm-finish-dialog';

describe('ConfirmFinishDialog', () => {
  it('names the dialog and describes unanswered consequences', () => {
    const onConfirm = vi.fn();
    const onCancel = vi.fn();
    render(
      <ConfirmFinishDialog open unansweredCount={2} onConfirm={onConfirm} onCancel={onCancel} />
    );
    const dialog = screen.getByRole('dialog', { name: en.confirmFinish.titleWithUnanswered });
    expect(dialog).toHaveAccessibleDescription(en.confirmFinish.bodyWithUnanswered(2));
    fireEvent.click(screen.getByRole('button', { name: en.confirmFinish.keepAnswering }));
    expect(onCancel).toHaveBeenCalledOnce();
    expect(onConfirm).not.toHaveBeenCalled();
  });

  it('closes when the parent clears open and uses the all-answered copy', () => {
    const props = { unansweredCount: 0, onConfirm: vi.fn(), onCancel: vi.fn() };
    const { rerender } = render(<ConfirmFinishDialog open {...props} />);
    expect(screen.getByRole('dialog', { name: en.confirmFinish.title })).toHaveAccessibleDescription(en.confirmFinish.bodyAllAnswered);
    rerender(<ConfirmFinishDialog open={false} {...props} />);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
});
