import { render } from '@testing-library/vue';
import { afterEach, expect, test } from 'vitest';
import { axe } from 'vitest-axe';
import { h } from 'vue';
import { NativeSelect } from '../native-select';
import { Textarea } from '../textarea';
import { FormField, type FieldControl } from '.';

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

const fields = (error: string | undefined) => ({
  render: () =>
    h('form', { 'aria-label': 'Note' }, [
      h(
        FormField,
        { id: 'note', label: 'Note', description: 'At most 500 characters.', error },
        { default: ({ control }: { control: FieldControl }) => h(Textarea, control) },
      ),
      h(
        FormField,
        { id: 'team', label: 'Team', error },
        {
          default: ({ control }: { control: FieldControl }) =>
            h(NativeSelect, control, () => [
              h('option', { value: 'blue' }, 'Blue'),
              h('option', { value: 'green' }, 'Green'),
            ]),
        },
      ),
    ]),
});

test.each(states.flatMap((state) => themes.map((theme) => ({ ...state, ...theme }))))(
  'the form fields have no accessibility violations axe can find $state in the $name theme',
  { timeout: 20_000 },
  async ({ error, switchOn }) => {
    switchOn();
    const { container } = render(fields(error));

    expect(await axe(container)).toHaveNoViolations();
  },
);
