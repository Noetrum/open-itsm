import { CalendarClock, FileText, Filter, Play, Zap } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FormSection } from "@/forms/FormSection";
import { useMemo, useState, type FormEvent } from "react";
import type { ResolvedType } from "@/api/client";
import type { AutomationRule, AutomationRuleRequest } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { FilterEditor, type FilterResult } from "@/search/FilterEditor";
import { scheduleAllows } from "@/search/searchFields";
import { TypeSelect } from "@/workItems/TypeSelect";
import { toDraft, type ActionDraft, type WebhookTarget } from "./actionModel";
import { ActionsEditor } from "./ActionsEditor";
import { ConditionBuilder, type Condition } from "./ConditionBuilder";
import { builderFields } from "./conditionModel";
import { buildRequest, exampleScheduleFilter, maxRepeatMinutes, maxScheduleMinutes, minScheduleMinutes, triggerOptions } from "./ruleModel";
import { shipped, t } from "@/i18n/i18n";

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
  // A scheduled rule's only trigger is "schedule"; switching it to events starts from "created".
  const [triggers, setTriggers] = useState<string[]>(initial?.schedule ? ["workitem.created"] : (initial?.triggers ?? ["workitem.created"]));
  const [isEnabled, setIsEnabled] = useState(initial?.isEnabled ?? true);
  const [order, setOrder] = useState(String(initial?.order ?? 0));
  const [condition, setCondition] = useState<Condition>((initial?.condition as Condition | undefined) ?? null);
  const [conditionValid, setConditionValid] = useState(true);
  const [drafts, setDrafts] = useState<ActionDraft[]>(() => (initial?.actions ?? []).map(toDraft));
  const [attempted, setAttempted] = useState(false);
  const [scheduled, setScheduled] = useState(initial?.schedule != null);
  const [everyMinutes, setEveryMinutes] = useState(String(initial?.schedule?.everyMinutes ?? 60));
  const [repeatEveryMinutes, setRepeatEveryMinutes] = useState(initial?.schedule?.repeatEveryMinutes ? String(initial.schedule.repeatEveryMinutes) : "");
  const [initialFilter] = useState(() => (initial?.schedule ? JSON.stringify(initial.schedule.filter) : exampleScheduleFilter));
  const [filter, setFilter] = useState<FilterResult>({ filter: initialFilter });

  const statuses = useMemo(() => (type?.lifecycle?.statuses ?? []).filter((s) => s.isActive).map((s) => ({ key: s.key, label: shipped(s.label) })), [type]);
  const fields = useMemo(() => builderFields(type?.fields ?? [], statuses, type?.coreFields), [type, statuses]);

  const schedule = scheduled ? { everyMinutes, repeatEveryMinutes, ...("filter" in filter ? filter : { filter: "", filterError: filter.error }) } : null;
  const built = buildRequest({ key, name, description, typeKey, triggers, isEnabled, order, condition, conditionValid, drafts, schedule });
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
        <FormSection title={t("Basics")} icon={FileText} className="sm:grid-cols-2">
          <div className="grid gap-1.5">
            <Label htmlFor="rule-key">{t("Key")}</Label>
            <Input id="rule-key" value={key} disabled={initial !== undefined} onChange={(e) => setKey(e.target.value)} placeholder="escalate_p1" />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="rule-name">{t("Name")}</Label>
            <Input id="rule-name" value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="rule-type">{t("Type")}</Label>
            <TypeSelect
              id="rule-type"
              includeAbstract
              value={typeKey}
              onChange={(next) => {
                setTypeKey(next);
                onTypeKeyChange(next);
              }}
            />
            <p className="text-xs text-muted-foreground">{t("The rule also applies to types derived from this one.")}</p>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="rule-order">{t("Order|sequence")}</Label>
            <Input id="rule-order" type="number" value={order} onChange={(e) => setOrder(e.target.value)} />
            <p className="text-xs text-muted-foreground">{t("Lower runs first. Later rules see earlier rules' changes.")}</p>
          </div>
          <div className="grid gap-1.5 sm:col-span-2">
            <Label htmlFor="rule-description">{t("Description")}</Label>
            <Textarea id="rule-description" className="min-h-16" value={description} onChange={(e) => setDescription(e.target.value)} />
          </div>
        </FormSection>

        <FormSection title={t("Run")} icon={Zap}>
          <div className="flex flex-wrap gap-4">
            <label className="flex items-center gap-2 text-sm">
              <input type="radio" name="rule-mode" checked={!scheduled} onChange={() => setScheduled(false)} />
              {t("When an item changes")}
            </label>
            <label className="flex items-center gap-2 text-sm">
              <input type="radio" name="rule-mode" checked={scheduled} onChange={() => setScheduled(true)} />
              {t("On a schedule")}
            </label>
          </div>
        </FormSection>

        {scheduled ? (
          <FormSection title={t("Schedule")} icon={CalendarClock}>
            <div className="flex flex-wrap items-end gap-3">
              <div className="grid max-w-48 gap-1.5">
                <Label htmlFor="rule-every">{t("Every (minutes)")}</Label>
                <Input id="rule-every" type="number" min={minScheduleMinutes} max={maxScheduleMinutes} value={everyMinutes} onChange={(e) => setEveryMinutes(e.target.value)} />
              </div>
              <div className="grid max-w-64 gap-1.5">
                <Label htmlFor="rule-repeat">{t("Act again on unchanged items after (minutes)")}</Label>
                <Input
                  id="rule-repeat"
                  type="number"
                  min={minScheduleMinutes}
                  max={maxRepeatMinutes}
                  placeholder={t("Once per change")}
                  value={repeatEveryMinutes}
                  onChange={(e) => setRepeatEveryMinutes(e.target.value)}
                />
              </div>
            </div>
            <div className="grid gap-1.5">
              <p className="text-sm font-medium">{t("Items to act on")}</p>
              {/* The editor starts from the last filter that worked, in case someone switches modes and back. */}
              <FilterEditor initial={"filter" in filter ? filter.filter : initialFilter} types={[]} title={t("Items to act on")} fixedType={typeKey} allows={scheduleAllows} onChange={setFilter} />
              <p className="text-xs text-muted-foreground">
                {t("What tickets say and who raised them can't be used here, because schedules run without anyone's access to tickets. The rule acts on each matching item once, and again after the item changes or, with a repeat interval, once that long has passed; at most 100 items per run.")}
              </p>
            </div>
          </FormSection>
        ) : (
          <>
            <FormSection title={t("Run when an item is")} icon={Zap}>
              <div className="flex flex-wrap gap-4">
                {triggerOptions.map((t) => (
                  <label key={t.key} className="flex items-center gap-2 text-sm">
                    <input type="checkbox" checked={triggers.includes(t.key)} onChange={(e) => toggleTrigger(t.key, e.target.checked)} />
                    {t.label}
                  </label>
                ))}
              </div>
            </FormSection>

            <FormSection title={t("Only if")} icon={Filter}>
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
            </FormSection>
          </>
        )}

        <FormSection title={t("Then")} icon={Play}>
          <ActionsEditor drafts={drafts} typeKey={typeKey} statuses={statuses} webhookTargets={webhookTargets} onChange={setDrafts} />
        </FormSection>

        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={isEnabled} onChange={(e) => setIsEnabled(e.target.checked)} />
          {t("Enabled")}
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
            {submitting ? t("Saving…") : initial ? t("Save rule") : t("Create rule")}
          </Button>
        </FormActions>
      </form>
      {renderTester?.("request" in built ? built.request : undefined)}
    </div>
  );
}
