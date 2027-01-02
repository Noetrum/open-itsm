import { t } from "@/i18n/i18n";

/** Keys of types, fields, lists and rules (the server's MetadataChecks.ValidateKey). */
export const isKey = (key: string) => /^[a-z][a-z0-9_]{1,62}$/.test(key);
export const keyRule = t("Use 2 to 63 lowercase letters, digits and underscores, starting with a letter.");

/** Keys of a list's values, which may be shorter, start with a digit and contain hyphens. */
export const isValueKey = (key: string) => /^[a-z0-9][a-z0-9_-]{0,62}$/.test(key);
export const valueKeyRule = t("Use up to 63 lowercase letters, digits, underscores and hyphens, starting with a letter or digit.");

/** A value's key made from its label: "24x7 support" becomes 24x7_support. */
export function valueKeyFromLabel(label: string): string {
  return label
    .toLowerCase()
    .normalize("NFKD")
    .replace(/[\u0300-\u036f]/g, "")
    .replace(/[^a-z0-9]+/g, "_")
    .replace(/^_+/, "")
    .slice(0, 63)
    .replace(/_+$/, "");
}
