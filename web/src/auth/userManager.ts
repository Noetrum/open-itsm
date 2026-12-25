import { InMemoryWebStorage, UserManager, WebStorageStateStore } from "oidc-client-ts";
import { config } from "@/config";

const origin = window.location.origin;

export const callbackPath = "/auth/callback";
export const silentCallbackPath = "/auth/silent-callback";

/**
 * Authorization code + PKCE against the configured OIDC provider. Tokens live in memory only, so
 * nothing readable survives in storage; after a reload the session is restored silently from the
 * provider's own session cookie.
 */
export const userManager = new UserManager({
  authority: config.oidcAuthority,
  client_id: config.oidcClientId,
  redirect_uri: `${origin}${callbackPath}`,
  silent_redirect_uri: `${origin}${silentCallbackPath}`,
  post_logout_redirect_uri: origin,
  response_type: "code",
  scope: "openid profile email",
  userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
  automaticSilentRenew: true,
});

export async function getAccessToken(): Promise<string | null> {
  const user = await userManager.getUser();
  return user && !user.expired ? user.access_token : null;
}
