import { FileText, ListChecks } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FormSection } from "@/forms/FormSection";
import { useId, useState, type FormEvent } from "react";
import { usePerson, type ApprovalPolicy, type ApprovalPolicyRequest, type ApproverSource } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { PersonPicker } from "@/workItems/PersonPicker";
import { buildApprovalPolicyRequest, maxStages, moveStage, newStage, sources, toRows, type PolicyCoreType, type StageRow } from "./policyModel";
import { t } from "@/i18n/i18n";

export interface Choice {
  key: string;
  label: string;
}

interface Props {
  initial?: ApprovalPolicy;
  /** Active values of the change_type list. */
  changeTypes: readonly Choice[];
  /** Groups to choose from, by key; null when the caller can't read the directory (keys are typed instead). */
  groups: readonly Choice[] | null;
  /** Whether people can be looked up by name (people.read); otherwise their ids are typed. */
  canReadPeople: boolean;
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (request: ApprovalPolicyRequest) => void;
}

function PersonInput({ id, personId, canReadPeople, onChange }: { id: string; personId: string; canReadPeople: boolean; onChange: (id: string) => void }) {
  const person = usePerson(personId === "" ? null : personId, { enabled: canReadPeople });
  if (!canReadPeople) {
    return <Input id={id} value={personId} onChange={(e) => onChange(e.target.value)} placeholder={t("Person id")} className="font-mono" />;
  }
  const value = personId === "" ? null : { id: personId, displayName: person.data?.displayName ?? (person.isError ? t("Unknown person ({id})", { id: personId }) : t("Loading…")) };
  return <PersonPicker id={id} value={value} onChange={(picked) => onChange(picked?.id ?? "")} />;
}

