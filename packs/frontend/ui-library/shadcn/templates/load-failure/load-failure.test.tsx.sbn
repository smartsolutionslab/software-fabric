import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, test, vi } from 'vitest';
import { LoadFailure } from './load-failure';

// Without Vitest's globals, Testing Library does not unmount between tests by itself.
afterEach(cleanup);

test('a failed load says so as an alert and asks the query again on Try again', async () => {
  const retry = vi.fn();
  render(<LoadFailure onRetry={retry}>The invoices could not be loaded.</LoadFailure>);

  expect(screen.getByRole('alert')).toHaveTextContent('The invoices could not be loaded.');
  await userEvent.click(screen.getByRole('button', { name: 'Try again' }));
  expect(retry).toHaveBeenCalledTimes(1);
});

test('without its own sentence a failed load says that it could not be loaded', () => {
  render(<LoadFailure onRetry={() => undefined} />);

  expect(screen.getByRole('alert')).toHaveTextContent('This could not be loaded.');
});

test('while the query is asked again Try again cannot be pressed twice', () => {
  render(<LoadFailure onRetry={() => undefined} retrying />);

  expect(screen.getByRole('button', { name: 'Try again' })).toBeDisabled();
});
