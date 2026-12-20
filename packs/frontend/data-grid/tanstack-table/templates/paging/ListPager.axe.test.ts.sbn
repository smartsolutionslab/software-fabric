import { render } from '@testing-library/vue';
import { afterEach, expect, test } from 'vitest';
import { axe } from 'vitest-axe';
import ListPager from './ListPager.vue';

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
  { state: 'on the first page', page: 1 },
  { state: 'on a page in between', page: 2 },
];

test.each(states.flatMap((state) => themes.map((theme) => ({ ...state, ...theme }))))(
  'the pager has no accessibility violations axe can find $state in the $name theme',
  { timeout: 20_000 },
  async ({ page, switchOn }) => {
    switchOn();
    const { container } = render(ListPager, { props: { paging: { page, pageSize: 25, totalCount: 312 } } });

    expect(await axe(container)).toHaveNoViolations();
  },
);
