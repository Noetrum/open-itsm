import { isEmpty, type Field } from "./formRules";

const dateTime = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

function text(field: Field | undefined, value: unknown): string {
  const label = (key: unknown) => (typeof key === "string" ? (field?.choices.find((c) => c.key === key)?.label ?? key) : JSON.stringify(key));
  if (typeof value === "boolean") return value ? "Yes" : "No";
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

const date = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeZone: "UTC" });

/** Extension values to show, labelled by the type's fields in their order; values of unknown fields come last, by key. */
export function extensionDisplay(fields: readonly Field[], ext: Readonly<Record<string, unknown>> | null): ExtensionDisplayValue[] {
  const values = ext ?? {};
  const known = fields
    .filter((f) => !isEmpty(values[f.key]))
    .map((f): ExtensionDisplayValue => {
      const value = values[f.key];
      const shown = { key: f.key, label: f.label, text: text(f, value) };
      return f.type === "Person" && typeof value === "string" ? { ...shown, personId: value } : shown;
    });
  const unknown = Object.keys(values)
    .filter((key) => !fields.some((f) => f.key === key) && !isEmpty(values[key]))
    .sort()
    .map((key) => ({ key, label: key, text: text(undefined, values[key]) }));
  return [...known, ...unknown];
}
