import { useQuery, VueQueryPlugin } from '@tanstack/vue-query';
import { cleanup, render, screen } from '@testing-library/vue';
import { afterEach, expect, test, vi } from 'vitest';
import { defineComponent, h } from 'vue';
import { ApiError } from '@/api/baseApi';
import { createQueryClient } from './query';

// Without Vitest's globals, Testing Library does not unmount between tests by itself.
afterEach(cleanup);

// The app's query client, without the wait between attempts, asking through a query that asks the test instead of the host.
function renderQuery(ask: () => Promise<string>) {
  const queryClient = createQueryClient({ retryDelay: 0 });
  const Probe = defineComponent({
    setup() {
      const query = useQuery({ queryKey: ['probe'], queryFn: ask });
      return () => h('output', query.status.value);
    },
  });
  render(Probe, { global: { plugins: [[VueQueryPlugin, { queryClient }]] } });
}

test('a 404 from the host is asked once, so the page shows it at once', async () => {
  const ask = vi.fn(() => Promise.reject<string>(new ApiError(404, 'Not found')));
  renderQuery(ask);

  expect(await screen.findByText('error')).toBeInTheDocument();
  expect(ask).toHaveBeenCalledTimes(1);
});

test.each([408, 429, 500])('a %i from the host is asked again, three times at most', async (status) => {
  const ask = vi.fn(() => Promise.reject<string>(new ApiError(status, 'Try again')));
  renderQuery(ask);

  expect(await screen.findByText('error')).toBeInTheDocument();
  expect(ask).toHaveBeenCalledTimes(4);
});

test('a request that never reaches the host is asked again, three times at most', async () => {
  const ask = vi.fn(() => Promise.reject<string>(new TypeError('Failed to fetch')));
  renderQuery(ask);

  expect(await screen.findByText('error')).toBeInTheDocument();
  expect(ask).toHaveBeenCalledTimes(4);
});
