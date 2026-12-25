import { Input, Select, Textarea } from "@/components/ui/input";
import type { Field } from "./formRules";

interface FieldInputProps {
  field: Field;
  id: string;
  value: unknown;
  invalid: boolean;
  describedBy?: string;
  /** Read-only and calculated fields are shown but can't be edited. */
  disabled?: boolean;
  /** The options currently allowed, when a rule narrows a choice field's list. */
  options?: readonly string[];
  onChange: (value: unknown) => void;
}

/** One input per metadata field type. Values use the JSON shapes the server validates. */
export function FieldInput({ field, id, value, invalid, describedBy, disabled = false, options, onChange }: FieldInputProps) {
  const common = { id, disabled, "aria-invalid": invalid || undefined, "aria-describedby": describedBy };
  // Keep a current value visible even if a rule no longer allows it, so the error next to it makes sense.
  const choices = options ? [...options, ...field.options.filter((o) => !options.includes(o) && includesValue(value, o))] : field.options;

  switch (field.type) {
    case "LongText":
      return <Textarea {...common} value={asString(value)} maxLength={field.maxLength ?? undefined} onChange={(e) => onChange(e.target.value)} />;
    case "WholeNumber":
    case "Number":
      return (
        <Input
          {...common}
          type="number"
          step={field.type === "WholeNumber" ? 1 : "any"}
          value={typeof value === "number" ? value : ""}
          onChange={(e) => onChange(e.target.value === "" ? null : e.target.valueAsNumber)}
        />
      );
    case "Boolean":
      return (
        <input
          {...common}
          type="checkbox"
          className="size-4 accent-primary"
          checked={value === true}
          onChange={(e) => onChange(e.target.checked)}
        />
      );
    case "Date":
      return <Input {...common} type="date" value={asString(value)} onChange={(e) => onChange(e.target.value)} />;
    case "DateTime":
      return (
        <Input
          {...common}
          type="datetime-local"
          value={toLocalInput(value)}
          onChange={(e) => onChange(e.target.value === "" ? null : new Date(e.target.value).toISOString())}
        />
      );
    case "Choice":
      return (
        <Select {...common} value={asString(value)} onChange={(e) => onChange(e.target.value === "" ? null : e.target.value)}>
          <option value="">—</option>
          {choices.map((option) => (
            <option key={option} value={option}>
              {option}
            </option>
          ))}
        </Select>
      );
    case "MultiChoice": {
      const selected = Array.isArray(value) ? (value as string[]) : [];
      return (
        <Select
          {...common}
          multiple
          className="h-auto"
          value={selected}
          onChange={(e) => onChange(Array.from(e.target.selectedOptions, (o) => o.value))}
        >
          {choices.map((option) => (
            <option key={option} value={option}>
              {option}
            </option>
          ))}
        </Select>
      );
    }
    default:
      // Text, and (until pickers exist) Person/Group/Reference ids.
      return <Input {...common} value={asString(value)} maxLength={field.maxLength ?? undefined} onChange={(e) => onChange(e.target.value)} />;
  }
}

function includesValue(value: unknown, option: string): boolean {
  return Array.isArray(value) ? value.includes(option) : value === option;
}

function asString(value: unknown): string {
  return typeof value === "string" ? value : "";
}

function toLocalInput(value: unknown): string {
  if (typeof value !== "string") return "";
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "";
  const local = new Date(date.getTime() - date.getTimezoneOffset() * 60_000);
  return local.toISOString().slice(0, 16);
}
