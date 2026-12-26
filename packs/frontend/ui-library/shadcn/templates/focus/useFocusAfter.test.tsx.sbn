import { act, cleanup, render, renderHook, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useRef, useState } from 'react';
import { afterEach, expect, onTestFinished, test } from 'vitest';
import { useFocusAfter } from './useFocusAfter';

// Without Vitest's globals, Testing Library does not unmount between tests by itself.
afterEach(cleanup);

function People({ initial }: { initial: string[] }) {
  const [people, setPeople] = useState(initial);
  const focusAfter = useFocusAfter();

  const remove = (name: string) => {
    const index = people.indexOf(name);
    const neighbour = people[index + 1] ?? people[index - 1];
    setPeople(people.filter((person) => person !== name));
    focusAfter(neighbour === undefined ? undefined : `remove-${neighbour}`, 'people');
  };

  return (
    <section>
      <h2 id="people" tabIndex={-1}>
        People
      </h2>
      <ul>
        {people.map((person) => (
          <li key={person}>
            <button id={`remove-${person}`} type="button" onClick={() => remove(person)}>
              Remove {person}
            </button>
          </li>
        ))}
      </ul>
    </section>
  );
}

// A disabled button takes no focus, so the heading after it is the target focus lands on.
function PastADisabledButton() {
  const focusAfter = useFocusAfter();

  return (
    <>
      <button id="archived" type="button" disabled>
        Archived
      </button>
      <h2 id="people" tabIndex={-1}>
        People
      </h2>
      <button type="button" onClick={() => focusAfter('archived', 'people')}>
        Move focus
      </button>
    </>
  );
}

function Opener() {
  const [open, setOpen] = useState(false);
  const opener = useRef<HTMLButtonElement>(null);
  const focusAfter = useFocusAfter();

  const close = () => {
    setOpen(false);
    focusAfter(opener.current);
  };

  return (
    <>
      <button ref={opener} type="button" onClick={() => setOpen(true)}>
        Edit
      </button>
      {open && (
        <div role="dialog" aria-label="Edit">
          <button type="button" onClick={close}>
            Close
          </button>
        </div>
      )}
    </>
  );
}

test('after a row is removed focus moves to the row that took its place', async () => {
  render(<People initial={['Ada', 'Grace', 'Linus']} />);

  await userEvent.click(screen.getByRole('button', { name: 'Remove Grace' }));

  await waitFor(() => expect(screen.getByRole('button', { name: 'Remove Linus' })).toHaveFocus());
});

test('after the last row is removed focus moves to the row before it', async () => {
  render(<People initial={['Ada', 'Grace']} />);

  await userEvent.click(screen.getByRole('button', { name: 'Remove Grace' }));

  await waitFor(() => expect(screen.getByRole('button', { name: 'Remove Ada' })).toHaveFocus());
});

test('after the only row is removed focus moves to the next target still there, the heading', async () => {
  render(<People initial={['Ada']} />);

  await userEvent.click(screen.getByRole('button', { name: 'Remove Ada' }));

  await waitFor(() => expect(screen.getByRole('heading', { name: 'People' })).toHaveFocus());
});

test('after a dialog closes focus returns to the button that opened it', async () => {
  render(<Opener />);
  await userEvent.click(screen.getByRole('button', { name: 'Edit' }));

  await userEvent.click(screen.getByRole('button', { name: 'Close' }));

  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  await waitFor(() => expect(screen.getByRole('button', { name: 'Edit' })).toHaveFocus());
});

test('a target that cannot take focus is passed over for the next one', async () => {
  render(<PastADisabledButton />);

  await userEvent.click(screen.getByRole('button', { name: 'Move focus' }));

  await waitFor(() => expect(screen.getByRole('heading', { name: 'People' })).toHaveFocus());
});

test('once its component has gone it leaves focus where it is', () => {
  // On the page that follows: only the component's being gone keeps focus from moving here.
  const next = document.createElement('button');
  next.id = 'next';
  document.body.append(next);
  onTestFinished(() => next.remove());
  const { result: focusAfter, unmount } = renderHook(useFocusAfter);

  act(() => {
    focusAfter.current('next');
    unmount();
  });

  expect(next).not.toHaveFocus();
});
