import type { User } from 'oidc-client-ts';
import { expect, test, vi } from 'vitest';
import { createReauthorization, reauthorize, renewThrough, signInAgainThrough } from './reauthorize';

test('a renewal the identity provider grants answers true', async () => {
  const reauthorization = createReauthorization(
    () => () => Promise.resolve(true),
    () => undefined,
  );

  await expect(reauthorization.renew()).resolves.toBe(true);
});

test('a renewal that fails answers false, so the user signs in again', async () => {
  const reauthorization = createReauthorization(
    () => () => Promise.reject(new Error('invalid_grant')),
    () => undefined,
  );

  await expect(reauthorization.renew()).resolves.toBe(false);
});

test('requests the host refused at once share one renewal, and a later one renews again', async () => {
  let grant: (renewed: boolean) => void = () => {};
  const renew = vi.fn(() => new Promise<boolean>((resolve) => (grant = resolve)));
  const reauthorization = createReauthorization(
    () => renew,
    () => undefined,
  );

  const both = Promise.all([reauthorization.renew(), reauthorization.renew()]);
  grant(true);

  await expect(both).resolves.toEqual([true, true]);
  expect(renew).toHaveBeenCalledTimes(1);
  const later = reauthorization.renew();
  grant(true);
  await expect(later).resolves.toBe(true);
  expect(renew).toHaveBeenCalledTimes(2);
});

test('a request no renewal cured asks the sign-in state to sign the user in again', () => {
  const signIn = vi.fn();
  const reauthorization = createReauthorization(
    () => undefined,
    () => signIn,
  );

  expect(reauthorization.signIn()).toBe(true);
  expect(signIn).toHaveBeenCalledOnce();
});

test('without a sign-in client nothing is renewed and nobody is sent away', async () => {
  const reauthorization = createReauthorization(
    () => undefined,
    () => undefined,
  );

  await expect(reauthorization.renew()).resolves.toBe(false);
  expect(reauthorization.signIn()).toBe(false);
});

test("the app's renews with the UserManager's refresh token and asks the sign-in state while it is there", async () => {
  const client = {
    signinSilent: vi
      .fn<() => Promise<User | null>>()
      .mockResolvedValueOnce({} as User)
      .mockResolvedValueOnce(null),
  };
  renewThrough(client);
  const signIn = vi.fn();
  const withdraw = signInAgainThrough(signIn);

  await expect(reauthorize.renew()).resolves.toBe(true);
  await expect(reauthorize.renew()).resolves.toBe(false);
  expect(client.signinSilent).toHaveBeenCalledTimes(2);
  withdraw();
  expect(reauthorize.signIn()).toBe(false);
  signInAgainThrough(signIn);
  expect(reauthorize.signIn()).toBe(true);
  expect(signIn).toHaveBeenCalledOnce();
});
