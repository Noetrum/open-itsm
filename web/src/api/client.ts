import createClient, { type Middleware } from "openapi-fetch";
import { getAccessToken } from "@/auth/userManager";
import type { components, paths } from "./schema";
import { t } from "@/i18n/i18n";
import { refusal } from "@/i18n/refusals/refusals";

export type Schemas = components["schemas"];
export type WorkItem = Schemas["WorkItemDto"];
export type ResolvedType = Schemas["ResolvedTypeDto"];

/** RFC 9457 problem details, with per-field `errors` for validation failures. */
export interface Problem {
  status?: number;
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  readonly status: number;
  /** As the server sent it, in English. */
  readonly problem: Problem;

  constructor(status: number, problem: Problem | undefined) {
    const reason = problem?.detail ?? problem?.title;
    super(reason === undefined ? t("Request failed ({status}).", { status }) : refusal(reason));
    this.name = "ApiError";
    this.status = status;
    this.problem = problem ?? {};
  }
}

const auth: Middleware = {
  async onRequest({ request }) {
    const token = await getAccessToken();
    if (token) request.headers.set("Authorization", `Bearer ${token}`);
    return request;
  },
};

/** Tells the API which days "today" and the dates in a search are. Read each time, as people travel. */
const timeZone: Middleware = {
  onRequest({ request }) {
    const zone = new Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (zone) request.headers.set("X-Time-Zone", zone);
    return request;
  },
};

// Same origin: the API serves this app (and the dev server proxies /api).
export const api = createClient<paths>({ baseUrl: "" });
api.use(auth, timeZone);

/** Unwraps an openapi-fetch result, throwing {@link ApiError} for any error response. */
export function unwrap<T>(result: { data?: T; error?: unknown; response: Response }): T {
  if (result.error !== undefined || result.data === undefined) {
    throw new ApiError(result.response.status, result.error as Problem | undefined);
  }
  return result.data;
}
