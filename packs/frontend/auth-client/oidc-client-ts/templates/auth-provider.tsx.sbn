import { UserManager } from 'oidc-client-ts';
import type { ReactNode } from 'react';
import { AuthProvider } from 'react-oidc-context';
import { oidcConfig } from '@/auth/oidcConfig';
import { renewThrough } from '@/auth/reauthorize';
import { SignedIn } from '@/auth/SignedIn';

// The app's one UserManager, which the API client renews through when the host refuses a token (src/auth/reauthorize.ts).
const userManager = new UserManager(oidcConfig);
renewThrough(userManager);

export const withAuth = (children: ReactNode) => (
  <AuthProvider userManager={userManager} onSigninCallback={oidcConfig.onSigninCallback}>
    <SignedIn>{children}</SignedIn>
  </AuthProvider>
);
