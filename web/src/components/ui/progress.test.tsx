import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Progress } from './progress';

describe('Progress', () => {
  it('exposes determinate progress to assistive technology', () => {
    render(<Progress value={42} aria-label='Questions answered' />);
    const bar = screen.getByRole('progressbar', { name: 'Questions answered' });
    expect(bar).toHaveAttribute('aria-valuenow', '42');
    expect(bar).toHaveAttribute('aria-valuemin', '0');
    expect(bar).toHaveAttribute('aria-valuemax', '100');
  });
});
