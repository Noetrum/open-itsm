import { render, screen } from "@testing-library/react";
import type { User } from "oidc-client-ts";
import { StrictMode } from "react";
import { expect, it, vi } from "vitest";
import { AuthProvider } from "./AuthProvider";
import { AuthContext } from "./authContext";
import { callbackPath, initUserManager } from "./userManager";

it("uses a sign-in code once, though React runs effects twice in development", async () => {
  const userManager = initUserManager({ oidcAuthority: "https://idp.example", oidcClientId: "web" } as Parameters<typeof initUserManager>[0]);
  // As an identity provider does: a code works once.
  const finish = vi
    .spyOn(userManager, "signinRedirectCallback")
    .mockRejectedValue(new Error("Code not valid"))
    .mockResolvedValueOnce({ state: "/work-items" } as User);
  window.history.replaceState(null, "", `${callbackPath}?code=c&state=s`);
  render(
    <StrictMode>
      <AuthProvider>
        <AuthContext.Consumer>{(auth) => <p>{auth?.state.status}</p>}</AuthContext.Consumer>
      </AuthProvider>
    </StrictMode>,
  );
  expect(await screen.findByText("signedIn")).toBeVisible();
  expect(finish).toHaveBeenCalledTimes(1);
  expect(window.location.pathname).toBe("/work-items");
});
