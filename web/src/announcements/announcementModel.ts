import type { ManagedAnnouncement } from "@/api/queries";
import type { BadgeTone } from "@/components/ui/badge";
import { t } from "@/i18n/i18n";

type Kind = ManagedAnnouncement["kind"];

export const kinds: readonly { value: Kind; label: string; tone: BadgeTone }[] = [
  { value: "Outage", label: t("Outage"), tone: "danger" },
  { value: "Maintenance", label: t("Maintenance"), tone: "warning" },
  { value: "Information", label: t("Information"), tone: "info" },
];

/** Unknown kinds, which a newer server may send, look like information. */
export const kindOf = (kind: string) => kinds.find((k) => k.value === kind) ?? { value: kind, label: kind, tone: "info" as const };

export function announcementState(a: Pick<ManagedAnnouncement, "showFrom" | "showUntil">, now: number): "Shown now" | "Scheduled" | "Over" {
  if (a.showUntil !== null && new Date(a.showUntil).getTime() <= now) return "Over";
  return new Date(a.showFrom).getTime() > now ? "Scheduled" : "Shown now";
}

const storageKey = "noetrum.hidden-announcements";

/** An announcement someone hid comes back when its words change. */
export const hiddenKey = (a: { id: string; updatedAt: string }) => `${a.id}@${a.updatedAt}`;

export function readHidden(): string[] {
  try {
    const stored: unknown = JSON.parse(localStorage.getItem(storageKey) ?? "[]");
    return Array.isArray(stored) ? stored.filter((k) => typeof k === "string") : [];
  } catch {
    return [];
  }
}

/** Keeps only what's still announced, so the list doesn't grow forever. */
export function writeHidden(hidden: readonly string[], current: readonly string[]): void {
  try {
    localStorage.setItem(storageKey, JSON.stringify(hidden.filter((k) => current.includes(k))));
  } catch {
    // Without storage it stays hidden until the page is loaded again.
  }
}
