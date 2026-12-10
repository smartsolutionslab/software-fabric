import { render } from '@testing-library/vue';
import { expect, test } from 'vitest';
import { defineComponent } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';
import { usePageAddress } from './paging';

// The composable at an address, inside a component, with the router that holds the address.
async function addressAt(entry: string, pageSize?: number) {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [{ path: '/:any(.*)*', component: { render: () => null } }],
  });
  await router.push(entry);
  let address: ReturnType<typeof usePageAddress> | undefined;
  const probe = defineComponent({
    setup() {
      address = usePageAddress(pageSize);
      return () => null;
    },
  });
  render(probe, { global: { plugins: [router] } });
  if (address === undefined) {
    throw new Error('The probe did not set up.');
  }
  return { address, router };
}

test('without a page in the address the list shows its first page at the default size', async () => {
  const { address } = await addressAt('/invoices');

  expect(address.page.value).toBe(1);
  expect(address.pageSize.value).toBe(20);
});

test('a list may have a page size of its own', async () => {
  const { address } = await addressAt('/invoices', 50);

  expect(address.pageSize.value).toBe(50);
});

test('the page and the page size come from the address', async () => {
  const { address } = await addressAt('/invoices?page=3&pageSize=50');

  expect(address.page.value).toBe(3);
  expect(address.pageSize.value).toBe(50);
});

test.each(['?page=0&pageSize=101', '?page=two&pageSize=-5', '?page=1.5&pageSize=', '?page=99999999999'])(
  'a page or a page size the host would refuse (%s) is read as the default',
  async (search) => {
    const { address } = await addressAt(`/invoices${search}`);

    expect(address.page.value).toBe(1);
    expect(address.pageSize.value).toBe(20);
  },
);

test('choosing a page puts it in the address and keeps the rest of the address', async () => {
  const { address, router } = await addressAt('/invoices?status=open');

  await address.goToPage(2);
  expect(router.currentRoute.value.fullPath).toBe('/invoices?status=open&page=2');
  expect(address.page.value).toBe(2);

  await address.goToPage(1);
  expect(router.currentRoute.value.fullPath).toBe('/invoices?status=open');
});

test('choosing a page size starts again from the first page', async () => {
  const { address, router } = await addressAt('/invoices?page=4');

  await address.choosePageSize(50);
  expect(router.currentRoute.value.fullPath).toBe('/invoices?pageSize=50');
  expect(address.page.value).toBe(1);
  expect(address.pageSize.value).toBe(50);
});

test('paging keeps the fragment of the address', async () => {
  const { address, router } = await addressAt('/invoices?status=open#results');

  await address.goToPage(2);
  expect(router.currentRoute.value.fullPath).toBe('/invoices?status=open&page=2#results');
});
