import { useId, useState } from "react";
import type { ResolvedType, Schemas } from "@/api/client";
import { useDryRunRules, type AddRuleRequest, type DryRunResult } from "@/api/configuration";
import { fieldErrors } from "@/api/problems";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { refusal } from "@/i18n/refusals/refusals";
import { parseObject, sampleRecord } from "./ruleModel";
import { rich, shipped, t } from "@/i18n/i18n";

interface Props {
  type: ResolvedType;
  /** The rule being written; undefined while it isn't complete. Without one, the saved rules are tried. */
  draft: AddRuleRequest | undefined;
}

function Outcome({ result, type }: { result: DryRunResult; type: ResolvedType }) {
  const label = (key: string) => type.fields.find((f) => f.key === key)?.label;
  const named = (key: string) => shipped(label(key) ?? key);
  const states = [
    { name: t("Required|field"), keys: result.form.required },
    { name: t("Read-only"), keys: result.form.readOnly },
    { name: t("Hidden"), keys: result.form.hidden },
    { name: t("Limited options"), keys: Object.keys(result.form.allowedOptions) },
  ].filter((s) => s.keys.length > 0);
  return (
    <div className="grid gap-3 text-sm">
      <p className="font-medium">{result.isValid ? t("This record would be saved.") : t("This record would not be saved:")}</p>
      {result.errors.length > 0 && (
        <ul className="list-disc pl-5 text-destructive">
          {result.errors.map((e, i) => (
            <li key={i}>
              {e.path && <code className="text-xs">{e.path}</code>} {refusal(e.message)}
            </li>
          ))}
        </ul>
      )}
      <div>
        <p className="font-medium">{result.appliedRules.length === 0 ? t("No rule changed a value.") : t("Values set by rules")}</p>
        <ul className="list-disc pl-5">
          {result.appliedRules.map((a, i) => (
            <li key={i}>
              <code className="text-xs">{a.path}</code>: {JSON.stringify(a.previous ?? null)} → {JSON.stringify(a.value ?? null)} <span className="text-muted-foreground">({a.ruleKey})</span>
            </li>
          ))}
        </ul>
      </div>
      {states.map((s) => (
        <p key={s.name}>
          {rich("{name}: {fields}", { name: <span className="font-medium">{s.name}</span>, fields: s.keys.map(named).join(", ") })}
        </p>
      ))}
    </div>
  );
}

/** Tries the type's rules, with the one being written, on a record typed here. Never a real one, and nothing is saved. */
export function RuleDryRun({ type, draft }: Props) {
  const id = useId();
  const [record, setRecord] = useState(() => sampleRecord(type));
  const [isUpdate, setIsUpdate] = useState(false);
  const [previous, setPrevious] = useState(() => sampleRecord(type));
  const [problem, setProblem] = useState<string>();
  const run = useDryRunRules(type.key);
  const failure = problem ?? (run.error ? (Object.values(fieldErrors(run.error))[0] ?? run.error.message) : undefined);

  const start = () => {
    const parsed = parseObject(record);
    const before = isUpdate ? parseObject(previous) : null;
    if (!parsed || before === undefined) {
      setProblem(t("The sample record must be a JSON object."));
      return;
    }
    setProblem(undefined);
    run.mutate({ record: parsed as Schemas["JsonObject"], previous: before as Schemas["JsonObject"] | null, draftRule: draft ?? null });
  };

  return (
    <div className="grid gap-3">
      <h3 className="font-medium">{t("Try it on a sample")}</h3>
      <p className="text-xs text-muted-foreground">{t("Runs every rule of the type on this made-up record, as saving it would. Nothing is saved.")}</p>
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={isUpdate} onChange={(e) => setIsUpdate(e.target.checked)} />
        {t("It's a change to an existing record (defaults only fill new ones)")}
      </label>
      <div className="grid gap-4 sm:grid-cols-2">
        {isUpdate && (
          <div className="grid gap-1.5">
            <Label htmlFor={`${id}-previous`}>{t("Record before the change")}</Label>
            <Textarea id={`${id}-previous`} className="min-h-56 font-mono text-xs" value={previous} onChange={(e) => setPrevious(e.target.value)} />
          </div>
        )}
        <div className="grid gap-1.5">
          <Label htmlFor={`${id}-record`}>{isUpdate ? t("Record after the change") : t("Sample record")}</Label>
          <Textarea id={`${id}-record`} className="min-h-56 font-mono text-xs" value={record} onChange={(e) => setRecord(e.target.value)} />
        </div>
      </div>
      <div className="flex items-center gap-3">
        <Button variant="outline" size="sm" disabled={run.isPending || draft === undefined} onClick={start}>
          {run.isPending ? t("Trying…") : t("Try rules")}
        </Button>
        {draft === undefined && <span className="text-xs text-muted-foreground">{t("Complete the rule to try it.")}</span>}
      </div>
      {failure && (
        <p role="alert" className="text-sm text-destructive">
          {failure}
        </p>
      )}
      <div aria-live="polite">{run.data && !failure && <Outcome result={run.data} type={type} />}</div>
    </div>
  );
}
