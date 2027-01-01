import { FileText } from "lucide-react";
import { FormSection } from "./FormSection";
import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { invalidProps } from "./invalidProps";
import { useMemo, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { evaluateForm, withoutHidden, type Field, type FormRecord, type Rule } from "./formRules";
import { ExtensionFields } from "./ExtensionFields";
import { FormRow } from "./FormRow";
import { priorityChoices } from "@/workItems/priority";
import { ItilFieldsInput } from "@/workItems/ItilFieldsInput";
import { orderErrors, type CoreField, type ItilValues } from "@/workItems/itilModel";
import type { PickedPerson } from "@/workItems/PersonPicker";
import { t } from "@/i18n/i18n";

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
  /** Helps people who don't set priorities every day. */
  priorityHint?: string;
  /** What the form starts with, to change something saved earlier. */
  initial?: { record: FormRecord; itil: ItilValues };
  /** More inputs, saved with the same button. */
  children?: ReactNode;
  submitLabel?: string;
  onSubmit: (record: FormRecord, itil: ItilValues) => void;
}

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
  priorityHint,
  initial,
  children,
  submitLabel = t("Create"),
  onSubmit,
}: MetadataFormProps) {
  const [record, setRecord] = useState<FormRecord>(initial?.record ?? { typeKey, title: "", description: "", priority: 3, ext: {} });
  const [itil, setItil] = useState<ItilValues>(initial?.itil ?? {});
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
      <FormSection title={t("Basics")} icon={FileText}>
        <FormRow id="title" label={t("Title")} required message={messageFor("title")}>
          <Input
            id="title"
            value={record.title}
            maxLength={200}
            aria-required
            {...invalidProps("title", messageFor("title"))}
            onChange={(e) => update("title", { title: e.target.value })}
          />
        </FormRow>

        <FormRow id="description" label={t("Description")} message={messageFor("description")}>
          <Textarea id="description" {...invalidProps("description", messageFor("description"))} value={record.description} onChange={(e) => update("description", { description: e.target.value })} />
        </FormRow>

        <FormRow id="priority" label={t("Priority")} hint={priorityHint} message={messageFor("priority")}>
          <Select id="priority" {...invalidProps("priority", messageFor("priority"))} value={record.priority ?? ""} onChange={(e) => update("priority", { priority: Number(e.target.value) })}>
            {priorityChoices.map((p) => (
              <option key={p.value} value={p.value}>
                {p.label}
              </option>
            ))}
          </Select>
        </FormRow>
      </FormSection>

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

      <ExtensionFields fields={fields} evaluation={evaluation} messageFor={messageFor} onChange={setExt} />

      {children}

      {recordError && (
        <FormAlert>
          {recordError}
        </FormAlert>
      )}

      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? t("Saving…") : submitLabel}
        </Button>
      </FormActions>
    </form>
  );
}
