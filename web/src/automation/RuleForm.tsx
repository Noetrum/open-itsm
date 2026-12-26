import { useMemo, useState, type FormEvent } from "react";
import type { ResolvedType } from "@/api/client";
import type { AutomationRule, AutomationRuleRequest } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { toDraft, type ActionDraft, type WebhookTarget } from "./actionModel";
import { ActionsEditor } from "./ActionsEditor";
import { ConditionBuilder, type Condition } from "./ConditionBuilder";
import { builderFields } from "./conditionModel";
import { buildRequest, triggerOptions } from "./ruleModel";

interface Props {
  initial?: AutomationRule;
  /** The rule's type, once loaded: supplies fields for conditions and statuses for actions. */
  type: ResolvedType | undefined;
  onTypeKeyChange: (typeKey: string) => void;
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (request: AutomationRuleRequest) => void;
  /** Webhooks CallWebhook actions may use. */
  webhookTargets?: readonly WebhookTarget[];
  /** Renders the tester under the form with the current draft (undefined while the draft is invalid). */
  renderTester?: (draft: AutomationRuleRequest | undefined) => React.ReactNode;
}

export function RuleForm({ initial, type, onTypeKeyChange, submitting, serverErrors, onSubmit, renderTester, webhookTargets }: Props) {
  const [key, setKey] = useState(initial?.key ?? "");
  const [name, setName] = useState(initial?.name ?? "");
  const [description, setDescription] = useState(initial?.description ?? "");
  const [typeKey, setTypeKey] = useState(initial?.typeKey ?? "incident");
  const [triggers, setTriggers] = useState<string[]>(initial?.triggers ?? ["workitem.created"]);
  const [isEnabled, setIsEnabled] = useState(initial?.isEnabled ?? true);
  const [order, setOrder] = useState(String(initial?.order ?? 0));
  const [condition, setCondition] = useState<Condition>((initial?.condition as Condition | undefined) ?? null);
  const [conditionValid, setConditionValid] = useState(true);
  const [drafts, setDrafts] = useState<ActionDraft[]>(() => (initial?.actions ?? []).map(toDraft));
  const [attempted, setAttempted] = useState(false);

  const statuses = useMemo(() => (type?.lifecycle?.statuses ?? []).filter((s) => s.isActive).map((s) => ({ key: s.key, label: s.label })), [type]);
  const fields = useMemo(() => builderFields(type?.fields ?? [], statuses), [type, statuses]);

  const built = buildRequest({ key, name, description, typeKey, triggers, isEnabled, order, condition, conditionValid, drafts });
  const localError = attempted && "error" in built ? built.error : undefined;
  const serverMessages = Object.entries(serverErrors);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if ("request" in built) onSubmit(built.request);
  };

  const toggleTrigger = (trigger: string, on: boolean) => setTriggers((current) => (on ? [...current, trigger] : current.filter((t) => t !== trigger)));

  return (
    <div className="grid gap-6">
      <form className="grid gap-4" onSubmit={submit} noValidate>
        <div className="grid gap-4 sm:grid-cols-2">
          <div className="grid gap-1.5">
            <Label htmlFor="rule-key">Key</Label>
            <Input id="rule-key" value={key} disabled={initial !== undefined} onChange={(e) => setKey(e.target.value)} placeholder="escalate_p1" />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="rule-name">Name</Label>
            <Input id="rule-name" value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="rule-type">Type</Label>
            <Input id="rule-type" value={typeKey} onChange={(e) => setTypeKey(e.target.value)} onBlur={() => onTypeKeyChange(typeKey.trim())} />
            <p className="text-xs text-muted-foreground">The rule also applies to types derived from this one.</p>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="rule-order">Order</Label>
            <Input id="rule-order" type="number" value={order} onChange={(e) => setOrder(e.target.value)} />
            <p className="text-xs text-muted-foreground">Lower runs first. Later rules see earlier rules&apos; changes.</p>
          </div>
          <div className="grid gap-1.5 sm:col-span-2">
            <Label htmlFor="rule-description">Description</Label>
            <Textarea id="rule-description" className="min-h-16" value={description} onChange={(e) => setDescription(e.target.value)} />
          </div>
        </div>

        <fieldset className="grid gap-2">
          <legend className="text-sm font-medium">Run when an item is</legend>
          <div className="flex flex-wrap gap-4">
            {triggerOptions.map((t) => (
              <label key={t.key} className="flex items-center gap-2 text-sm">
                <input type="checkbox" checked={triggers.includes(t.key)} onChange={(e) => toggleTrigger(t.key, e.target.checked)} />
                {t.label}
              </label>
            ))}
          </div>
        </fieldset>

        <fieldset className="grid gap-2">
          <legend className="text-sm font-medium">Only if</legend>
          {/* Remount when the type's fields arrive so choices and field kinds are right. */}
          <ConditionBuilder
            key={type?.key ?? "none"}
            fields={fields}
            initial={condition}
            onChange={(next, valid) => {
              setCondition(next);
              setConditionValid(valid);
            }}
          />
        </fieldset>

        <fieldset className="grid gap-2">
          <legend className="text-sm font-medium">Then</legend>
          <ActionsEditor drafts={drafts} statuses={statuses} webhookTargets={webhookTargets} onChange={setDrafts} />
        </fieldset>

        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={isEnabled} onChange={(e) => setIsEnabled(e.target.checked)} />
          Enabled
        </label>

        {(localError || serverMessages.length > 0) && (
          <div role="alert" className="grid gap-1 text-sm text-destructive">
            {localError && <p>{localError}</p>}
            {serverMessages.map(([path, message]) => (
              <p key={path}>
                {path ? `${path}: ` : ""}
                {message}
              </p>
            ))}
          </div>
        )}

        <div>
          <Button type="submit" disabled={submitting}>
            {submitting ? "Saving…" : initial ? "Save rule" : "Create rule"}
          </Button>
        </div>
      </form>
      {renderTester?.("request" in built ? built.request : undefined)}
    </div>
  );
}
