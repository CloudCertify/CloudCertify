import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { I18nContext } from '@/i18n/i18n-context';
import { en } from '@/i18n/messages/en';
import { CertificationRoadmap } from './certification-roadmap';

describe('CertificationRoadmap provider filter', () => {
  it('announces the selected provider and changes its content', () => {
    render(
      <I18nContext.Provider value={{ language: 'en-US', t: en, setLanguage: vi.fn() }}>
        <CertificationRoadmap quizzes={[
          { id: 1, quizProvider: 'aws', quizLevel: 'foundational', title: 'Cloud Practitioner', isAvailable: true }
        ]} />
      </I18nContext.Provider>
    );
    expect(screen.getByRole('group', { name: en.common.cloudProvider })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'AWS' })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('heading', { name: en.levels.foundational })).toHaveProperty('tagName', 'H3');
    expect(screen.getByRole('heading', { name: 'Cloud Practitioner' })).toHaveProperty('tagName', 'H4');
    const azure = screen.getByRole('button', { name: /Azure/ });
    fireEvent.click(azure);
    expect(azure).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('button', { name: 'AWS' })).toHaveAttribute('aria-pressed', 'false');
    expect(screen.queryByRole('link', { name: /Cloud Practitioner/ })).not.toBeInTheDocument();
    expect(screen.getAllByText(en.roadmap.providerSoon)).toHaveLength(4);
  });
});
