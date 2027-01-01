import type { Agreement, AgreementSummary } from "@/api/queries";
import { locale } from "@/i18n/i18n";

type Me = { permissions: readonly { permission: string }[] } | undefined;

/** Only hides controls; the API enforces access. */
export const canReadContracts = (me: Me) => me?.permissions.some((p) => p.permission === "contracts.read") ?? false;
export const canManageContracts = (me: Me) => me?.permissions.some((p) => p.permission === "contracts.manage") ?? false;

export const kinds = [
  { key: "Contract", label: "Contract" },
  { key: "Order", label: "Order" },
] as const;

const statusLabels: Record<string, Record<string, string>> = {
  Contract: { Open: "In force", Done: "Ended", Cancelled: "Cancelled" },
  Order: { Open: "Ordered", Done: "Received", Cancelled: "Cancelled" },
};
export const statuses = ["Open", "Done", "Cancelled"] as const;
export const statusLabel = (kind: string, status: string) => statusLabels[kind]?.[status] ?? status;

const per: Record<string, string> = { Once: "", Month: " a month", Year: " a year" };

/** "€1,200.00 a year". A currency the browser doesn't know is shown by its code. */
export function formatAmount(amount: Agreement["amount"]): string {
  if (!amount) return "—";
  return `${new Intl.NumberFormat(locale(), { style: "currency", currency: amount.currency }).format(Number(amount.value))}${per[amount.per ?? "Once"] ?? ""}`;
}

const dayNumber = (day: string) => Date.parse(`${day}T00:00:00Z`) / 86_400_000;

/** What someone should know about the dates of an open one, or null when nothing is near. */
export function dateWarning({ kind, status, endsOn, noticeBy }: Pick<AgreementSummary, "kind" | "status" | "endsOn" | "noticeBy">, today: string): string | null {
  if (status !== "Open") return null;
  const until = (day: string) => dayNumber(day) - dayNumber(today);
  if (endsOn && until(endsOn) < 0) return kind === "Order" ? "Late" : "Past its end";
  if (noticeBy && until(noticeBy) >= 0 && until(noticeBy) <= 60) return until(noticeBy) === 0 ? "Notice is due today" : `Notice within ${until(noticeBy)} ${until(noticeBy) === 1 ? "day" : "days"}`;
  if (kind === "Contract" && endsOn && until(endsOn) <= 60) return "Ends soon";
  return null;
}
