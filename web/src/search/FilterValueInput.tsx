import { useGroups } from "@/api/queries";
import { Input, Select } from "@/components/ui/input";
import { PatchValueInput } from "@/workItemCommands/PatchValueInput";
import { useCanReadPeople } from "@/workItems/useCanReadPeople";
import type { FieldChoice } from "@/workItems/fieldCatalog";
import { isSpan, takesList, takesNoValue, takesSpan, timeUnits, type ConditionNode, type Span } from "./filterModel";
import type { SearchField } from "./searchFields";
import { t } from "@/i18n/i18n";

const unitNames: Readonly<Record<Span["unit"], string>> = { minutes: t("minutes"), hours: t("hours"), days: t("days"), weeks: t("weeks") };

interface FilterValueInputProps {
  field: SearchField;
  node: ConditionNode;
  id: string;
  /** Names the input for screen readers, such as "Condition 2 value". */
  label: string;
  onChange: (value: unknown) => void;
}

/** Tick boxes for an "any of" list. Values that are no longer offered stay ticked until someone clears them. */
function ChoiceList({ label, choices, value, numeric, onChange }: { label: string; choices: readonly FieldChoice[]; value: unknown; numeric: boolean; onChange: (value: unknown) => void }) {
  const held = Array.isArray(value) ? value.map(String) : [];
  const gone = held.filter((key) => !choices.some((c) => c.key === key)).map((key) => ({ key, label: t("{name} (not offered)", { name: key }) }));
  const toggle = (key: string, on: boolean) => {
    const next = on ? [...held, key] : held.filter((k) => k !== key);
    onChange(next.length === 0 ? undefined : numeric ? next.map(Number) : next);
  };
  return (
    <fieldset aria-label={label} className="flex max-h-40 flex-wrap gap-x-4 gap-y-1 overflow-y-auto rounded-md border bg-background px-3 py-2">
      {[...choices, ...gone].map((c) => (
        <label key={c.key} className="flex items-center gap-1.5">
          <input type="checkbox" checked={held.includes(c.key)} onChange={(e) => toggle(c.key, e.target.checked)} />
          {c.label}
        </label>
      ))}
    </fieldset>
  );
}

/** Groups are picked by name, which needs people.read; without it their ids are typed. */
function GroupList({ id, label, value, onChange }: { id: string; label: string; value: unknown; onChange: (value: unknown) => void }) {
  const canRead = useCanReadPeople();
  const groups = useGroups({ enabled: canRead });
  if (!canRead || groups.isError) {
    const typed = (text: string) => {
      const ids = text.split(",").map((part) => part.trim());
      return ids.every((part) => part === "") ? undefined : ids;
    };
    return <Input id={id} aria-label={label} placeholder={t("Group ids, separated by commas")} value={Array.isArray(value) ? value.join(", ") : ""} onChange={(e) => onChange(typed(e.target.value))} />;
  }
  if (groups.isPending) return <p className="py-2 text-muted-foreground">{t("Loading groups…")}</p>;
  return <ChoiceList label={label} choices={groups.data.map((g) => ({ key: g.id, label: g.name }))} value={value} numeric={false} onChange={onChange} />;
}

function SpanInput({ id, label, value, onChange }: { id: string; label: string; value: unknown; onChange: (value: Partial<Span>) => void }) {
  const span: Partial<Span> = isSpan(value) ? value : { unit: (value as Partial<Span> | undefined)?.unit ?? "days" };
  return (
    <div className="flex gap-2">
      <Input
        id={id}
        aria-label={label}
        type="number"
        min={0}
        step={1}
        className="w-24"
        value={span.amount ?? ""}
        onChange={(e) => onChange({ unit: span.unit, amount: e.target.value === "" ? undefined : e.target.valueAsNumber })}
      />
      <Select aria-label={t("{name} unit", { name: label })} className="w-32" value={span.unit} onChange={(e) => onChange({ ...span, unit: e.target.value as Span["unit"] })}>
        {timeUnits.map((unit) => (
          <option key={unit} value={unit}>
            {unitNames[unit]}
          </option>
        ))}
      </Select>
    </div>
  );
}

/** The value a condition compares with, in the input its field and operator call for. */
export function FilterValueInput({ field, node, id, label, onChange }: FilterValueInputProps) {
  const { operator, value } = node;
  if (takesNoValue(operator)) return null;
  if (takesSpan(operator)) return <SpanInput id={id} label={label} value={value} onChange={onChange} />;
  if (takesList(operator)) {
    return field.kind === "group" ? (
      <GroupList id={id} label={label} value={value} onChange={onChange} />
    ) : (
      <ChoiceList label={label} choices={field.choices} value={value} numeric={field.kind === "level"} onChange={onChange} />
    );
  }
  // A search finds part of a long text, so one line is enough.
  return <PatchValueInput field={field.kind === "longText" ? { ...field, kind: "text", maxLength: undefined } : field} id={id} label={label} value={value} parentValue={undefined} onChange={onChange} />;
}
