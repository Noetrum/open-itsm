/** Build-time settings (Vite `VITE_*` variables). Defaults match the local Keycloak realm in deploy/keycloak. */
export const config = {
  oidcAuthority: import.meta.env.VITE_OIDC_AUTHORITY ?? "http://localhost:8080/realms/noetrum",
  oidcClientId: import.meta.env.VITE_OIDC_CLIENT_ID ?? "noetrum-web",
  /** Empty means same origin (the dev server proxies /api). */
  apiBaseUrl: import.meta.env.VITE_API_BASE_URL ?? "",
} as const;
