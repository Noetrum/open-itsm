import type { Release } from "@/api/queries";
import type { BadgeTone } from "@/components/ui/badge";
import { locale, t } from "@/i18n/i18n";

type Me = { permissions: readonly { permission: string }[] } | undefined;

/** Only hides controls; the API enforces access. */
export const canReadReleases = (me: Me) => me?.permissions.some((p) => p.permission === "releases.read") ?? false;
export const canManageReleases = (me: Me) => me?.permissions.some((p) => p.permission === "releases.manage") ?? false;

export const releaseStatuses = ["Planning", "Scheduled", "InProgress", "Completed", "Cancelled"] as const;

const statusNames: Readonly<Record<string, string>> = {
  Planning: t("Planning|release"),
  Scheduled: t("Scheduled|release"),
  InProgress: t("In progress"),
  Completed: t("Completed|release"),
  Cancelled: t("Cancelled"),
} satisfies Record<(typeof releaseStatuses)[number], string>;

export const statusName = (status: string): string => statusNames[status] ?? status;

const tones: Record<string, BadgeTone> = { Planning: "info", Scheduled: "accent", InProgress: "warning", Completed: "success" };
export const releaseTone = (status: string): BadgeTone => tones[status] ?? "neutral";

interface Window {
  plannedStartAt: string | null;
  plannedEndAt: string | null;
}

const format = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

export function formatWindow({ plannedStartAt, plannedEndAt }: Window): string {
  if (plannedStartAt && plannedEndAt) return format.formatRange(new Date(plannedStartAt), new Date(plannedEndAt));
  if (plannedStartAt) return t("From {when}", { when: format.format(new Date(plannedStartAt)) });
  return plannedEndAt ? t("Until {when}", { when: format.format(new Date(plannedEndAt)) }) : t("Not planned yet");
}

/** What doesn't fit between a change and its release, or null. */
export function changeWarning(change: Window & { stateCategory: string }, release: Window & Pick<Release, "status">): string | null {
  const isOpen = change.stateCategory !== "Resolved" && change.stateCategory !== "Closed";
  if (release.status === "Completed") return isOpen ? t("Still open") : null;
  const before = release.plannedStartAt && change.plannedStartAt && Date.parse(change.plannedStartAt) < Date.parse(release.plannedStartAt);
  const after = release.plannedEndAt && change.plannedEndAt && Date.parse(change.plannedEndAt) > Date.parse(release.plannedEndAt);
  return isOpen && (before || after) ? t("Outside the release") : null;
}
