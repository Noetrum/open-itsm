import type { ApiKey, IntegrationClient } from "@/api/integrations";

export const maxKeyLifetimeDays = 365;
export const defaultKeyLifetimeDays = 90;

/** A date input's value (local calendar date) for `days` from `now`. */
export function dateInputValue(now: Date, days: number): string {
  const d = new Date(now.getFullYear(), now.getMonth(), now.getDate() + days);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

/**
 * The expiry to send for a date input's value: the start of that local day, so a key never outlives the day
 * chosen. Undefined when the date is missing, not in the future, or beyond the longest lifetime.
 */
export function keyExpiry(value: string, now: Date): string | undefined {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!match) return undefined;
  const at = new Date(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
  const latest = now.getTime() + maxKeyLifetimeDays * 24 * 60 * 60 * 1000;
  return at.getTime() > now.getTime() && at.getTime() <= latest ? at.toISOString() : undefined;
}

/** Parses the rate limit field: empty means the default; otherwise a whole number of at least 1. */
export function parseRateLimit(value: string): { value: number | null } | { error: string } {
  const trimmed = value.trim();
  if (trimmed === "") return { value: null };
  if (!/^\d+$/.test(trimmed) || Number(trimmed) < 1) return { error: "Give a whole number of requests per minute, or leave it empty for the default." };
  return { value: Number(trimmed) };
}

const statusOrder: Record<ApiKey["status"], number> = { Active: 0, Expired: 1, Revoked: 2 };

/** Active keys first, then newest first. */
export function sortKeys(keys: readonly ApiKey[]): ApiKey[] {
  return [...keys].sort((a, b) => (statusOrder[a.status] ?? 3) - (statusOrder[b.status] ?? 3) || b.createdAt.localeCompare(a.createdAt));
}

/** Events a webhook can subscribe to. Configuration item events also need the client to hold cmdb.read. */
export const webhookEvents = [
  { type: "workitem.created", label: "Work item created" },
  { type: "workitem.updated", label: "Work item updated" },
  { type: "workitem.state_changed", label: "Work item status changed" },
  { type: "workitem.note_added", label: "Note added" },
  { type: "workitem.approval_requested", label: "Approval requested" },
  { type: "workitem.approval_decided", label: "Approval decided" },
  { type: "workitem.approval_completed", label: "Approval completed" },
  { type: "ci.created", label: "Configuration item created" },
  { type: "ci.updated", label: "Configuration item updated" },
] as const;

/** Parses an optional JSON Logic condition: empty means every event of the chosen types. */
export function parseCondition(text: string): { condition: Record<string, unknown> | null } | { error: string } {
  if (text.trim() === "") return { condition: null };
  try {
    const value: unknown = JSON.parse(text);
    if (typeof value !== "object" || value === null || Array.isArray(value)) return { error: "The condition must be a JSON Logic object." };
    return { condition: value as Record<string, unknown> };
  } catch {
    return { error: "The condition isn't valid JSON." };
  }
}

/**
 * Identifies the details a client's form edits, so the form keeps unsaved edits when only other
 * parts of the client change (saving permissions changes its ETag) and resets when the details do.
 */
export function detailsKey(client: IntegrationClient): string {
  return JSON.stringify([client.clientId, client.name, client.description, client.isEnabled, client.rateLimitPerMinute]);
}
