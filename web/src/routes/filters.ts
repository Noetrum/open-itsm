import { t } from "@/i18n/i18n";

export const stateCategories = ["New", "Active", "Pending", "Resolved", "Closed"] as const;

const stateNames: Readonly<Record<string, string>> = {
  New: t("New|state"),
  Active: t("Active|state"),
  Pending: t("Pending|state"),
  Resolved: t("Resolved|state"),
  Closed: t("Closed|state"),
} satisfies Record<(typeof stateCategories)[number], string>;

/** A state as people read it. Unknown ones (the list may grow) are shown as they are. */
export const stateName = (category: string): string => stateNames[category] ?? category;
