import { Asterisk } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormSection } from "@/forms/FormSection";
import { useId, useMemo, useState, type FormEvent } from "react";
import type { ResolvedType } from "@/api/client";
import type { AddFieldRequest, FieldDefinition, FieldType, TypeSummary } from "@/api/configuration";
import { ConditionBuilder } from "@/automation/ConditionBuilder";
import { keyFromLabel } from "@/catalog/itemModel";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { FieldError } from "@/forms/FieldError";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { TypeOptions } from "./TypeOptions";
import { buildField, fieldLimits, fieldTypeLabels, isChoice, isText, recordConditionFields, toFieldInput, type FieldInputValues, type Requirement } from "./typeModel";

interface Props {
  type: ResolvedType;
  /** The field being changed; what it holds and its key stay. */
  existing?: FieldDefinition;
  types: readonly TypeSummary[];
  lists: readonly { key: string; name: string }[];
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (request: AddFieldRequest) => void;
  onCancel: () => void;
}

const requirements: readonly { value: Requirement; label: string }[] = [
  { value: "never", label: "Optional" },
  { value: "always", label: "Always required" },
  { value: "when", label: "Required when…" },
];

const blank: Omit<FieldInputValues, "key"> = {
  label: "",
  type: "Text",
  description: "",
  requirement: "never",
  requiredWhen: null,
  conditionValid: true,
  listKey: "",
  options: "",
  referenceTypeKey: "",
  maxLength: "",
  isIndexed: false,
  sortOrder: "0",
};

