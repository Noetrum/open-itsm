import type { User } from "oidc-client-ts";
import { useCallback, useEffect, useMemo, useState, type ReactNode } from "react";
import { AuthContext, type AuthState } from "./authContext";
import { safeReturnPath } from "./returnPath";
import { callbackPath, getUserManager } from "./userManager";

export function AuthProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<AuthState>({ status: "loading" });

  useEffect(() => {
    const userManager = getUserManager();
    let active = true;
    const set = (next: AuthState): void => {
      if (active) setState(next);
    };

    async function restore() {
      if (window.location.pathname === callbackPath) {
        try {
          const user = await userManager.signinRedirectCallback();
          window.history.replaceState(null, "", safeReturnPath(user.state));
          set({ status: "signedIn", user });
        } catch (error) {
          window.history.replaceState(null, "", "/");
          set({ status: "signedOut", error: error instanceof Error ? error.message : "Sign-in failed." });
        }
        return;
      }

      const user = (await userManager.getUser()) ?? (await userManager.signinSilent().catch(() => null));
      set(user && !user.expired ? { status: "signedIn", user } : { status: "signedOut" });
    }

    void restore();

    const onLoaded = (user: User) => set({ status: "signedIn", user });
    const onUnloaded = () => set({ status: "signedOut" });
    userManager.events.addUserLoaded(onLoaded);
    userManager.events.addUserUnloaded(onUnloaded);
    userManager.events.addAccessTokenExpired(onUnloaded);
    return () => {
      active = false;
      userManager.events.removeUserLoaded(onLoaded);
      userManager.events.removeUserUnloaded(onUnloaded);
      userManager.events.removeAccessTokenExpired(onUnloaded);
    };
  }, []);

  const signIn = useCallback(
    () => getUserManager().signinRedirect({ state: window.location.pathname + window.location.search }),
    [],
  );
  const signOut = useCallback(() => getUserManager().signoutRedirect(), []);
  const value = useMemo(() => ({ state, signIn, signOut }), [state, signIn, signOut]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}
