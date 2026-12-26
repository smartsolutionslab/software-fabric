import { render, screen, waitFor } from '@testing-library/vue';
import userEvent from '@testing-library/user-event';
import { defineComponent, h, ref } from 'vue';
import { expect, onTestFinished, test } from 'vitest';
import { useFocusAfter } from './useFocusAfter';

const People = defineComponent({
  props: { initial: { type: Array<string>, required: true } },
  setup(props) {
    const people = ref([...props.initial]);
    const focusAfter = useFocusAfter();

    const remove = (name: string) => {
      const index = people.value.indexOf(name);
      const neighbour = people.value[index + 1] ?? people.value[index - 1];
      people.value = people.value.filter((person) => person !== name);
      void focusAfter(neighbour === undefined ? undefined : `remove-${neighbour}`, 'people');
    };

    return () =>
      h('section', [
        h('h2', { id: 'people', tabindex: -1 }, 'People'),
        h(
          'ul',
          people.value.map((person) =>
            h('li', { key: person }, [
              h(
                'button',
                { id: `remove-${person}`, type: 'button', onClick: () => remove(person) },
                `Remove ${person}`,
              ),
            ]),
          ),
        ),
      ]);
  },
});

// A disabled button takes no focus, so the heading after it is the target focus lands on.
const PastADisabledButton = defineComponent({
  setup() {
    const focusAfter = useFocusAfter();

    return () => [
      h('button', { id: 'archived', type: 'button', disabled: true }, 'Archived'),
      h('h2', { id: 'people', tabindex: -1 }, 'People'),
      h('button', { type: 'button', onClick: () => void focusAfter('archived', 'people') }, 'Move focus'),
    ];
  },
});

const Opener = defineComponent({
  setup() {
    const open = ref(false);
    const opener = ref<HTMLButtonElement>();
    const focusAfter = useFocusAfter();

    const close = () => {
      open.value = false;
      void focusAfter(opener.value);
    };

    return () => [
      h('button', { ref: opener, type: 'button', onClick: () => (open.value = true) }, 'Edit'),
      open.value
        ? h('div', { role: 'dialog', 'aria-label': 'Edit' }, [h('button', { type: 'button', onClick: close }, 'Close')])
        : null,
    ];
  },
});

test('after a row is removed focus moves to the row that took its place', async () => {
  render(People, { props: { initial: ['Ada', 'Grace', 'Linus'] } });

  await userEvent.click(screen.getByRole('button', { name: 'Remove Grace' }));

  await waitFor(() => expect(screen.getByRole('button', { name: 'Remove Linus' })).toHaveFocus());
});

test('after the last row is removed focus moves to the row before it', async () => {
  render(People, { props: { initial: ['Ada', 'Grace'] } });

  await userEvent.click(screen.getByRole('button', { name: 'Remove Grace' }));

  await waitFor(() => expect(screen.getByRole('button', { name: 'Remove Ada' })).toHaveFocus());
});

test('after the only row is removed focus moves to the next target still there, the heading', async () => {
  render(People, { props: { initial: ['Ada'] } });

  await userEvent.click(screen.getByRole('button', { name: 'Remove Ada' }));

  await waitFor(() => expect(screen.getByRole('heading', { name: 'People' })).toHaveFocus());
});

test('after a dialog closes focus returns to the button that opened it', async () => {
  render(Opener);
  await userEvent.click(screen.getByRole('button', { name: 'Edit' }));

  await userEvent.click(screen.getByRole('button', { name: 'Close' }));

  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  await waitFor(() => expect(screen.getByRole('button', { name: 'Edit' })).toHaveFocus());
});

test('a target that cannot take focus is passed over for the next one', async () => {
  render(PastADisabledButton);

  await userEvent.click(screen.getByRole('button', { name: 'Move focus' }));

  await waitFor(() => expect(screen.getByRole('heading', { name: 'People' })).toHaveFocus());
});

test('once its component has gone it leaves focus where it is', async () => {
  // On the page that follows: only the component's being gone keeps focus from moving here.
  const next = document.createElement('button');
  next.id = 'next';
  document.body.append(next);
  onTestFinished(() => next.remove());
  let focusAfter: ReturnType<typeof useFocusAfter> = async () => {};
  const { unmount } = render(
    defineComponent({
      setup() {
        focusAfter = useFocusAfter();
        return () => h('p', 'Page');
      },
    }),
  );

  const focusing = focusAfter('next');
  unmount();
  await focusing;

  expect(next).not.toHaveFocus();
});
