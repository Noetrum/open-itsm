import type { Licence } from "@/api/queries";
import type { BadgeTone } from "@/components/ui/badge";
import { locale, t } from "@/i18n/i18n";

type Me = { permissions: readonly { permission: string }[] } | undefined;

/** Only hides controls; the API enforces access. */
export const canReadLicences = (me: Me) => me?.permissions.some((p) => p.permission === "licences.read") ?? false;
export const canManageLicences = (me: Me) => me?.permissions.some((p) => p.permission === "licences.manage") ?? false;

/** Null is a site licence. */
export const ownedLabel = (owned: number | null) => (owned === null ? t("Any number") : owned.toLocaleString(locale()));

/** How a licence stands, in words and a tone that goes with them. */
export function summarizeLicence({ owned, used, shortfall }: Pick<Licence, "owned" | "used" | "shortfall">): { tone: BadgeTone; label: string } {
  if (shortfall > 0) return { tone: "danger", label: t("{count} too few", { count: shortfall.toLocaleString(locale()) }) };
  if (owned === null || owned === used) return { tone: "success", label: t("Enough|licences") };
  return { tone: "success", label: t("{count} left", { count: (owned - used).toLocaleString(locale()) }) };
}
