/**
 * Deployment settings, loaded at startup from `/app-config.json` (served by the API, which also serves
 * this app), so one build works for any identity provider. The API is always same origin.
 */
export interface AppConfig {
  readonly oidcAuthority: string;
  readonly oidcClientId: string;
  /** Base URL of the administrator guide (ends in a slash); Help links append a page. */
  readonly docsBaseUrl: string;
}

export const configPath = "/app-config.json";

export async function loadConfig(fetchImpl: typeof fetch = fetch): Promise<AppConfig> {
  const response = await fetchImpl(configPath, { headers: { Accept: "application/json" }, cache: "no-store" });
  if (!response.ok) throw new Error(`Couldn't load ${configPath} (HTTP ${response.status}).`);
  return parseConfig(await response.json());
}

/** Rejects anything but the expected shape, so a broken or tampered file fails loudly instead of half-working. */
export function parseConfig(value: unknown): AppConfig {
  if (typeof value !== "object" || value === null) throw new Error(`${configPath} must be a JSON object.`);
  const { oidcAuthority, oidcClientId, docsBaseUrl } = value as Record<string, unknown>;

  if (typeof oidcAuthority !== "string" || !isHttpUrl(oidcAuthority)) {
    throw new Error(`${configPath}: oidcAuthority must be an absolute http(s) URL.`);
  }
  if (typeof oidcClientId !== "string" || oidcClientId.trim() === "") {
    throw new Error(`${configPath}: oidcClientId is required.`);
  }

  if (typeof docsBaseUrl !== "string" || !isHttpUrl(docsBaseUrl)) {
    throw new Error(`${configPath}: docsBaseUrl must be an absolute http(s) URL.`);
  }

  return { oidcAuthority, oidcClientId, docsBaseUrl };
}

function isHttpUrl(value: string): boolean {
  try {
    const url = new URL(value);
    return url.protocol === "https:" || url.protocol === "http:";
  } catch {
    return false;
  }
}
