import { Filter, List } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormSection } from "@/forms/FormSection";
import { useId, useMemo, useState, type FormEvent } from "react";
import type { ResolvedType } from "@/api/client";
import type { AddRuleRequest, RuleKind } from "@/api/configuration";
import { ConditionBuilder } from "@/automation/ConditionBuilder";
import { Button } from "@/components/ui/button";
import { Input, Select } from "@/components/ui/input";
import { FieldError } from "@/forms/FieldError";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { PatchBuilder } from "@/workItemCommands/PatchBuilder";
import { RuleDryRun } from "./RuleDryRun";
import { buildRule, fieldsFor, hasValue, needsCondition, ruleKinds, ruleLimits, setFieldsDialect, toRuleInput, type Rule, type RuleInput } from "./ruleModel";
import { RuleValueInput } from "./RuleValueInput";
import { recordConditionFields } from "./typeModel";
import { shipped, t } from "@/i18n/i18n";

interface Props {
  type: ResolvedType;
  /** The rule being changed or overridden; its key and kind stay. */
  initial?: Rule;
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (rule: AddRuleRequest) => void;
  onCancel: () => void;
}

/** Writes one of a type's rules, and tries it on a sample before it's saved. */
export function TypeRuleForm({ type, initial, submitting, serverErrors, onSubmit, onCancel }: Props) {
  const id = useId();
  const [input, setInput] = useState<RuleInput>(() => toRuleInput(initial));
  const [attempted, setAttempted] = useState(false);
  const conditionFields = useMemo(() => recordConditionFields(type), [type]);

  const { kind } = input;
  const built = buildRule(input);
  const messages: Readonly<Record<string, string>> = attempted && "errors" in built ? built.errors : serverErrors;
  const set = (change: Partial<RuleInput>) => setInput((current) => ({ ...current, ...change }));
  const fields = fieldsFor(kind, type);
  const field = fields.find((f) => f.key === input.fieldKey);
  const options = field ? (field.choices.length > 0 ? field.choices.map((c) => ({ key: c.key, label: c.isActive ? shipped(c.label) : t("{label} (retired)", { label: shipped(c.label) }) })) : field.options.map((o) => ({ key: o, label: o }))) : [];
  // Another field's value or options would mean nothing for this one.
  const setField = (fieldKey: string) => set({ fieldKey, value: undefined, valueError: undefined, allowedOptions: [] });

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if ("rule" in built) onSubmit(built.rule);
  };

  return (
    <div className="grid gap-6">
      <form className="grid gap-4" noValidate onSubmit={submit} aria-label={t("Rule")}>
        <div className="grid items-start gap-4 sm:grid-cols-2">
          <FormRow id={`${id}-kind`} label={t("What it does")} hint={ruleKinds[kind].effect} message={messages.kind}>
            <Select
              id={`${id}-kind`}
              value={kind}
              disabled={initial !== undefined}
              {...invalidProps(`${id}-kind`, messages.kind)}
              onChange={(e) => {
                const next = e.target.value as RuleKind;
                set({ kind: next });
                if (!fieldsFor(next, type).some((f) => f.key === input.fieldKey)) setField("");
              }}
            >
              {Object.entries(ruleKinds).map(([value, info]) => (
                <option key={value} value={value}>
                  {info.label}
                </option>
              ))}
            </Select>
          </FormRow>
          <FormRow id={`${id}-key`} label={t("Key")} required hint={initial ? undefined : t("Permanent. Shown in the audit log next to what the rule changed.")} message={messages.ruleKey}>
            <Input
              id={`${id}-key`}
              value={input.ruleKey}
              disabled={initial !== undefined}
              className="font-mono"
              placeholder="vip_needs_site"
              {...invalidProps(`${id}-key`, messages.ruleKey)}
              onChange={(e) => set({ ruleKey: e.target.value })}
            />
          </FormRow>
          {kind !== "SetFields" && (
            <FormRow
              id={`${id}-field`}
              label={kind === "Validation" ? t("Show the message at") : t("Field")}
              required={kind !== "Validation"}
              hint={fields.length === 0 && kind !== "Validation" ? t("The type has no fields this kind of rule can be about. Add one first.") : undefined}
              message={messages.fieldKey}
            >
              <Select id={`${id}-field`} value={input.fieldKey} {...invalidProps(`${id}-field`, messages.fieldKey)} onChange={(e) => setField(e.target.value)}>
                <option value="">{kind === "Validation" ? t("The whole form") : t("Choose…")}</option>
                {fields.map((f) => (
                  <option key={f.key} value={f.key}>
                    {shipped(f.label)}
                  </option>
                ))}
              </Select>
            </FormRow>
          )}
          <FormRow id={`${id}-order`} label={t("Order|sequence")} hint={t("Rules of the same kind run from the lowest number up.")} message={messages.priority}>
            <Input id={`${id}-order`} type="number" value={input.priority} {...invalidProps(`${id}-order`, messages.priority)} onChange={(e) => set({ priority: e.target.value })} />
          </FormRow>
        </div>

        <FormSection title={kind === "Validation" ? t("The record must meet") : needsCondition(kind) ? t("Show it when") : t("Only when")} icon={Filter}>
          <ConditionBuilder
            fields={conditionFields}
            initial={input.condition}
            emptyText={ruleKinds[kind].always}
            onChange={(condition, conditionValid) => set({ condition, conditionValid })}
          />
          <FieldError id={`${id}-condition`} message={messages.condition} />
        </FormSection>

        {kind === "Validation" && (
          <FormRow id={`${id}-message`} label={t("Message")} required message={messages.message}>
            <Input
              id={`${id}-message`}
              value={input.message}
              maxLength={ruleLimits.message}
              placeholder={t("VIP tickets need a site.")}
              {...invalidProps(`${id}-message`, messages.message)}
              onChange={(e) => set({ message: e.target.value })}
            />
          </FormRow>
        )}
        {hasValue(kind) && field && (
          <RuleValueInput key={field.key} type={type} fieldKey={field.key} value={input.value} message={messages.value} onChange={(value, valueError) => set({ value, valueError })} />
        )}
        {kind === "AllowedOptions" && field && (
          <FormSection title={t("Options to accept")} icon={List}>
            <div className="flex flex-wrap gap-x-4 gap-y-1">
              {options.map((o) => (
                <label key={o.key} className="flex items-center gap-2 text-sm">
                  <input
                    type="checkbox"
                    checked={input.allowedOptions.includes(o.key)}
                    onChange={(e) => set({ allowedOptions: e.target.checked ? [...input.allowedOptions, o.key] : input.allowedOptions.filter((k) => k !== o.key) })}
                  />
                  {o.label}
                </label>
              ))}
            </div>
            <FieldError id={`${id}-options`} message={messages.allowedOptions} />
          </FormSection>
        )}
        {kind === "SetFields" && (
          <div>
            <PatchBuilder typeKey={type.key} dialect={setFieldsDialect} text={input.assignments} onChange={(assignments, waiting) => set({ assignments, waiting })} />
            <FieldError id={`${id}-assignments`} message={messages.assignments} />
          </div>
        )}

        <FormActions>
          <Button type="submit" disabled={submitting}>
            {submitting ? t("Saving…") : t("Save rule")}
          </Button>
          <Button variant="outline" onClick={onCancel}>
            {t("Cancel")}
          </Button>
        </FormActions>
      </form>
      <RuleDryRun type={type} draft={"rule" in built ? built.rule : undefined} />
    </div>
  );
}
