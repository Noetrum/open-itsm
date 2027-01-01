import { CircleDot, Users } from "lucide-react";
import { FormSection } from "@/forms/FormSection";
import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FieldError } from "@/forms/FieldError";
import { invalidProps } from "@/forms/invalidProps";
import { useState, type FormEvent } from "react";
import { ApiError, type ResolvedType, type WorkItem } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useUpdateWorkItem } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { ExtensionFields } from "@/forms/ExtensionFields";
import { evaluateRecord, toUpdatePatch, type FormRecord } from "@/forms/formRules";
import { AssignmentInput, type Assignment } from "./AssignmentInput";
import { ItilFieldsInput } from "./ItilFieldsInput";
import { itilPatch, itilValuesOf, missingToResolve, orderErrors, statusOptions, type ItilValues } from "./itilModel";
import { priorityChoices } from "./priority";
import type { PickedPerson } from "./PersonPicker";
import { shipped, t } from "@/i18n/i18n";


function updateError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return t("Someone else changed this item. Reload it to see their changes, then try again.");
  return Object.keys(fieldErrors(error)).length > 0 ? undefined : error.message;
}

/** The saved work item as the server's rules see it, with `itil` values at the root. */
function recordOf(item: WorkItem, itil: Readonly<ItilValues>): Record<string, unknown> {
  return {
    ...itil,
    typeKey: item.typeKey,
    title: item.title,
    description: item.description,
    status: item.status,
    stateCategory: item.stateCategory,
    priority: item.priority,
    requesterId: item.requester.id,
    assignmentGroupId: item.assignmentGroup?.id ?? null,
    assigneeId: item.assignee?.id ?? null,
    ext: item.ext,
  };
}

interface WorkItemEditorProps {
  item: WorkItem;
  etag: string | undefined;
  type: ResolvedType;
  canReadPeople: boolean;
  /** Holds workitems.assign in some scope; the server decides whether that scope covers this item. */
  canAssign?: boolean;
  onDone: () => void;
}

/**
 * Edits status, priority, the type's built-in ITIL fields and its extension fields (with the type's rules applied
 * live). Sends only what changed, as a merge patch with If-Match. Resolving needs the resolution fields, which
 * the server checks again, along with the rules.
 */
