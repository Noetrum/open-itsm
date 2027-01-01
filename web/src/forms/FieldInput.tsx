import { Input, Select, Textarea } from "@/components/ui/input";
import { choicesFor, type Field } from "./formRules";
import { toLocalInput } from "./localDateTime";
import { PersonFieldInput } from "./PersonFieldInput";
import { shipped } from "@/i18n/i18n";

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
  const choices = choicesFor(field, value, options);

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
          {choices.map((choice) => (
            <option key={choice.key} value={choice.key}>
              {shipped(choice.label)}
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
          {choices.map((choice) => (
            <option key={choice.key} value={choice.key}>
              {shipped(choice.label)}
            </option>
          ))}
        </Select>
      );
    }
    case "Person":
      return <PersonFieldInput id={id} value={value} invalid={invalid} describedBy={describedBy} disabled={disabled} onChange={onChange} />;
    default:
      // Text, and (until pickers exist) Group/Reference ids.
      return <Input {...common} value={asString(value)} maxLength={field.maxLength ?? undefined} onChange={(e) => onChange(e.target.value)} />;
  }
}

function asString(value: unknown): string {
  return typeof value === "string" ? value : "";
}
