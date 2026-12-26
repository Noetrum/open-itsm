import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { toLocalInput } from "@/forms/localDateTime";
import { coreChoices, withValue, type CoreField, type ItilValue, type ItilValues } from "./itilModel";
import { PersonPicker, type PickedPerson } from "./PersonPicker";

interface ItilFieldsInputProps {
  /** The type's built-in fields, already narrowed to the ones this form shows. */
  fields: readonly CoreField[];
  /** All of the type's built-in fields, so clearing a parent also clears its dependants. */
  allFields: readonly CoreField[];
  values: Readonly<ItilValues>;
  onChange: (values: ItilValues) => void;
  /** Paths to mark as required right now (e.g. resolution fields when resolving). */
  required?: ReadonlySet<string>;
  errors?: Readonly<Record<string, string>>;
  /** Display name of the requested-for person, which the values only hold as an id. */
  requestedFor?: PickedPerson | null;
  onRequestedForChange?: (person: PickedPerson | null) => void;
}

/** Inputs for a work item type's built-in ITIL fields (category, impact, resolution code and so on). */
export function ItilFieldsInput({ fields, allFields, values, onChange, required = new Set(), errors = {}, requestedFor = null, onRequestedForChange }: ItilFieldsInputProps) {
  const set = (path: string, value: ItilValue) => onChange(withValue(allFields, values, path, value));

  return (
    <div className="grid gap-4 sm:grid-cols-2">
      {fields.map((field) => {
        const id = `itil-${field.path}`;
        const message = errors[field.path];
        const common = { id, "aria-invalid": message ? (true as const) : undefined, "aria-describedby": message ? `${id}-message` : undefined };
        const value = values[field.path] ?? null;
        const wide = field.kind === "LongText" || field.kind === "Person";
        return (
          <div key={field.path} className={wide ? "grid gap-1.5 sm:col-span-2" : "grid gap-1.5"}>
            <Label htmlFor={id}>
              {field.label}
              {required.has(field.path) && (
                <span className="text-destructive" aria-label="required">
                  {" "}
                  *
                </span>
              )}
            </Label>
            {renderInput(field, value, common, set, values, requestedFor, (person) => {
              onRequestedForChange?.(person);
              set(field.path, person?.id ?? null);
            })}
            {message && (
              <p id={`${id}-message`} className="text-sm text-destructive">
                {message}
              </p>
            )}
          </div>
        );
      })}
    </div>
  );
}

function renderInput(
  field: CoreField,
  value: ItilValue,
  common: { id: string; "aria-invalid"?: true; "aria-describedby"?: string },
  set: (path: string, value: ItilValue) => void,
  values: Readonly<ItilValues>,
  person: PickedPerson | null,
  onPerson: (person: PickedPerson | null) => void,
) {
  switch (field.kind) {
    case "Choice": {
      const choices = coreChoices(field, values);
      const noParent = field.parentPath ? (values[field.parentPath] ?? null) === null : false;
      return (
        <Select {...common} value={typeof value === "string" ? value : ""} disabled={noParent && value === null} onChange={(e) => set(field.path, e.target.value || null)}>
          <option value="">{noParent ? "Choose a parent first" : "—"}</option>
          {choices.map((c) => (
            <option key={c.key} value={c.key}>
              {c.label}
            </option>
          ))}
        </Select>
      );
    }
    case "Level":
      return (
        <Select {...common} value={typeof value === "number" ? value : ""} onChange={(e) => set(field.path, e.target.value === "" ? null : Number(e.target.value))}>
          <option value="">—</option>
          {field.levels.map((l) => (
            <option key={l.value} value={l.value}>
              {l.value} – {l.label}
            </option>
          ))}
        </Select>
      );
    case "Boolean":
      return <input {...common} type="checkbox" className="size-4 accent-primary" checked={value === true} onChange={(e) => set(field.path, e.target.checked)} />;
    case "LongText":
      return <Textarea {...common} value={typeof value === "string" ? value : ""} maxLength={field.maxLength ?? undefined} onChange={(e) => set(field.path, e.target.value)} />;
    case "DateTime":
      return (
        <Input
          {...common}
          type="datetime-local"
          value={toLocalInput(value)}
          onChange={(e) => set(field.path, e.target.value === "" ? null : new Date(e.target.value).toISOString())}
        />
      );
    case "Person":
      return <PersonPicker id={common.id} value={value === null ? null : (person ?? { id: String(value), displayName: String(value) })} invalid={common["aria-invalid"]} describedBy={common["aria-describedby"]} onChange={onPerson} />;
    default:
      return <Input {...common} value={typeof value === "string" ? value : ""} onChange={(e) => set(field.path, e.target.value)} />;
  }
}
