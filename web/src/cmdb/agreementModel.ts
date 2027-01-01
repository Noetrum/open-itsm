import type { Agreement, AgreementSummary } from "@/api/queries";
import { locale, plural, t } from "@/i18n/i18n";

type Me = { permissions: readonly { permission: string }[] } | undefined;

/** Only hides controls; the API enforces access. */
export const canReadContracts = (me: Me) => me?.permissions.some((p) => p.permission === "contracts.read") ?? false;
export const canManageContracts = (me: Me) => me?.permissions.some((p) => p.permission === "contracts.manage") ?? false;

export const kinds = [
  { key: "Contract", label: t("Contract"), only: t("Contracts only") },
  { key: "Order", label: t("Order|from a supplier"), only: t("Orders only") },
] as const;
export const kindLabel = (kind: string): string => kinds.find((k) => k.key === kind)?.label ?? kind;

const statusLabels: Record<string, Record<string, string>> = {
  Contract: { Open: t("In force"), Done: t("Ended|contract"), Cancelled: t("Cancelled|contract") },
  Order: { Open: t("Ordered"), Done: t("Received"), Cancelled: t("Cancelled|order") },
};
export const statuses = ["Open", "Done", "Cancelled"] as const;
export const statusLabel = (kind: string, status: string) => statusLabels[kind]?.[status] ?? status;

/** "€1,200.00 a year". A currency the browser doesn't know is shown by its code. */
export function formatAmount(amount: Agreement["amount"]): string {
  if (!amount) return "—";
  const value = new Intl.NumberFormat(locale(), { style: "currency", currency: amount.currency }).format(Number(amount.value));
  if (amount.per === "Month") return t("{amount} a month", { amount: value });
  if (amount.per === "Year") return t("{amount} a year", { amount: value });
  return value;
}

const dayNumber = (day: string) => Date.parse(`${day}T00:00:00Z`) / 86_400_000;

/** What someone should know about the dates of an open one, or null when nothing is near. */
export function dateWarning({ kind, status, endsOn, noticeBy }: Pick<AgreementSummary, "kind" | "status" | "endsOn" | "noticeBy">, today: string): string | null {
  if (status !== "Open") return null;
  const until = (day: string) => dayNumber(day) - dayNumber(today);
  if (endsOn && until(endsOn) < 0) return kind === "Order" ? t("Late|order") : t("Past its end");
  if (noticeBy && until(noticeBy) >= 0 && until(noticeBy) <= 60) return until(noticeBy) === 0 ? t("Notice is due today") : plural(until(noticeBy), "Notice within {count} day", "Notice within {count} days");
  if (kind === "Contract" && endsOn && until(endsOn) <= 60) return t("Ends soon");
  return null;
}
