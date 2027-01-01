import { InMemoryWebStorage, UserManager, WebStorageStateStore, type User } from "oidc-client-ts";
import type { AppConfig } from "@/config";

export const callbackPath = "/auth/callback";
export const silentCallbackPath = "/auth/silent-callback";

let instance: UserManager | undefined;

/**
 * Authorization code + PKCE against the configured OIDC provider. Tokens live in memory only, so
 * nothing readable survives in storage; after a reload the session is restored silently from the
 * provider's own session cookie.
 */
export function initUserManager(config: AppConfig): UserManager {
  const origin = window.location.origin;
  instance = new UserManager({
    authority: config.oidcAuthority,
    client_id: config.oidcClientId,
    redirect_uri: `${origin}${callbackPath}`,
    silent_redirect_uri: `${origin}${silentCallbackPath}`,
    post_logout_redirect_uri: origin,
    response_type: "code",
    scope: "openid profile email",
    userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
    automaticSilentRenew: true,
    // The library default is 10 s; a provider that answers at all answers well within this.
    silentRequestTimeoutInSeconds: 5,
  });
  return instance;
}

export function getUserManager(): UserManager {
  if (instance === undefined) throw new Error("Sign-in isn't initialized; call initUserManager first.");
  return instance;
}

let finishing: Promise<User> | undefined;

/**
 * Trades the code in the address for tokens, once per page load: the provider refuses a code it has seen before, and
 * React runs effects twice in development.
 */
export function finishSignIn(): Promise<User> {
  finishing ??= getUserManager().signinRedirectCallback();
  return finishing;
}

export async function getAccessToken(): Promise<string | null> {
  const user = await instance?.getUser();
  return user && !user.expired ? user.access_token : null;
}
