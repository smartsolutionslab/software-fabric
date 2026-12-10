import { expect, test } from 'vitest';
import { settle } from './settle';

test('a mutation that succeeds settles to its answer', async () => {
  const settled = await settle(Promise.resolve({ id: '0193c1f2' }));

  expect(settled).toEqual({ ok: true, value: { id: '0193c1f2' } });
});

test('a mutation that fails settles to its error instead of throwing', async () => {
  const refusal = new Error('Refused');

  const settled = await settle(Promise.reject(refusal));

  expect(settled).toEqual({ ok: false, error: refusal });
});

test('a settled outcome tells its two cases apart by ok', async () => {
  const settled = await settle(Promise.resolve(3));

  expect(settled.ok ? settled.value + 1 : settled.error).toBe(4);
});
