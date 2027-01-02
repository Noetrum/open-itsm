import { useState } from "react";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { PatchBuilder } from "@/workItemCommands/PatchBuilder";
import { PatchValueInput } from "@/workItemCommands/PatchValueInput";
import { TypeSelect } from "@/workItems/TypeSelect";
import { ruleAssignments } from "./assignmentFields";
import { actionKinds, emptyDraft, fromDraft, notifyRecipients, type ActionDraft, type ActionKind, type WebhookTarget } from "./actionModel";
import { t } from "@/i18n/i18n";

interface Props {
  drafts: readonly ActionDraft[];
  /** The rule's type, whose fields actions set. */
  typeKey: string;
  statuses: readonly { key: string; label: string }[];
  /** Webhooks that accept automation calls; empty while loading or when none have opted in. */
  webhookTargets?: readonly WebhookTarget[];
  onChange: (drafts: ActionDraft[]) => void;
}

const maxActions = 10;

const groupField = { path: "assignmentGroupId", label: t("Assignment group"), kind: "group", choices: [], clearable: true } as const;
const personField = { path: "assigneeId", label: t("Assignee"), kind: "person", choices: [], clearable: true } as const;

let lastKey = 0;

const idText = (value: unknown) => (typeof value === "string" ? value : "");

/** Edits a rule's actions in order. Each kind shows only the inputs it accepts; the server re-validates all of them. */
export function ActionsEditor({ drafts, typeKey, statuses, webhookTargets = [], onChange }: Props) {
  const set = (index: number, change: Partial<ActionDraft>) => onChange(drafts.map((d, i) => (i === index ? { ...d, ...change } : d)));
  // Each action's inputs keep their own state, so they need a name that moves with them.
  const [keys, setKeys] = useState(() => drafts.map(() => ++lastKey));
  const move = (index: number, by: number) => {
    const order = [...keys];
    order.splice(index + by, 0, ...order.splice(index, 1));
    setKeys(order);
    const next = [...drafts];
    const [item] = next.splice(index, 1);
    next.splice(index + by, 0, item);
    onChange(next);
  };

  return (
    <div className="grid gap-3">
      {drafts.length === 0 && <p className="text-sm text-muted-foreground">{t("Add at least one action.")}</p>}
      {drafts.map((draft, index) => {
        const n = index + 1;
        const id = `action-${n}`;
        const result = fromDraft(draft);
        return (
          <fieldset key={keys[index]} className="grid gap-3 rounded-md border border-border p-3">
            <legend className="px-1 text-sm font-semibold text-label">{t("Action {n}", { n })}</legend>
            <div className="flex flex-wrap items-center gap-2">
              <Select
                aria-label={t("Action {n} kind", { n })}
                className="w-48"
                value={draft.kind}
                onChange={(e) => set(index, { ...emptyDraft(e.target.value as ActionKind) })}
              >
                {actionKinds.map((k) => (
                  <option key={k.kind} value={k.kind}>
                    {k.label}
                  </option>
                ))}
              </Select>
              <Button variant="ghost" size="sm" aria-label={t("Move action {n} up", { n })} disabled={index === 0} onClick={() => move(index, -1)}>
                ↑
              </Button>
              <Button variant="ghost" size="sm" aria-label={t("Move action {n} down", { n })} disabled={index === drafts.length - 1} onClick={() => move(index, 1)}>
                ↓
              </Button>
              <Button variant="ghost" size="sm" aria-label={t("Remove action {n}", { n })} onClick={() => {
                  setKeys(keys.filter((_, i) => i !== index));
                  onChange(drafts.filter((_, i) => i !== index));
                }}
              >
                {t("Remove")}
              </Button>
            </div>

            {draft.kind === "SetFields" && (
              <PatchBuilder
                typeKey={typeKey}
                dialect={ruleAssignments}
                text={draft.assignments}
                onChange={(assignments, waiting) => set(index, { assignments, waiting: waiting ?? "" })}
              />
            )}

            {draft.kind === "Assign" && (
              <div className="grid gap-3 sm:grid-cols-2">
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-group`}>{t("Assignment group")}</Label>
                  <PatchValueInput field={groupField} id={`${id}-group`} label={t("Assignment group")} value={draft.assignmentGroupId} parentValue={undefined} onChange={(value) => set(index, { assignmentGroupId: idText(value) })} />
                </div>
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-assignee`}>{t("Assignee (optional)")}</Label>
                  <PatchValueInput field={personField} id={`${id}-assignee`} label={t("Assignee")} value={draft.assigneeId} parentValue={undefined} onChange={(value) => set(index, { assigneeId: idText(value) })} />
                </div>
              </div>
            )}

            {draft.kind === "SetStatus" && (
              <div className="grid gap-1.5">
                <Label htmlFor={`${id}-status`}>{t("Status")}</Label>
                {statuses.length > 0 ? (
                  <Select id={`${id}-status`} value={draft.status} onChange={(e) => set(index, { status: e.target.value })}>
                    <option value="">{t("(choose)")}</option>
                    {statuses.map((s) => (
                      <option key={s.key} value={s.key}>
                        {s.label}
                      </option>
                    ))}
                  </Select>
                ) : (
                  <Input id={`${id}-status`} value={draft.status} onChange={(e) => set(index, { status: e.target.value })} />
                )}
                <p className="text-xs text-muted-foreground">{t("The type's lifecycle must allow the move, or the run fails.")}</p>
              </div>
            )}

            {draft.kind === "CreateWorkItem" && (
              <div className="grid gap-3 sm:grid-cols-2">
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-type`}>{t("Type")}</Label>
                  <TypeSelect id={`${id}-type`} value={draft.typeKey} onChange={(typeKey) => set(index, { typeKey })} />
                </div>
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-priority`}>{t("Priority")}</Label>
                  <Input id={`${id}-priority`} type="number" min={1} max={5} value={draft.priority} onChange={(e) => set(index, { priority: e.target.value })} />
                </div>
                <div className="grid gap-1.5 sm:col-span-2">
                  <Label htmlFor={`${id}-title`}>{t("Title")}</Label>
                  <Input
                    id={`${id}-title`}
                    value={draft.title}
                    onChange={(e) => set(index, { title: e.target.value })}
                    placeholder={t("{text} or {expression}", { text: t("Review"), expression: '{"cat": ["Review: ", {"var": "number"}]}' })}
                  />
                </div>
                <div className="grid gap-1.5 sm:col-span-2">
                  <Label htmlFor={`${id}-description`}>{t("Description")}</Label>
                  <Input id={`${id}-description`} value={draft.description} onChange={(e) => set(index, { description: e.target.value })} />
                </div>
                <div className="grid gap-1.5 sm:col-span-2">
                  <Label htmlFor={`${id}-ext`}>{t("Extension fields")}</Label>
                  <Textarea id={`${id}-ext`} className="font-mono text-xs" value={draft.ext} onChange={(e) => set(index, { ext: e.target.value })} placeholder="{}" />
                </div>
                <p className="text-xs text-muted-foreground sm:col-span-2">
                  {t("The new item has the same requester. Text starting with {brace} is read as a JSON Logic expression.", { brace: "{" })}
                </p>
              </div>
            )}

            {draft.kind === "AddNote" && (
              <div className="grid gap-3">
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-visibility`}>{t("Visibility")}</Label>
                  <Select id={`${id}-visibility`} className="w-48" value={draft.visibility} onChange={(e) => set(index, { visibility: e.target.value })}>
                    <option value="">{t("(choose)")}</option>
                    <option value="Internal">{t("Internal (staff only)")}</option>
                    <option value="Public">{t("Public (the requester sees it)")}</option>
                  </Select>
                </div>
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-body`}>{t("Note")}</Label>
                  <Textarea
                    id={`${id}-body`}
                    value={draft.body}
                    onChange={(e) => set(index, { body: e.target.value })}
                    placeholder={t("{text} or {expression}", { text: t("We have your request"), expression: '{"cat": ["Escalated: ", {"var": "title"}]}' })}
                  />
                </div>
              </div>
            )}

            {draft.kind === "Notify" && (
              <div className="grid gap-3">
                <fieldset className="grid gap-1.5">
                  <legend className="text-sm font-semibold text-label">{t("Recipients")}</legend>
                  <div className="flex flex-wrap gap-4">
                    {notifyRecipients.map((r) => (
                      <label key={r.value} className="flex items-center gap-2 text-sm">
                        <input
                          type="checkbox"
                          checked={draft.recipients.includes(r.value)}
                          onChange={(e) =>
                            set(index, { recipients: e.target.checked ? [...draft.recipients, r.value] : draft.recipients.filter((x) => x !== r.value) })
                          }
                        />
                        {r.label}
                      </label>
                    ))}
                  </div>
                </fieldset>
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-message`}>{t("Message")}</Label>
                  <Textarea id={`${id}-message`} value={draft.message} onChange={(e) => set(index, { message: e.target.value })} />
                  <p className="text-xs text-muted-foreground">{t("Plain text, sent in the app and by email. Text starting with {brace} is read as a JSON Logic expression.", { brace: "{" })}</p>
                </div>
              </div>
            )}

            {draft.kind === "CallWebhook" && (
              <div className="grid gap-1.5">
                <Label htmlFor={`${id}-webhook`}>{t("Webhook")}</Label>
                <Select id={`${id}-webhook`} value={draft.webhookId} onChange={(e) => set(index, { webhookId: e.target.value })}>
                  <option value="">{t("(choose)")}</option>
                  {webhookTargets.map((w) => (
                    <option key={w.id} value={w.id}>
                      {w.isActive ? w.name : t("{name} (inactive)", { name: w.name })}
                    </option>
                  ))}
                </Select>
                <p className="text-xs text-muted-foreground">
                  {t("Sends a signed automation.webhook event with the item's id and type. Only webhooks whose owners subscribed them to automation.webhook are listed.")}
                </p>
              </div>
            )}

            {"error" in result && (
              <p role="alert" className="text-sm text-destructive">
                {result.error}
              </p>
            )}
          </fieldset>
        );
      })}
      <div>
        <Button variant="outline" size="sm" disabled={drafts.length >= maxActions} onClick={() => {
            setKeys([...keys, ++lastKey]);
            onChange([...drafts, emptyDraft("SetFields")]);
          }}
        >
          {t("Add action")}
        </Button>
      </div>
    </div>
  );
}
