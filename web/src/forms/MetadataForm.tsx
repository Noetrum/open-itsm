import { useMemo, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { evaluateForm, withoutHidden, type Field, type FormRecord, type Rule } from "./formRules";
import { FieldInput } from "./FieldInput";
import { ItilFieldsInput } from "@/workItems/ItilFieldsInput";
import { orderErrors, type CoreField, type ItilValues } from "@/workItems/itilModel";
import type { PickedPerson } from "@/workItems/PersonPicker";

interface MetadataFormProps {
  typeKey: string;
  fields: readonly Field[];
  rules: readonly Rule[];
  submitting?: boolean;
  /** Errors returned by the server, keyed by path; shown until the field changes. */
  serverErrors?: Readonly<Record<string, string>>;
  /** Built-in ITIL fields to offer (already narrowed to what this form shows), and all of them for dependants. */
  coreFields?: readonly CoreField[];
  allCoreFields?: readonly CoreField[];
  onSubmit: (record: FormRecord, itil: ItilValues) => void;
}

const priorities = [1, 2, 3, 4, 5];
const noCoreFields: readonly CoreField[] = [];

/**
 * A create form rendered from a type's metadata. Field rules (defaults, calculated values,
 * required-when, read-only, visibility, allowed options and validation) run live through the same
 * rule engine as the server, which runs them again, plus before-save rules, on save.
 */
export function MetadataForm({
  typeKey,
  fields,
  rules,
  submitting = false,
  serverErrors = {},
  coreFields = noCoreFields,
  allCoreFields = coreFields,
  onSubmit,
}: MetadataFormProps) {
  const [record, setRecord] = useState<FormRecord>({ typeKey, title: "", description: "", priority: 3, ext: {} });
  const [itil, setItil] = useState<ItilValues>({});
  const [requestedFor, setRequestedFor] = useState<PickedPerson | null>(null);
  const [attempted, setAttempted] = useState(false);
  const [edited, setEdited] = useState<ReadonlySet<string>>(new Set());

  // Rules see built-in fields at the record root, as on the server.
  const evaluation = useMemo(() => {
    const result = evaluateForm(fields, rules, { ...itil, ...record });
    return { ...result, errors: { ...orderErrors(allCoreFields, itil), ...result.errors } };
  }, [fields, rules, record, itil, allCoreFields]);

  const messageFor = (path: string): string | undefined =>
    (attempted ? evaluation.errors[path] : undefined) ?? (edited.has(path) ? undefined : serverErrors[path]);

  const update = (path: string, next: Partial<FormRecord>) => {
    setRecord((current) => ({ ...current, ...next }));
    setEdited((current) => new Set(current).add(path));
  };

  const setExt = (key: string, value: unknown) =>
    update(`ext.${key}`, { ext: { ...record.ext, [key]: value } });

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    setAttempted(true);
    setEdited(new Set());
    if (Object.keys(evaluation.errors).length === 0) onSubmit(withoutHidden(record, evaluation.hidden), itil);
  };

  const recordError = messageFor("");
  const itilErrors: Record<string, string> = {};
  for (const { path } of coreFields) {
    const message = messageFor(path);
    if (message) itilErrors[path] = message;
  }

  return (
    <form noValidate onSubmit={handleSubmit} className="grid gap-5">
      <FormRow id="title" label="Title" required message={messageFor("title")}>
        <Input
          id="title"
          value={record.title}
          maxLength={200}
          aria-invalid={messageFor("title") ? true : undefined}
          onChange={(e) => update("title", { title: e.target.value })}
        />
      </FormRow>

      <FormRow id="description" label="Description" message={messageFor("description")}>
        <Textarea id="description" value={record.description} onChange={(e) => update("description", { description: e.target.value })} />
      </FormRow>

      <FormRow id="priority" label="Priority" message={messageFor("priority")}>
        <Select id="priority" value={record.priority ?? ""} onChange={(e) => update("priority", { priority: Number(e.target.value) })}>
          {priorities.map((p) => (
            <option key={p} value={p}>
              {p}
            </option>
          ))}
        </Select>
      </FormRow>

      {coreFields.length > 0 && (
        <ItilFieldsInput
          fields={coreFields}
          allFields={allCoreFields}
          values={itil}
          errors={itilErrors}
          requestedFor={requestedFor}
          onRequestedForChange={setRequestedFor}
          onChange={(next) => {
            const changed = Object.keys({ ...itil, ...next }).filter((k) => itil[k] !== next[k]);
            setItil(next);
            setEdited((current) => new Set([...current, ...changed]));
          }}
        />
      )}

      {fields
        .filter((field) => !evaluation.hidden.has(field.key))
        .map((field) => {
          const path = `ext.${field.key}`;
          const id = `ext-${field.key}`;
          const message = messageFor(path);
          return (
            <FormRow key={field.key} id={id} label={field.label} hint={field.description} required={evaluation.required.has(field.key)} message={message}>
              <FieldInput
                field={field}
                id={id}
                value={evaluation.ext[field.key]}
                invalid={message !== undefined}
                describedBy={message ? `${id}-message` : undefined}
                disabled={evaluation.readOnly.has(field.key)}
                options={evaluation.allowedOptions.get(field.key)}
                onChange={(value) => setExt(field.key, value)}
              />
            </FormRow>
          );
        })}

      {recordError && (
        <p role="alert" className="text-sm text-destructive">
          {recordError}
        </p>
      )}

      <div>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Saving…" : "Create"}
        </Button>
      </div>
    </form>
  );
}

interface FormRowProps {
  id: string;
  label: string;
  hint?: string | null;
  required?: boolean;
  message?: string;
  children: ReactNode;
}

function FormRow({ id, label, hint, required = false, message, children }: FormRowProps) {
  return (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>
        {label}
        {required && (
          <span className="text-destructive" aria-label="required">
            {" "}
            *
          </span>
        )}
      </Label>
      {children}
      {hint && <p className="text-xs text-muted-foreground">{hint}</p>}
      {message && (
        <p id={`${id}-message`} className="text-sm text-destructive">
          {message}
        </p>
      )}
    </div>
  );
}
