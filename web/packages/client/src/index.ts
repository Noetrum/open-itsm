import createClient, { type Client } from "openapi-fetch";
import type { components, paths } from "./schema.js";

export type { components, paths };
export type Schemas = components["schemas"];

/** RFC 9457 problem details, with per-field `errors` for validation failures. */
export interface Problem {
  status?: number;
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

/** An error response from the API. */
export class NoetrumApiError extends Error {
  readonly status: number;
  readonly problem: Problem;

  constructor(status: number, problem: Problem | undefined) {
    super(problem?.detail ?? problem?.title ?? `Request failed (${status}).`);
    this.name = "NoetrumApiError";
    this.status = status;
    this.problem = problem ?? {};
  }
}

export interface NoetrumClientOptions {
  /** The server's origin, e.g. `https://itsm.example.com` (paths in the client start with `/api/v1`). */
  baseUrl: string;
  /**
   * An API key (`nk_...`) or OAuth access token, or a function returning a current one (called for every request,
   * so it can refresh tokens). Sent as `Authorization: Bearer`.
   */
  token: string | (() => string | undefined | Promise<string | undefined>);
  /** How many times a request refused with 429 is sent again, after the server's `Retry-After`. Default 2. */
  maxRetries?: number;
  /** The longest wait before a retry; a longer `Retry-After` returns the 429 instead. Default 30 seconds. */
  maxRetryDelayMs?: number;
  /** For tests or other runtimes. Defaults to the global `fetch`. */
  fetch?: typeof globalThis.fetch;
  /** For tests. Defaults to `setTimeout`. */
  sleep?: (ms: number) => Promise<void>;
}

export type NoetrumClient = Client<paths>;

const defaultSleep = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));

/** Seconds (`Retry-After: 30`) or an HTTP date, as milliseconds from `now`; undefined when absent or unreadable. */
export function retryAfterMs(header: string | null, now = Date.now()): number | undefined {
  if (header === null || header.trim() === "") return undefined;
  const value = header.trim();
  if (/^\d+$/.test(value)) return Number(value) * 1000;
  const at = Date.parse(value);
  return Number.isNaN(at) ? undefined : Math.max(0, at - now);
}

/**
 * A typed client for the Noetrum API. Every path, parameter and body is checked against the API's OpenAPI document:
 *
 * ```ts
 * const noetrum = createNoetrumClient({ baseUrl: "https://itsm.example.com", token: process.env.NOETRUM_API_KEY! });
 * const item = unwrap(await noetrum.GET("/api/v1/work-items/{id}", { params: { path: { id } } }));
 * ```
 *
 * Requests the server rate-limits (429) are retried after `Retry-After`. That's safe for every method: a refused
 * request wasn't processed.
 */
export function createNoetrumClient(options: NoetrumClientOptions): NoetrumClient {
  const baseFetch = options.fetch ?? globalThis.fetch;
  const sleep = options.sleep ?? defaultSleep;
  const maxRetries = options.maxRetries ?? 2;
  const maxDelay = options.maxRetryDelayMs ?? 30_000;

  const send = async (input: Request): Promise<Response> => {
    const token = typeof options.token === "function" ? await options.token() : options.token;
    for (let attempt = 0; ; attempt++) {
      // A body can be read once, so each attempt sends a copy.
      const request = input.clone();
      if (token) request.headers.set("Authorization", `Bearer ${token}`);
      const response = await baseFetch(request);
      if (response.status !== 429 || attempt >= maxRetries) return response;
      const delay = retryAfterMs(response.headers.get("Retry-After")) ?? 1000 * 2 ** attempt;
      if (delay > maxDelay) return response;
      await response.body?.cancel();
      await sleep(delay);
    }
  };

  return createClient<paths>({ baseUrl: options.baseUrl.replace(/\/+$/, ""), fetch: send });
}

/** Returns the response's data, or throws {@link NoetrumApiError} for an error response. */
export function unwrap<T>(result: { data?: T; error?: unknown; response: Response }): T {
  if (result.error !== undefined || result.data === undefined) {
    throw new NoetrumApiError(result.response.status, result.error as Problem | undefined);
  }
  return result.data;
}

/** Returns the data with the response's ETag, to send back as If-Match when changing it. */
export function withETag<T>(result: { data?: T; error?: unknown; response: Response }): { data: T; etag: string | undefined } {
  return { data: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
}

/** The `If-Match` header for a change, from an ETag read earlier (see {@link withETag}). */
export function ifMatch(etag: string): { "If-Match": string } {
  return { "If-Match": etag };
}
