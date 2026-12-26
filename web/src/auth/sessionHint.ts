/**
 * Remembers (per browser, no token or identity) whether this app had a signed-in session recently. Without
 * it, every visit to the signed-out page would first wait for a silent sign-in attempt against the identity
 * provider, which can only fail by timing out in some setups. With no hint the Sign in button shows at once;
 * if the provider still has a session, signing in then completes without a password prompt.
 */
const key = "noetrum.sessionHint";

export function hasSessionHint(storage: Storage = window.localStorage): boolean {
  try {
    return storage.getItem(key) === "1";
  } catch {
    // Storage can be disabled (privacy settings); fall back to trying silent sign-in.
    return true;
  }
}

export function setSessionHint(signedIn: boolean, storage: Storage = window.localStorage): void {
  try {
    if (signedIn) storage.setItem(key, "1");
    else storage.removeItem(key);
  } catch {
    // Storage unavailable: nothing to remember.
  }
}