export function WorkItemEditor({ item: current, etag: currentEtag, type, canReadPeople, canAssign = false, onDone }: WorkItemEditorProps) {
  // Edit against the version the form opened with: a background refetch mustn't move the baseline
  // (or the ETag) under the user, or their save could silently overwrite someone else's change.
  const [{ item, etag }] = useState({ item: current, etag: currentEtag });
  const update = useUpdateWorkItem(item.id);
  const [original] = useState(() => itilValuesOf(item));
  const [status, setStatus] = useState(item.status);
  const [priority, setPriority] = useState(item.priority);
  const [assignment, setAssignment] = useState<Assignment>({ groupId: item.assignmentGroup?.id ?? null, assigneeId: item.assignee?.id ?? null });
  const [itil, setItil] = useState<ItilValues>(original);
  const [requestedFor, setRequestedFor] = useState<PickedPerson | null>(item.itil.requestedFor ?? null);
  const [ext, setExt] = useState<Record<string, unknown>>(() => ({ ...item.ext }));
  const [localErrors, setLocalErrors] = useState<Record<string, string>>({});
  const [nothingChanged, setNothingChanged] = useState(false);

  const options = statusOptions(type, item.status, item.statusLabel);
  const target = options.find((o) => o.key === status);
  const resolving = target?.stateCategory === "Resolved" || target?.stateCategory === "Closed" || (status === item.status && (item.stateCategory === "Resolved" || item.stateCategory === "Closed"));
  // Without a person lookup, requested-for can't be picked; it's shown in the summary instead.
  const fields = type.coreFields.filter((f) => f.kind !== "Person" || canReadPeople);
  const required = new Set(resolving ? type.coreFields.filter((f) => f.requiredToResolve).map((f) => f.path) : []);

  // Rules see the record as the server does: core and ITIL fields at the root, extension fields under ext.
  const evaluation = evaluateRecord(
    type.fields,
    type.rules,
    {
      ...recordOf(item, itil),
      status,
      stateCategory: target?.stateCategory ?? item.stateCategory,
      priority,
      assignmentGroupId: assignment.groupId,
      assigneeId: assignment.assigneeId,
      ext,
    },
    recordOf(item, original),
  );

  const submit = (event: FormEvent) => {
    event.preventDefault();
    const statusChanged = status !== item.status;
    const missing = resolving ? missingToResolve(type.coreFields, itil).filter((f) => statusChanged || original[f.path] !== null) : [];
    const problems = {
      ...evaluation.errors,
      ...orderErrors(type.coreFields, itil),
      ...Object.fromEntries(missing.map((f) => [f.path, t("{field} is required to resolve.", { field: shipped(f.label) })])),
    };
    if (Object.keys(problems).length > 0) {
      setLocalErrors(problems);
      return;
    }
    setLocalErrors({});

    const patch: Record<string, unknown> = { ...itilPatch(fields, original, itil) };
    // Fields the rules hide are left out, so their saved values are kept.
    const base: FormRecord = { typeKey: item.typeKey, title: item.title, description: item.description ?? "", priority: item.priority, ext: item.ext };
    const extChanges = toUpdatePatch(base, { ...base, ext }, evaluation.hidden).ext;
    if (extChanges) patch.ext = extChanges;
    if (statusChanged) patch.status = status;
    if (priority !== item.priority) patch.priority = priority;
    if (assignment.groupId !== (item.assignmentGroup?.id ?? null)) patch.assignmentGroupId = assignment.groupId;
    if (assignment.assigneeId !== (item.assignee?.id ?? null)) patch.assigneeId = assignment.assigneeId;
    if (Object.keys(patch).length === 0) {
      setNothingChanged(true);
      return;
    }
    setNothingChanged(false);
    update.mutate({ etag, patch }, { onSuccess: onDone });
  };

  const errors = { ...fieldErrors(update.error), ...localErrors };
  const general = updateError(update.error) ?? errors[""];
  // Errors on fields without an input here (hidden by a rule, or not offered) are listed together, so a refused save always says why.
  const inline = new Set([
    "",
    "status",
    "priority",
    ...(canAssign && canReadPeople ? ["assignmentGroupId", "assigneeId"] : []),
    ...fields.map((f) => f.path),
    ...type.fields.filter((f) => !evaluation.hidden.has(f.key)).map((f) => `ext.${f.key}`),
  ]);
  const otherErrors = Object.entries(errors).filter(([path]) => !inline.has(path));

  return (
    <form noValidate onSubmit={submit} className="grid gap-4" aria-label={t("Edit work item")}>
      <FormSection title={t("Progress")} icon={CircleDot} className="sm:grid-cols-2">
        <div className="grid gap-1.5">
          <Label htmlFor="edit-status">{t("Status")}</Label>
          <Select id="edit-status" value={status} {...invalidProps("edit-status", errors.status)} onChange={(e) => setStatus(e.target.value)}>
            {options.map((o) => (
              <option key={o.key} value={o.key}>
                {shipped(o.label)}
              </option>
            ))}
          </Select>
          <FieldError id="edit-status" message={errors.status} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="edit-priority">{t("Priority")}</Label>
          <Select id="edit-priority" value={priority} {...invalidProps("edit-priority", errors.priority)} onChange={(e) => setPriority(Number(e.target.value))}>
            {priorityChoices.map((p) => (
              <option key={p.value} value={p.value}>
                {p.label}
              </option>
            ))}
          </Select>
          <FieldError id="edit-priority" message={errors.priority} />
        </div>
      </FormSection>

      {/* Choosing groups and members needs the directory; without it, assignment is shown in the summary only. */}
      {canAssign && canReadPeople && (
        <FormSection title={t("Assignment")} icon={Users}>
          <AssignmentInput value={assignment} onChange={setAssignment} errors={errors} />
        </FormSection>
      )}

      {fields.length > 0 && (
        <ItilFieldsInput
          fields={fields}
          allFields={type.coreFields}
          values={itil}
          onChange={setItil}
          required={required}
          errors={errors}
          requestedFor={requestedFor}
          onRequestedForChange={setRequestedFor}
        />
      )}

      <ExtensionFields
        fields={type.fields}
        evaluation={evaluation}
        messageFor={(path) => errors[path]}
        onChange={(key, value) => setExt((current) => ({ ...current, [key]: value }))}
      />

      {otherErrors.length > 0 && (
        <FormAlert>
          {otherErrors.map(([path, message]) => (
            <p key={path}>
              {path}: {message}
            </p>
          ))}
        </FormAlert>
      )}
      {general && (
        <FormAlert>
          {general}
        </FormAlert>
      )}
      {nothingChanged && <p className="text-sm text-muted-foreground">{t("Nothing has changed.")}</p>}

      <FormActions>
        <Button type="submit" disabled={update.isPending}>
          {update.isPending ? t("Saving…") : t("Save")}
        </Button>
        <Button variant="outline" onClick={onDone} disabled={update.isPending}>
          {t("Cancel")}
        </Button>
      </FormActions>
    </form>
  );
}
