import { FileText, Filter } from "lucide-react";
import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FormSection } from "@/forms/FormSection";
import { useId, useMemo, useState, type FormEvent } from "react";
import type { ResolvedType } from "@/api/client";
import type { SlaCalendar, SlaPolicy, SlaPolicyRequest } from "@/api/queries";
import { ConditionBuilder, type Condition } from "@/automation/ConditionBuilder";
import { builderFields } from "@/automation/conditionModel";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { TypeSelect } from "@/workItems/TypeSelect";
import { buildPolicyRequest } from "./slaModel";
import { shipped, t } from "@/i18n/i18n";

interface Props {
  initial?: SlaPolicy;
  calendars: readonly SlaCalendar[];
  /** The policy's type, once loaded: supplies fields for the condition. */
  type: ResolvedType | undefined;
  onTypeKeyChange: (typeKey: string) => void;
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (request: SlaPolicyRequest) => void;
}

export function PolicyForm({ initial, calendars, type, onTypeKeyChange, submitting, serverErrors, onSubmit }: Props) {
  const id = useId();
  const [key, setKey] = useState(initial?.key ?? "");
  const [name, setName] = useState(initial?.name ?? "");
  const [description, setDescription] = useState(initial?.description ?? "");
  const [typeKey, setTypeKey] = useState(initial?.typeKey ?? "incident");
  const [calendarKey, setCalendarKey] = useState(initial?.calendarKey ?? calendars[0]?.key ?? "");
  const [responseMinutes, setResponseMinutes] = useState(initial?.responseMinutes?.toString() ?? "");
  const [resolutionMinutes, setResolutionMinutes] = useState(initial?.resolutionMinutes?.toString() ?? "");
  const [order, setOrder] = useState(String(initial?.order ?? 0));
  const [isEnabled, setIsEnabled] = useState(initial?.isEnabled ?? true);
  const [condition, setCondition] = useState<Condition>((initial?.condition as Condition | undefined) ?? null);
  const [conditionValid, setConditionValid] = useState(true);
  const [attempted, setAttempted] = useState(false);

  const statuses = useMemo(() => (type?.lifecycle?.statuses ?? []).filter((s) => s.isActive).map((s) => ({ key: s.key, label: shipped(s.label) })), [type]);
  const fields = useMemo(() => builderFields(type?.fields ?? [], statuses, type?.coreFields), [type, statuses]);

  const built = buildPolicyRequest({ key, name, description, typeKey, calendarKey, responseMinutes, resolutionMinutes, order, isEnabled, condition, conditionValid });
  const localError = attempted && "error" in built ? built.error : undefined;
  const serverMessages = Object.entries(serverErrors);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if ("request" in built) onSubmit(built.request);
  };

  return (
    <form className="grid gap-4" onSubmit={submit} noValidate>
      <FormSection title={t("Basics")} icon={FileText} className="sm:grid-cols-2">
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-key`}>{t("Key")}</Label>
          <Input id={`${id}-key`} value={key} disabled={initial !== undefined} onChange={(e) => setKey(e.target.value)} placeholder="p1_incidents" />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-name`}>{t("Name")}</Label>
          <Input id={`${id}-name`} value={name} onChange={(e) => setName(e.target.value)} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-type`}>{t("Type")}</Label>
          <TypeSelect
            id={`${id}-type`}
            includeAbstract
            value={typeKey}
            onChange={(next) => {
              setTypeKey(next);
              onTypeKeyChange(next);
            }}
          />
          <p className="text-xs text-muted-foreground">{t("The policy also applies to types derived from this one.")}</p>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-calendar`}>{t("Calendar")}</Label>
          <Select id={`${id}-calendar`} value={calendarKey} onChange={(e) => setCalendarKey(e.target.value)}>
            <option value="">{t("Choose…")}</option>
            {calendars.map((c) => (
              <option key={c.key} value={c.key}>
                {c.name}
              </option>
            ))}
          </Select>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-response`}>{t("Response target (business minutes)")}</Label>
          <Input id={`${id}-response`} inputMode="numeric" value={responseMinutes} onChange={(e) => setResponseMinutes(e.target.value)} placeholder={t("None|target")} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-resolution`}>{t("Resolution target (business minutes)")}</Label>
          <Input id={`${id}-resolution`} inputMode="numeric" value={resolutionMinutes} onChange={(e) => setResolutionMinutes(e.target.value)} placeholder={t("None|target")} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-order`}>{t("Order|sequence")}</Label>
          <Input id={`${id}-order`} type="number" value={order} onChange={(e) => setOrder(e.target.value)} />
          <p className="text-xs text-muted-foreground">{t("Policies are tried lowest first; the first that applies wins.")}</p>
        </div>
        <div className="grid gap-1.5 sm:col-span-2">
          <Label htmlFor={`${id}-description`}>{t("Description")}</Label>
          <Textarea id={`${id}-description`} className="min-h-16" value={description} onChange={(e) => setDescription(e.target.value)} />
        </div>
      </FormSection>

      <FormSection title={t("Only for items where")} icon={Filter}>
        <p className="text-xs text-muted-foreground">{t("Checked once, when an item is created. Leave empty to apply to every item of the type.")}</p>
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
          {submitting ? t("Saving…") : initial ? t("Save policy") : t("Create policy")}
        </Button>
      </FormActions>
    </form>
  );
}
