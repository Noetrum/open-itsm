import type { SetLifecycle, ValueList } from "@/api/configuration";
import { shipped, t } from "@/i18n/i18n";

export type Status = Pick<ValueList["values"][number], "key" | "label" | "isActive" | "stateCategory">;
/** Status key to the statuses it may move to. */
export type Transitions = Readonly<Record<string, readonly string[]>>;

const finished = (status: Status | undefined) => status?.stateCategory === "Resolved" || status?.stateCategory === "Closed";

/** Statuses a new record may start in: in use, and not finished already. */
export const startable = (statuses: readonly Status[]) => statuses.filter((s) => s.isActive && s.stateCategory && !finished(s));

export function toggleTransition(transitions: Transitions, from: string, to: string, allowed: boolean): Transitions {
  const others = (transitions[from] ?? []).filter((k) => k !== to);
  return { ...transitions, [from]: allowed ? [...others, to] : others };
}

/** What's wrong with a lifecycle, by the server's field names. */
export function lifecycleErrors(listKey: string, statuses: readonly Status[], initialStatus: string): Record<string, string> {
  if (listKey === "") return { statusListKey: t("Choose a list.") };
  if (statuses.some((s) => !s.stateCategory)) return { statusListKey: t("Every value of this list needs a state before it can be used as statuses.") };
  if (!startable(statuses).some((s) => s.key === initialStatus)) return { initialStatus: t("Choose the status new records start in.") };
  return {};
}

/** Things that save but probably aren't meant: statuses nothing leads to, and records that can never finish. */
export function lifecycleAdvice(statuses: readonly Status[], initialStatus: string, transitions: Transitions): string[] {
  const byKey = new Map(statuses.map((s) => [s.key, s]));
  if (!byKey.has(initialStatus)) return [];
  const reached = new Set([initialStatus]);
  // Appending to a set while iterating visits what was added.
  for (const from of reached) for (const to of transitions[from] ?? []) if (byKey.get(to)?.isActive) reached.add(to);
  const advice = statuses.filter((s) => s.isActive && !reached.has(s.key)).map((s) => t("Nothing leads to {status}, so records can never get there.", { status: shipped(s.label) }));
  if (![...reached].some((k) => finished(byKey.get(k)))) advice.push(t("No resolved or closed status can be reached, so records can never be finished."));
  return advice;
}

/** The request. Transitions of statuses that aren't in the list any more are dropped, and the rest follow the list's order. */
export function buildLifecycle(statusListKey: string, statuses: readonly Status[], initialStatus: string, transitions: Transitions): SetLifecycle {
  const keys = statuses.map((s) => s.key);
  return {
    statusListKey,
    initialStatus,
    transitions: Object.fromEntries(keys.map((from) => [from, keys.filter((to) => to !== from && (transitions[from] ?? []).includes(to))]).filter(([, to]) => to.length > 0)),
  };
}
