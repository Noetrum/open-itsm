import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { actionKinds, emptyDraft, fromDraft, notifyRecipients, type ActionDraft, type ActionKind, type WebhookTarget } from "./actionModel";

interface Props {
  drafts: readonly ActionDraft[];
  statuses: readonly { key: string; label: string }[];
  /** Webhooks that accept automation calls; empty while loading or when none have opted in. */
  webhookTargets?: readonly WebhookTarget[];
  onChange: (drafts: ActionDraft[]) => void;
}

const maxActions = 10;

/** Edits a rule's actions in order. Each kind shows only the inputs it accepts; the server re-validates all of them. */
export function ActionsEditor({ drafts, statuses, webhookTargets = [], onChange }: Props) {
  const set = (index: number, change: Partial<ActionDraft>) => onChange(drafts.map((d, i) => (i === index ? { ...d, ...change } : d)));
  const move = (index: number, by: number) => {
    const next = [...drafts];
    const [item] = next.splice(index, 1);
    next.splice(index + by, 0, item);
    onChange(next);
  };

  return (
    <div className="grid gap-3">
      {drafts.length === 0 && <p className="text-sm text-muted-foreground">Add at least one action.</p>}
      {drafts.map((draft, index) => {
        const n = index + 1;
        const id = `action-${n}`;
        const result = fromDraft(draft);
        return (
          <fieldset key={index} className="grid gap-3 rounded-md border border-border p-3">
            <legend className="px-1 text-sm font-medium">Action {n}</legend>
            <div className="flex flex-wrap items-center gap-2">
              <Select
                aria-label={`Action ${n} kind`}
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
              <Button variant="ghost" size="sm" aria-label={`Move action ${n} up`} disabled={index === 0} onClick={() => move(index, -1)}>
                ↑
              </Button>
              <Button variant="ghost" size="sm" aria-label={`Move action ${n} down`} disabled={index === drafts.length - 1} onClick={() => move(index, 1)}>
                ↓
              </Button>
              <Button variant="ghost" size="sm" aria-label={`Remove action ${n}`} onClick={() => onChange(drafts.filter((_, i) => i !== index))}>
                Remove
              </Button>
            </div>

            {draft.kind === "SetFields" && (
              <div className="grid gap-1.5">
                <Label htmlFor={`${id}-assignments`}>Fields to set</Label>
                <Textarea
                  id={`${id}-assignments`}
                  className="font-mono text-xs"
                  value={draft.assignments}
                  onChange={(e) => set(index, { assignments: e.target.value })}
                  placeholder='{"priority": 1, "title": {"cat": ["[URGENT] ", {"var": "title"}]}}'
                />
                <p className="text-xs text-muted-foreground">
                  Paths: title, description, priority or ext.&lt;field&gt;. Values may be JSON Logic expressions over the item.
                </p>
              </div>
            )}

            {draft.kind === "Assign" && (
              <div className="grid gap-3 sm:grid-cols-2">
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-group`}>Assignment group id</Label>
                  <Input id={`${id}-group`} value={draft.assignmentGroupId} onChange={(e) => set(index, { assignmentGroupId: e.target.value })} />
                </div>
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-assignee`}>Assignee id</Label>
                  <Input id={`${id}-assignee`} value={draft.assigneeId} onChange={(e) => set(index, { assigneeId: e.target.value })} />
                </div>
              </div>
            )}

            {draft.kind === "SetStatus" && (
              <div className="grid gap-1.5">
                <Label htmlFor={`${id}-status`}>Status</Label>
                {statuses.length > 0 ? (
                  <Select id={`${id}-status`} value={draft.status} onChange={(e) => set(index, { status: e.target.value })}>
                    <option value="">(choose)</option>
                    {statuses.map((s) => (
                      <option key={s.key} value={s.key}>
                        {s.label}
                      </option>
                    ))}
                  </Select>
                ) : (
                  <Input id={`${id}-status`} value={draft.status} onChange={(e) => set(index, { status: e.target.value })} />
                )}
                <p className="text-xs text-muted-foreground">The type&apos;s lifecycle must allow the move, or the run fails.</p>
              </div>
            )}

            {draft.kind === "CreateWorkItem" && (
              <div className="grid gap-3 sm:grid-cols-2">
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-type`}>Type</Label>
                  <Input id={`${id}-type`} value={draft.typeKey} onChange={(e) => set(index, { typeKey: e.target.value })} placeholder="task" />
                </div>
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-priority`}>Priority</Label>
                  <Input id={`${id}-priority`} type="number" min={1} max={5} value={draft.priority} onChange={(e) => set(index, { priority: e.target.value })} />
                </div>
                <div className="grid gap-1.5 sm:col-span-2">
                  <Label htmlFor={`${id}-title`}>Title</Label>
                  <Input
                    id={`${id}-title`}
                    value={draft.title}
                    onChange={(e) => set(index, { title: e.target.value })}
                    placeholder='Review or {"cat": ["Review: ", {"var": "number"}]}'
                  />
                </div>
                <div className="grid gap-1.5 sm:col-span-2">
                  <Label htmlFor={`${id}-description`}>Description</Label>
                  <Input id={`${id}-description`} value={draft.description} onChange={(e) => set(index, { description: e.target.value })} />
                </div>
                <div className="grid gap-1.5 sm:col-span-2">
                  <Label htmlFor={`${id}-ext`}>Extension fields</Label>
                  <Textarea id={`${id}-ext`} className="font-mono text-xs" value={draft.ext} onChange={(e) => set(index, { ext: e.target.value })} placeholder="{}" />
                </div>
                <p className="text-xs text-muted-foreground sm:col-span-2">
                  The new item has the same requester. Text starting with {"{"} is read as a JSON Logic expression.
                </p>
              </div>
            )}

            {draft.kind === "AddNote" && (
              <div className="grid gap-3">
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-visibility`}>Visibility</Label>
                  <Select id={`${id}-visibility`} className="w-48" value={draft.visibility} onChange={(e) => set(index, { visibility: e.target.value })}>
                    <option value="">(choose)</option>
                    <option value="Internal">Internal (staff only)</option>
                    <option value="Public">Public (the requester sees it)</option>
                  </Select>
                </div>
                <div className="grid gap-1.5">
                  <Label htmlFor={`${id}-body`}>Note</Label>
                  <Textarea
                    id={`${id}-body`}
                    value={draft.body}
                    onChange={(e) => set(index, { body: e.target.value })}
                    placeholder='We have your request or {"cat": ["Escalated: ", {"var": "title"}]}'
                  />
                </div>
              </div>
            )}

            {draft.kind === "Notify" && (
              <div className="grid gap-3">
                <fieldset className="grid gap-1.5">
                  <legend className="text-sm font-medium">Recipients</legend>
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
                  <Label htmlFor={`${id}-message`}>Message</Label>
                  <Textarea id={`${id}-message`} value={draft.message} onChange={(e) => set(index, { message: e.target.value })} />
                  <p className="text-xs text-muted-foreground">Plain text, sent in the app and by email. Text starting with {"{"} is read as a JSON Logic expression.</p>
                </div>
              </div>
            )}

            {draft.kind === "CallWebhook" && (
              <div className="grid gap-1.5">
                <Label htmlFor={`${id}-webhook`}>Webhook</Label>
                <Select id={`${id}-webhook`} value={draft.webhookId} onChange={(e) => set(index, { webhookId: e.target.value })}>
                  <option value="">(choose)</option>
                  {webhookTargets.map((t) => (
                    <option key={t.id} value={t.id}>
                      {t.isActive ? t.name : `${t.name} (inactive)`}
                    </option>
                  ))}
                </Select>
                <p className="text-xs text-muted-foreground">
                  Sends a signed automation.webhook event with the item&apos;s id and type. Only webhooks whose owners subscribed them to
                  automation.webhook are listed.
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
        <Button variant="outline" size="sm" disabled={drafts.length >= maxActions} onClick={() => onChange([...drafts, emptyDraft("SetFields")])}>
          Add action
        </Button>
      </div>
    </div>
  );
}
