import { isEmpty, type Field } from "./formRules";
import { locale, shipped, t } from "@/i18n/i18n";

const dateTime = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

function text(field: Field | undefined, value: unknown): string {
  const label = (key: unknown) => (typeof key === "string" ? shipped(field?.choices.find((c) => c.key === key)?.label ?? key) : JSON.stringify(key));
  if (typeof value === "boolean") return value ? t("Yes") : t("No");
  if (Array.isArray(value)) return value.map(label).join(", ");
  if (field?.type === "Choice") return label(value);
  if (field?.type === "DateTime" && typeof value === "string" && !Number.isNaN(Date.parse(value))) return dateTime.format(new Date(value));
  // Dates have no time zone; format them as the calendar date they name.
  if (field?.type === "Date" && typeof value === "string" && !Number.isNaN(Date.parse(value))) return date.format(new Date(value));
  return typeof value === "string" ? value : JSON.stringify(value);
}

export interface ExtensionDisplayValue {
  key: string;
  label: string;
  text: string;
  /** Set for person fields, so the value can be shown by name. */
  personId?: string;
}

const date = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeZone: "UTC" });

/**
 * Extension values to show, labelled by the type's fields in their order; values of unknown fields come last, by key.
 * Fields without a value are left out, unless `showEmpty` wants them: then their text is empty.
 */
export function extensionDisplay(
  fields: readonly Field[],
  ext: Readonly<Record<string, unknown>> | null,
  showEmpty: (field: Field) => boolean = () => false,
): ExtensionDisplayValue[] {
  const values = ext ?? {};
  const known = fields
    .filter((f) => !isEmpty(values[f.key]) || showEmpty(f))
    .map((f): ExtensionDisplayValue => {
      const value = values[f.key];
      if (isEmpty(value)) return { key: f.key, label: shipped(f.label), text: "" };
      const shown = { key: f.key, label: shipped(f.label), text: text(f, value) };
      return f.type === "Person" && typeof value === "string" ? { ...shown, personId: value } : shown;
    });
  const unknown = Object.keys(values)
    .filter((key) => !fields.some((f) => f.key === key) && !isEmpty(values[key]))
    .sort()
    .map((key) => ({ key, label: key, text: text(undefined, values[key]) }));
  return [...known, ...unknown];
}
