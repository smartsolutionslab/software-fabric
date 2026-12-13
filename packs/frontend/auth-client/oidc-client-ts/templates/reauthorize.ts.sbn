import type { UserManager } from 'oidc-client-ts';

/** What the API client (src/api/baseApi.ts) asks of the sign-in client when the host answers 401. */
export interface Reauthorization {
  /** Renews the access token without leaving the page; true once a new one is kept. */
  renew: () => Promise<boolean>;
  /** Asks the app's sign-in state to send the user to sign in again, which it does once; true when there is one to ask. */
  signIn: () => boolean;
}

/**
 * Shares one renewal among the requests the host refused at once. A renewal that fails is an answer, not an error: the
 * user signs in again. That sign-in is the app's sign-in state's, which starts one however many requests ask and shows
 * a redirect that cannot start, as it does for the first sign-in. Without a way to renew nothing is renewed; without a
 * sign-in state to ask, nobody is sent away and the 401 stays an error like any other.
 */
export function createReauthorization(
  renewer: () => (() => Promise<boolean>) | undefined,
  signer: () => (() => void) | undefined,
): Reauthorization {
  let renewal: Promise<boolean> | undefined;
  return {
    renew: () => {
      const renew = renewer();
      if (renew === undefined) {
        return Promise.resolve(false);
      }
      renewal ??= renew()
        .catch(() => false)
        .finally(() => {
          renewal = undefined;
        });
      return renewal;
    },
    signIn: () => {
      const signIn = signer();
      if (signIn === undefined) {
        return false;
      }
      signIn();
      return true;
    },
  };
}

let renewing: (() => Promise<boolean>) | undefined;
let signingIn: (() => void) | undefined;

/**
 * Has the app's sign-in state send the user to sign in again when a renewal cannot cure a 401; it calls this where it
 * starts the first sign-in, and the function it gets back withdraws it.
 */
export function signInAgainThrough(signIn: () => void): () => void {
  signingIn = signIn;
  return () => {
    if (signingIn === signIn) {
      signingIn = undefined;
    }
  };
}

/** Renews through the app's UserManager; src/providers/auth calls it where it makes that UserManager. */
export function renewThrough(client: Pick<UserManager, 'signinSilent'>) {
  // signinSilent stores the new user and raises userLoaded, which re-arms the expiry the sign-in state follows.
  renewing = async () => (await client.signinSilent()) !== null;
}

/** The app's: renews with the refresh token (UserManager.signinSilent) and asks the sign-in state to sign in again. */
export const reauthorize = createReauthorization(
  () => renewing,
  () => signingIn,
);
