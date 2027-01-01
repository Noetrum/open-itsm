import { locale } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium" });
const dateTimeFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });
const relativeFormat = new Intl.RelativeTimeFormat(locale(), { numeric: "auto" });

export const formatDate = (iso: string) => dateFormat.format(new Date(iso));
/** A calendar day, such as 2027-01-04, which is the same day wherever you are. */
export const formatDay = (day: string) => dateFormat.format(new Date(`${day}T00:00`));
export const formatDateTime = (iso: string) => dateTimeFormat.format(new Date(iso));

const units = [
  ["day", 86_400],
  ["hour", 3600],
  ["minute", 60],
] as const;

/** "5 minutes ago" up to a week away; beyond that a date says more. */
export function formatRelative(iso: string, now: number): string {
  const seconds = (new Date(iso).getTime() - now) / 1000;
  if (Math.abs(seconds) >= 7 * 86_400) return formatDate(iso);
  for (const [unit, size] of units) if (Math.abs(seconds) >= size) return relativeFormat.format(Math.trunc(seconds / size), unit);
  return relativeFormat.format(0, "second");
}
