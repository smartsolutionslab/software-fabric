import { cleanup, renderHook } from '@testing-library/react';
import { act, type ReactNode } from 'react';
import { MemoryRouter, useLocation } from 'react-router';
import { afterEach, expect, test } from 'vitest';
import { usePageAddress } from './paging';

// Without Vitest's globals, Testing Library does not unmount between tests by itself.
afterEach(cleanup);

// The hook at an address, with the address it leads to.
function renderAddress(entry: string, pageSize?: number) {
  const wrapper = ({ children }: { children: ReactNode }) => (
    <MemoryRouter initialEntries={[entry]}>{children}</MemoryRouter>
  );
  return renderHook(
    () => ({ address: usePageAddress(pageSize), search: useLocation().search, hash: useLocation().hash }),
    { wrapper },
  ).result;
}

test('without a page in the address the list shows its first page at the default size', () => {
  const result = renderAddress('/invoices');

  expect(result.current.address.page).toBe(1);
  expect(result.current.address.pageSize).toBe(20);
});

test('a list may have a page size of its own', () => {
  const result = renderAddress('/invoices', 50);

  expect(result.current.address.pageSize).toBe(50);
});

test('the page and the page size come from the address', () => {
  const result = renderAddress('/invoices?page=3&pageSize=50');

  expect(result.current.address.page).toBe(3);
  expect(result.current.address.pageSize).toBe(50);
});

test.each(['?page=0&pageSize=101', '?page=two&pageSize=-5', '?page=1.5&pageSize=', '?page=99999999999'])(
  'a page or a page size the host would refuse (%s) is read as the default',
  (search) => {
    const result = renderAddress(`/invoices${search}`);

    expect(result.current.address.page).toBe(1);
    expect(result.current.address.pageSize).toBe(20);
  },
);

test('choosing a page puts it in the address and keeps the rest of the address', () => {
  const result = renderAddress('/invoices?status=open');

  act(() => result.current.address.goToPage(2));
  expect(result.current.search).toBe('?status=open&page=2');
  expect(result.current.address.page).toBe(2);

  act(() => result.current.address.goToPage(1));
  expect(result.current.search).toBe('?status=open');
});

test('choosing a page size starts again from the first page', () => {
  const result = renderAddress('/invoices?page=4');

  act(() => result.current.address.choosePageSize(50));
  expect(result.current.search).toBe('?pageSize=50');
  expect(result.current.address.page).toBe(1);
  expect(result.current.address.pageSize).toBe(50);
});

test('paging keeps the fragment of the address', () => {
  const result = renderAddress('/invoices?status=open#results');

  act(() => result.current.address.goToPage(2));
  expect(result.current.search).toBe('?status=open&page=2');
  expect(result.current.hash).toBe('#results');
});
