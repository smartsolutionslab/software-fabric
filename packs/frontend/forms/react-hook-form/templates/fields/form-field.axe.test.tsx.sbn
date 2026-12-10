import { cleanup, render } from '@testing-library/react';
import { afterEach, expect, test } from 'vitest';
import { axe } from 'vitest-axe';
import { FormField } from './form-field';
import { NativeSelect } from './native-select';
import { Textarea } from './textarea';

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
  { state: 'with a hint', error: undefined },
  { state: 'with an error', error: 'Write a note.' },
];

test.each(states.flatMap((state) => themes.map((theme) => ({ ...state, ...theme }))))(
  'the form fields have no accessibility violations axe can find $state in the $name theme',
  { timeout: 20_000 },
  async ({ error, switchOn }) => {
    switchOn();
    const { container } = render(
      <form aria-label="Note">
        <FormField id="note" label="Note" description="At most 500 characters." error={error}>
          {(control) => <Textarea {...control} />}
        </FormField>
        <FormField id="team" label="Team" error={error}>
          {(control) => (
            <NativeSelect {...control}>
              <option value="blue">Blue</option>
              <option value="green">Green</option>
            </NativeSelect>
          )}
        </FormField>
      </form>,
    );

    expect(await axe(container)).toHaveNoViolations();
  },
);
