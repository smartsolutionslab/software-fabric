import { cleanup, render } from '@testing-library/react';
import { afterEach, expect, test } from 'vitest';
import { axe } from 'vitest-axe';
import { LoadFailure } from './load-failure';

// Without Vitest's globals, Testing Library does not unmount between tests by itself.
afterEach(cleanup);
afterEach(() => {
  document.documentElement.removeAttribute('class');
  localStorage.clear();
});

const themes = [
  { name: 'light', switchOn: () => undefined },
  {
    name: 'dark',
    // As the theme toggle does: the choice stored, the class on <html>.
    switchOn: () => {
      localStorage.setItem('theme', 'dark');
      document.documentElement.classList.add('dark');
    },
  },
];

const states = [
  { state: 'when a load failed', retrying: false },
  { state: 'while it tries again', retrying: true },
];

test.each(states.flatMap((state) => themes.map((theme) => ({ ...state, ...theme }))))(
  'the load failure has no accessibility violations axe can find $state in the $name theme',
  { timeout: 20_000 },
  async ({ retrying, switchOn }) => {
    switchOn();
    const { container } = render(
      <LoadFailure onRetry={() => undefined} retrying={retrying}>
        The invoices could not be loaded.
      </LoadFailure>,
    );

    expect(await axe(container)).toHaveNoViolations();
  },
);