/** Adds a field to a type, or changes one of its own. */
export function FieldForm({ type, existing, types, lists, submitting, serverErrors, onSubmit, onCancel }: Props) {
  const id = useId();
  const [input, setInput] = useState<typeof blank>(() => (existing ? toFieldInput(existing) : blank));
  const [typedKey, setTypedKey] = useState(existing?.key);
  const [attempted, setAttempted] = useState(false);
  const conditionFields = useMemo(() => recordConditionFields(type), [type]);

  const key = typedKey ?? keyFromLabel(input.label);
  const built = buildField({ ...input, key }, existing);
  const messages: Readonly<Record<string, string>> = attempted && "errors" in built ? built.errors : serverErrors;
  const set = (change: Partial<typeof blank>) => setInput((current) => ({ ...current, ...change }));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if ("request" in built) onSubmit(built.request);
  };

  return (
    <form className="grid gap-4" noValidate onSubmit={submit} aria-label={existing ? "Edit field" : "New field"}>
      <div className="grid items-start gap-4 sm:grid-cols-2">
        <FormRow id={`${id}-label`} label="Label" required message={messages.label}>
          <Input id={`${id}-label`} value={input.label} maxLength={fieldLimits.label} placeholder="Cost centre" {...invalidProps(`${id}-label`, messages.label)} onChange={(e) => set({ label: e.target.value })} />
        </FormRow>
        <FormRow id={`${id}-key`} label="Key" required hint={existing ? undefined : "Permanent: records store the field's value under it."} message={messages.key}>
          <Input id={`${id}-key`} value={key} disabled={existing !== undefined} className="font-mono" {...invalidProps(`${id}-key`, messages.key)} onChange={(e) => setTypedKey(e.target.value)} />
        </FormRow>
        <FormRow id={`${id}-type`} label="Holds" required hint={existing ? undefined : "Can't change once the field is saved."} message={messages.type}>
          <Select id={`${id}-type`} value={input.type} disabled={existing !== undefined} {...invalidProps(`${id}-type`, messages.type)} onChange={(e) => set({ type: e.target.value as FieldType })}>
            {Object.entries(fieldTypeLabels).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </Select>
        </FormRow>
        {isText(input.type) && (
          <FormRow id={`${id}-max`} label="Longest text allowed" hint={`In characters. Leave empty for the usual limit.${existing ? " It can grow but not shrink." : ""}`} message={messages.maxLength}>
            <Input id={`${id}-max`} type="number" min={1} max={fieldLimits.maxLength} value={input.maxLength} {...invalidProps(`${id}-max`, messages.maxLength)} onChange={(e) => set({ maxLength: e.target.value })} />
          </FormRow>
        )}
        {input.type === "Reference" && (
          <FormRow id={`${id}-reference`} label="Records of type" required message={messages.referenceTypeKey}>
            <Select id={`${id}-reference`} value={input.referenceTypeKey} disabled={existing !== undefined} {...invalidProps(`${id}-reference`, messages.referenceTypeKey)} onChange={(e) => set({ referenceTypeKey: e.target.value })}>
              <option value="">Choose…</option>
              <TypeOptions types={types} />
            </Select>
          </FormRow>
        )}
        {isChoice(input.type) && (
          <FormRow id={`${id}-list`} label="Options from" hint={existing ? undefined : "Values of a list can be renamed and retired later; options typed here can only be added to."} message={messages.listKey}>
            <Select id={`${id}-list`} value={input.listKey} disabled={existing !== undefined} {...invalidProps(`${id}-list`, messages.listKey)} onChange={(e) => set({ listKey: e.target.value })}>
              <option value="">Typed here</option>
              {lists.map((l) => (
                <option key={l.key} value={l.key}>
                  List: {l.name}
                </option>
              ))}
            </Select>
          </FormRow>
        )}
        {isChoice(input.type) && input.listKey === "" && (
          <div className="sm:col-span-2">
            <FormRow id={`${id}-options`} label="Options, one per line" required hint={existing ? "Add or reorder options. Ones already there stay, because records may use them." : undefined} message={messages.options}>
              <Textarea id={`${id}-options`} value={input.options} {...invalidProps(`${id}-options`, messages.options)} onChange={(e) => set({ options: e.target.value })} />
            </FormRow>
          </div>
        )}
        <div className="sm:col-span-2">
          <FormRow id={`${id}-description`} label="Help text" hint="Shown under the field on forms." message={messages.description}>
            <Input
              id={`${id}-description`}
              value={input.description}
              maxLength={fieldLimits.description}
              {...invalidProps(`${id}-description`, messages.description)}
              onChange={(e) => set({ description: e.target.value })}
            />
          </FormRow>
        </div>
      </div>

      <FormSection title="Required" icon={Asterisk}>
        <div className="flex flex-wrap gap-4">
          {requirements.map((r) => (
            <label key={r.value} className="flex items-center gap-2 text-sm">
              <input type="radio" name={`${id}-required`} checked={input.requirement === r.value} onChange={() => set({ requirement: r.value })} />
              {r.label}
            </label>
          ))}
        </div>
        {input.requirement === "when" && (
          <ConditionBuilder
            fields={conditionFields}
            initial={input.requiredWhen}
            emptyText="Add the conditions under which people must fill in this field."
            onChange={(requiredWhen, conditionValid) => set({ requiredWhen, conditionValid })}
          />
        )}
        <FieldError id={`${id}-required`} message={messages.requiredWhen} />
      </FormSection>

      <div className="grid items-start gap-4 sm:grid-cols-2">
        <FormRow id={`${id}-order`} label="Order" hint="Lower comes first on forms, within the type's own fields." message={messages.sortOrder}>
          <Input id={`${id}-order`} type="number" value={input.sortOrder} {...invalidProps(`${id}-order`, messages.sortOrder)} onChange={(e) => set({ sortOrder: e.target.value })} />
        </FormRow>
        <label className="flex items-center gap-2 text-sm sm:pt-8">
          <input type="checkbox" checked={input.isIndexed} onChange={(e) => set({ isIndexed: e.target.checked })} />
          People often look records up by this field
        </label>
      </div>

      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Saving…" : existing ? "Save field" : "Add field"}
        </Button>
        <Button variant="outline" onClick={onCancel}>
          Cancel
        </Button>
      </FormActions>
    </form>
  );
}