function StageEditor({
  row,
  index,
  count,
  groups,
  canReadPeople,
  onChange,
  onMove,
  onRemove,
}: {
  row: StageRow;
  index: number;
  count: number;
  groups: readonly Choice[] | null;
  canReadPeople: boolean;
  onChange: (row: StageRow) => void;
  onMove: (delta: -1 | 1) => void;
  onRemove: () => void;
}) {
  const id = useId();
  const knownGroup = groups === null || row.groupKey === "" || groups.some((g) => g.key === row.groupKey);
  return (
    <li className="grid gap-3 rounded-md border p-3">
      <div className="flex items-center justify-between gap-2">
        <span className="text-sm font-medium">{t("Stage {n}", { n: index + 1 })}</span>
        <div className="flex gap-1">
          <Button type="button" size="sm" variant="ghost" disabled={index === 0} onClick={() => onMove(-1)} aria-label={t("Move stage {n} up", { n: index + 1 })}>
            ↑
          </Button>
          <Button type="button" size="sm" variant="ghost" disabled={index === count - 1} onClick={() => onMove(1)} aria-label={t("Move stage {n} down", { n: index + 1 })}>
            ↓
          </Button>
          <Button type="button" size="sm" variant="ghost" onClick={onRemove} aria-label={t("Remove stage {n}", { n: index + 1 })}>
            {t("Remove")}
          </Button>
        </div>
      </div>
      <div className="grid gap-3 sm:grid-cols-3">
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-name`}>{t("Name")}</Label>
          <Input id={`${id}-name`} value={row.name} onChange={(e) => onChange({ ...row, name: e.target.value })} placeholder={t("Change advisory board")} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-key`}>{t("Key")}</Label>
          <Input id={`${id}-key`} value={row.key} onChange={(e) => onChange({ ...row, key: e.target.value })} className="font-mono" />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-source`}>{t("Approved by")}</Label>
          <Select id={`${id}-source`} value={row.source} onChange={(e) => onChange({ ...row, source: e.target.value as ApproverSource })}>
            {sources.map((s) => (
              <option key={s.value} value={s.value}>
                {s.label}
              </option>
            ))}
          </Select>
        </div>
        {row.source === "Group" && (
          <div className="grid gap-1.5 sm:col-span-3">
            <Label htmlFor={`${id}-group`}>{t("Group")}</Label>
            {groups === null ? (
              <Input id={`${id}-group`} value={row.groupKey} onChange={(e) => onChange({ ...row, groupKey: e.target.value })} placeholder={t("Group key, e.g. cab")} className="font-mono" />
            ) : (
              <Select id={`${id}-group`} value={row.groupKey} onChange={(e) => onChange({ ...row, groupKey: e.target.value })}>
                <option value="">{t("Choose…")}</option>
                {!knownGroup && <option value={row.groupKey}>{t("{key} (doesn't exist)", { key: row.groupKey })}</option>}
                {groups.map((g) => (
                  <option key={g.key} value={g.key}>
                    {g.label}
                  </option>
                ))}
              </Select>
            )}
            {!knownGroup && <p className="text-xs text-destructive">{t("No group has this key. Requests under this policy are refused until it exists.")}</p>}
          </div>
        )}
        {row.source === "Person" && (
          <div className="grid gap-1.5 sm:col-span-3">
            <Label htmlFor={`${id}-person`}>{t("Person")}</Label>
            <PersonInput id={`${id}-person`} personId={row.personId} canReadPeople={canReadPeople} onChange={(personId) => onChange({ ...row, personId })} />
          </div>
        )}
        {row.source === "TeamApprovers" && (
          <div className="grid gap-1.5 sm:col-span-3">
            <Label htmlFor={`${id}-suffix`}>{t("Approvers group suffix")}</Label>
            <Input
              id={`${id}-suffix`}
              value={row.approverGroupSuffix}
              onChange={(e) => onChange({ ...row, approverGroupSuffix: e.target.value })}
              placeholder="-approvers"
              className="font-mono"
            />
            <p className="text-xs text-muted-foreground">
              {t("Members of the group keyed after the assigned team plus this (for example {example}) approve, other than the assignee. Requests are refused until a team has that group.", { example: `network${row.approverGroupSuffix.trim() || "-approvers"}` })}
            </p>
          </div>
        )}
        {row.source === "AssignmentGroup" && (
          <p className="text-xs text-muted-foreground sm:col-span-3">
            {t("Any member of the group the item is assigned to, other than its assignee, when approval is requested. To let only the people each team chooses decide, use the team's approvers group.")}
          </p>
        )}
        {row.source === "RequesterManager" && (
          <p className="text-xs text-muted-foreground sm:col-span-3">
            {t("The manager recorded for the person it's for, or the next manager up when that manager is involved in it. They need no role. Requests are refused for people without a manager.")}
          </p>
        )}
      </div>
    </li>
  );
}

export function PolicyForm({ initial, changeTypes, groups, canReadPeople, submitting, serverErrors, onSubmit }: Props) {
  const id = useId();
  const [key, setKey] = useState(initial?.key ?? "");
  const [name, setName] = useState(initial?.name ?? "");
  const [description, setDescription] = useState(initial?.description ?? "");
  const [coreTypeKey, setCoreTypeKey] = useState<PolicyCoreType>(initial?.coreTypeKey === "service_request" ? "service_request" : "change");
  const [changeType, setChangeType] = useState(initial?.changeType ?? "");
  const [isActive, setIsActive] = useState(initial?.isActive ?? true);
  const [stages, setStages] = useState<StageRow[]>(() => (initial ? toRows(initial.stages) : [newStage([])]));
  const [attempted, setAttempted] = useState(false);

  const built = buildApprovalPolicyRequest({ key, name, description, coreTypeKey, changeType, isActive, stages });
  const localError = attempted && "error" in built ? built.error : undefined;
  const serverMessages = Object.entries(serverErrors);
  // A policy may keep a change type that has since been deactivated in the list.
  const typeChoices = changeType !== "" && !changeTypes.some((c) => c.key === changeType) ? [...changeTypes, { key: changeType, label: t("{name} (inactive)", { name: changeType }) }] : changeTypes;

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if ("request" in built) onSubmit(built.request);
  };

  return (
    <form className="grid gap-4" onSubmit={submit} noValidate>
      <FormSection title={t("Basics")} icon={FileText} className="sm:grid-cols-2">
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-name`}>{t("Name")}</Label>
          <Input id={`${id}-name`} value={name} onChange={(e) => setName(e.target.value)} placeholder={t("Normal change")} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-key`}>{t("Key")}</Label>
          <Input id={`${id}-key`} value={key} disabled={initial !== undefined} onChange={(e) => setKey(e.target.value)} placeholder="normal_change" className="font-mono" />
        </div>
        <div className="grid h-fit gap-1.5">
          <Label htmlFor={`${id}-covers`}>{t("Covers")}</Label>
          <Select id={`${id}-covers`} value={coreTypeKey} disabled={initial !== undefined} onChange={(e) => setCoreTypeKey(e.target.value as PolicyCoreType)}>
            <option value="change">{t("Changes")}</option>
            <option value="service_request">{t("Catalog requests")}</option>
          </Select>
          {coreTypeKey === "service_request" && <p className="text-xs text-muted-foreground">{t("Choose this policy on each catalog item that needs it.")}</p>}
        </div>
        {coreTypeKey === "change" && <div className="grid gap-1.5">
          <Label htmlFor={`${id}-change-type`}>{t("Change type")}</Label>
          <Select id={`${id}-change-type`} value={changeType} onChange={(e) => setChangeType(e.target.value)}>
            <option value="">{t("Choose…")}</option>
            {typeChoices.map((c) => (
              <option key={c.key} value={c.key}>
                {c.label}
              </option>
            ))}
          </Select>
          <p className="text-xs text-muted-foreground">{t("Changes of this type need the approval below before work starts.")}</p>
        </div>}
        <div className="grid gap-1.5 sm:col-span-2">
          <Label htmlFor={`${id}-description`}>{t("Description")}</Label>
          <Textarea id={`${id}-description`} className="min-h-16" value={description} onChange={(e) => setDescription(e.target.value)} />
        </div>
      </FormSection>

      <FormSection title={t("Stages")} icon={ListChecks}>
        <p className="text-xs text-muted-foreground">
          {t("Approval goes through the stages in order. Any one approver approves a stage; a single rejection rejects the request. Nobody approves more than one stage of a request.")}
        </p>
        <ol className="grid gap-3 empty:hidden">
          {stages.map((row, index) => (
            <StageEditor
              // Positions identify rows while editing; keys are user-editable and may briefly collide.
              key={index}
              row={row}
              index={index}
              count={stages.length}
              groups={groups}
              canReadPeople={canReadPeople}
              onChange={(next) => setStages(stages.map((r, i) => (i === index ? next : r)))}
              onMove={(delta) => setStages(moveStage(stages, index, delta))}
              onRemove={() => setStages(stages.filter((_, i) => i !== index))}
            />
          ))}
        </ol>
        <div>
          <Button type="button" variant="outline" size="sm" disabled={stages.length >= maxStages} onClick={() => setStages([...stages, newStage(stages)])}>
            {t("Add stage")}
          </Button>
        </div>
      </FormSection>

      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={isActive} onChange={(e) => setIsActive(e.target.checked)} />
        {t("Active")}
      </label>

      {(localError || serverMessages.length > 0) && (
        <FormAlert>
          {localError && <p>{localError}</p>}
          {serverMessages.map(([path, message]) => (
            <p key={path}>
              {path ? `${path}: ` : ""}
              {message}
            </p>
          ))}
        </FormAlert>
      )}

      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? t("Saving…") : initial ? t("Save policy") : t("Create policy")}
        </Button>
      </FormActions>
    </form>
  );
}
