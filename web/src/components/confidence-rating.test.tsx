import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { ConfidenceRating } from './confidence-rating';

describe('ConfidenceRating', () => {
  it('flags a low rating as one to revisit, in words and not only in colour', () => {
    const { rerender } = render(<ConfidenceRating value={null} onRate={() => {}} />);
    expect(screen.queryByText(/revisit/i)).not.toBeInTheDocument();

    rerender(<ConfidenceRating value='guess' onRate={() => {}} />);
    expect(screen.getByText(/revisit/i)).toBeInTheDocument();

    rerender(<ConfidenceRating value='unsure' onRate={() => {}} />);
    expect(screen.getByText(/revisit/i)).toBeInTheDocument();

    rerender(<ConfidenceRating value='confident' onRate={() => {}} />);
    expect(screen.queryByText(/revisit/i)).not.toBeInTheDocument();
  });

  it('allows re-rating — the latest pick wins', () => {
    const onRate = vi.fn();
    const { rerender } = render(
      <ConfidenceRating value='guess' onRate={onRate} />,
    );

    fireEvent.click(screen.getByRole('button', { name: 'Confident' }));
    expect(onRate).toHaveBeenLastCalledWith('confident');

    rerender(<ConfidenceRating value='confident' onRate={onRate} />);
    expect(screen.getByRole('button', { name: 'Guess' })).toHaveAttribute(
      'aria-pressed',
      'false',
    );
    expect(screen.getByRole('button', { name: 'Confident' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
  });
});
