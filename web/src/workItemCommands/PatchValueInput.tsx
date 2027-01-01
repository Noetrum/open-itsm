import type { ReactNode } from "react";
import { useGroups } from "@/api/queries";
import { Input, Select, Textarea } from "@/components/ui/input";
import { PersonFieldInput } from "@/forms/PersonFieldInput";
import { toLocalInput } from "@/forms/localDateTime";
import { useCanReadPeople } from "@/workItems/useCanReadPeople";
import type { FieldChoice, WorkItemField } from "@/workItems/fieldCatalog";
import { t } from "@/i18n/i18n";

interface PatchValueInputProps {
  field: WorkItemField;
  id: string;
  value: unknown;
  /** The value the command sets for the field's parent, which narrows the choices. */
  parentValue: unknown;
  onChange: (value: unknown) => void;
  /** Names the input for screen readers; the field's name and "value" by default. */
  label?: string;
}

const text = (value: unknown) => (typeof value === "string" ? value : "");
const orUnset = (value: string) => (value === "" ? undefined : value);

/** Offers the choices, plus the value held when it's no longer among them. */
function ChoiceOptions({ choices, held }: { choices: readonly FieldChoice[]; held: readonly string[] }): ReactNode {
  const unknown = held.filter((key) => key !== "" && !choices.some((c) => c.key === key));
  return [...choices, ...unknown.map((key) => ({ key, label: t("{name} (not offered)", { name: key }) }))].map((c) => (
    <option key={c.key} value={c.key}>
      {c.label}
    </option>
  ));
}

function GroupInput({ id, label, value, onChange }: { id: string; label: string; value: unknown; onChange: (value: unknown) => void }) {
  const canRead = useCanReadPeople();
  const groups = useGroups({ enabled: canRead });
  if (!canRead || groups.isError) return <Input id={id} aria-label={label} value={text(value)} placeholder={t("Group id")} onChange={(e) => onChange(orUnset(e.target.value.trim()))} />;
  return (
    <Select id={id} aria-label={label} value={text(value)} disabled={groups.isPending} onChange={(e) => onChange(orUnset(e.target.value))}>
      <option value="">{groups.isPending ? t("Loading…") : t("Choose…")}</option>
      <ChoiceOptions choices={(groups.data ?? []).map((g) => ({ key: g.id, label: g.name }))} held={groups.isPending ? [] : [text(value)]} />
    </Select>
  );
}

function PersonInput({ id, label, value, onChange }: { id: string; label: string; value: unknown; onChange: (value: unknown) => void }) {
  if (!useCanReadPeople()) return <Input id={id} aria-label={label} value={text(value)} placeholder={t("Person id")} onChange={(e) => onChange(orUnset(e.target.value.trim()))} />;
  return (
    <div role="group" aria-label={label}>
      <PersonFieldInput id={id} value={value} invalid={false} disabled={false} onChange={(v) => onChange(v ?? undefined)} />
    </div>
  );
}

/** The value a command sets, with the input its field's type calls for. */
export function PatchValueInput({ field, id, value, parentValue, onChange, label = t("{name} value", { name: field.label }) }: PatchValueInputProps) {
  const common = { id, "aria-label": label };
  switch (field.kind) {
    case "choice": {
      // Without a parent in the command, the item's own decides what fits, so every choice is offered.
      const choices = field.parentPath && typeof parentValue === "string" ? field.choices.filter((c) => c.parentKey === parentValue) : field.choices;
      return (
        <Select {...common} value={text(value)} onChange={(e) => onChange(orUnset(e.target.value))}>
          <option value="">{t("Choose…")}</option>
          <ChoiceOptions choices={choices} held={[text(value)]} />
        </Select>
      );
    }
    case "level":
      return (
        <Select {...common} value={typeof value === "number" ? String(value) : ""} onChange={(e) => onChange(e.target.value === "" ? undefined : Number(e.target.value))}>
          <option value="">{t("Choose…")}</option>
          <ChoiceOptions choices={field.choices} held={typeof value === "number" ? [String(value)] : []} />
        </Select>
      );
    case "multiChoice": {
      const held = Array.isArray(value) ? (value as string[]) : [];
      return (
        <Select {...common} multiple className="h-auto" value={held} onChange={(e) => onChange(e.target.selectedOptions.length === 0 ? undefined : Array.from(e.target.selectedOptions, (o) => o.value))}>
          <ChoiceOptions choices={field.choices} held={held} />
        </Select>
      );
    }
    case "boolean":
      return (
        <Select {...common} value={typeof value === "boolean" ? String(value) : ""} onChange={(e) => onChange(e.target.value === "" ? undefined : e.target.value === "true")}>
          <option value="">{t("Choose…")}</option>
          <option value="true">{t("Yes")}</option>
          <option value="false">{t("No")}</option>
        </Select>
      );
    case "number":
    case "wholeNumber":
      return (
        <Input
          {...common}
          type="number"
          step={field.kind === "wholeNumber" ? 1 : "any"}
          value={typeof value === "number" ? value : ""}
          onChange={(e) => onChange(e.target.value === "" ? undefined : e.target.valueAsNumber)}
        />
      );
    case "date":
      return <Input {...common} type="date" value={text(value)} onChange={(e) => onChange(orUnset(e.target.value))} />;
    case "dateTime":
      return (
        <Input
          {...common}
          type="datetime-local"
          value={toLocalInput(value)}
          onChange={(e) => onChange(e.target.value === "" ? undefined : new Date(e.target.value).toISOString())}
        />
      );
    case "longText":
      return <Textarea {...common} value={text(value)} maxLength={field.maxLength} onChange={(e) => onChange(orUnset(e.target.value))} />;
    case "group":
      return <GroupInput id={id} label={label} value={value} onChange={onChange} />;
    case "person":
      return <PersonInput id={id} label={label} value={value} onChange={onChange} />;
    default:
      return <Input {...common} value={text(value)} maxLength={field.maxLength} onChange={(e) => onChange(orUnset(e.target.value))} />;
  }
}
