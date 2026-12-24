import { describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import { ConfidenceSummary } from './confidence-summary';
import type { QuizResultQuestionDto } from '@/http/generated/api.schemas';

const question = (
  id: number,
  confidence: QuizResultQuestionDto['confidence'] = null,
): QuizResultQuestionDto => ({
  id,
  text: `Q${id}`,
  type: 'multiple_choice',
  confidence,
  isCorrect: false,
  answers: [],
});

describe('ConfidenceSummary', () => {
  it('names lucky guesses and misconceptions when anything was rated', () => {
    render(
      <ConfidenceSummary
        luckyGuessCount={2}
        misconceptionCount={1}
        questions={[question(1, 'guess'), question(2)]}
      />,
    );

    expect(screen.getByText('Lucky guesses').parentElement).toHaveTextContent(
      '2 Lucky guesses',
    );
    expect(screen.getByText('Misconceptions').parentElement).toHaveTextContent(
      '1 Misconceptions',
    );
  });
});
