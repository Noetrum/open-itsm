import { CalendarClock, CircleCheck, ClipboardList, SearchCheck, Tags, type LucideIcon } from "lucide-react";
import { FormRow } from "@/forms/FormRow";
import { FormSection } from "@/forms/FormSection";
import { invalidProps } from "@/forms/invalidProps";
import { Input, Select, Textarea } from "@/components/ui/input";
import { toLocalInput } from "@/forms/localDateTime";
import { coreChoices, withValue, type CoreField, type ItilValue, type ItilValues } from "./itilModel";
import { PersonPicker, type PickedPerson } from "./PersonPicker";
import { shipped, t } from "@/i18n/i18n";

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

const groups: readonly { title: string; icon: LucideIcon; paths: readonly string[] }[] = [
  { title: t("Analysis"), icon: SearchCheck, paths: ["rootCause", "workaround", "knownError"] },
  { title: t("Planned window"), icon: CalendarClock, paths: ["plannedStartAt", "plannedEndAt"] },
  { title: t("Plans"), icon: ClipboardList, paths: ["implementationPlan", "backoutPlan", "testPlan"] },
  { title: t("Outcome"), icon: CircleCheck, paths: ["resolutionCode", "resolutionNotes"] },
];

/** The fields by what they're about, in the order people meet them. A field no group names is under Classification. */
function groupFields(fields: readonly CoreField[]) {
  const named = new Set(groups.flatMap((g) => g.paths));
  return [
    { title: t("Classification"), icon: Tags, fields: fields.filter((f) => !named.has(f.path)) },
    ...groups.map((g) => ({ ...g, fields: fields.filter((f) => g.paths.includes(f.path)) })),
  ].filter((g) => g.fields.length > 0);
}

/** Inputs for a work item type's built-in ITIL fields (category, impact, resolution code and so on). */
export function ItilFieldsInput({ fields, allFields, values, onChange, required = new Set(), errors = {}, requestedFor = null, onRequestedForChange }: ItilFieldsInputProps) {
  const set = (path: string, value: ItilValue) => onChange(withValue(allFields, values, path, value));

  return (
    <>
      {groupFields(fields).map((group) => (
        <FormSection key={group.title} title={group.title} icon={group.icon} className="sm:grid-cols-2">
          {group.fields.map((field) => {
            const id = `itil-${field.path}`;
            const message = errors[field.path];
            const wide = field.kind === "LongText" || field.kind === "Person";
            return (
              <div key={field.path} className={wide ? "min-w-0 sm:col-span-2" : "min-w-0"}>
                <FormRow id={id} label={shipped(field.label)} required={required.has(field.path)} message={message} inline={field.kind === "Boolean"}>
                  {renderInput(field, values[field.path] ?? null, { id, ...invalidProps(id, message) }, set, values, requestedFor, (person) => {
                    onRequestedForChange?.(person);
                    set(field.path, person?.id ?? null);
                  })}
                </FormRow>
              </div>
            );
          })}
        </FormSection>
      ))}
    </>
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
          <option value="">{noParent ? t("Choose a parent first") : "—"}</option>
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
              {l.value} – {shipped(l.label)}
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
