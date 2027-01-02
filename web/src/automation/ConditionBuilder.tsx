import { useId, useState } from "react";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { PatchValueInput } from "@/workItemCommands/PatchValueInput";
import {
  fromJsonLogic,
  isUnary,
  operatorLabels,
  operatorsFor,
  toJsonLogic,
  type BuilderField,
  type Combinator,
  type ConditionModel,
  type ConditionOperator,
  type ConditionRow,
} from "./conditionModel";
import { t } from "@/i18n/i18n";

export type Condition = Record<string, unknown> | null;

/** Fields whose value is typed, so one may still suit another; the rest pick from their own choices. */
const typedKinds: ReadonlySet<BuilderField["kind"] | undefined> = new Set(["text", "number", undefined]);

interface Props {
  fields: readonly BuilderField[];
  initial: Condition;
  /** Called with the new condition, or with `valid: false` while the JSON being typed doesn't parse. */
  onChange: (condition: Condition, valid: boolean) => void;
  /** Says what having no conditions means. */
  emptyText?: string;
}

/**
 * Edits a rule condition as rows of field / operator / value joined by AND or OR, with a JSON view for
 * anything more complex. The server validates the condition again on save.
 */
export function ConditionBuilder({ fields, initial, onChange, emptyText = t("No conditions: the rule applies to every matching event.") }: Props) {
  const id = useId();
  const parsed = fromJsonLogic(initial, fields);
  const [mode, setMode] = useState<"visual" | "json">(parsed === undefined ? "json" : "visual");
  const [model, setModel] = useState<ConditionModel>(parsed ?? { combinator: "and", rows: [] });
  const [json, setJson] = useState(() => (initial === null ? "" : JSON.stringify(initial, null, 2)));
  const [jsonError, setJsonError] = useState<string>();

  const update = (next: ConditionModel) => {
    setModel(next);
    onChange(toJsonLogic(next, fields), true);
  };

  const updateRow = (index: number, change: Partial<ConditionRow>) => {
    const rows = model.rows.map((row, i) => {
      if (i !== index) return row;
      const next = { ...row, ...change };
      // A new field may not support the old operator (e.g. "greater than" on a text field).
      if (change.path !== undefined && !operatorsFor(fields.find((f) => f.path === next.path)).includes(next.operator)) next.operator = "==";
      // Nor may its value mean anything there: a group's id isn't a status.
      if (change.path !== undefined && [row.path, next.path].some((path) => !typedKinds.has(fields.find((f) => f.path === path)?.kind))) next.value = "";
      return next;
    });
    update({ ...model, rows });
  };

  const parseJson = (text: string): { ok: true; value: Condition } | { ok: false; error: string } => {
    if (text.trim() === "") return { ok: true, value: null };
    try {
      const value: unknown = JSON.parse(text);
      if (typeof value !== "object" || value === null || Array.isArray(value)) return { ok: false, error: t("A condition must be a JSON object.") };
      return { ok: true, value: value as Record<string, unknown> };
    } catch {
      return { ok: false, error: t("This isn't valid JSON.") };
    }
  };

  const changeJson = (text: string) => {
    setJson(text);
    const result = parseJson(text);
    setJsonError(result.ok ? undefined : result.error);
    onChange(result.ok ? result.value : null, result.ok);
  };

  const showJson = () => {
    const condition = toJsonLogic(model, fields);
    setJson(condition === null ? "" : JSON.stringify(condition, null, 2));
    setJsonError(undefined);
    setMode("json");
  };

  const result = parseJson(json);
  const visualFromJson = result.ok ? fromJsonLogic(result.value, fields) : undefined;

  const showVisual = () => {
    if (visualFromJson === undefined) return;
    setModel(visualFromJson);
    setMode("visual");
  };

  if (mode === "json") {
    return (
      <div className="grid gap-2">
        <Textarea
          aria-label={t("Condition (JSON Logic)")}
          aria-invalid={jsonError !== undefined}
          className="font-mono text-xs"
          value={json}
          onChange={(e) => changeJson(e.target.value)}
          placeholder={'{"<=": [{"var": "priority"}, 2]}'}
        />
        {jsonError && (
          <p role="alert" className="text-sm text-destructive">
            {jsonError}
          </p>
        )}
        <div className="flex items-center gap-3">
          <Button variant="outline" size="sm" onClick={showVisual} disabled={visualFromJson === undefined}>
            {t("Edit visually")}
          </Button>
          {visualFromJson === undefined && result.ok && (
            <span className="text-xs text-muted-foreground">{t("This condition is too complex for the visual editor.")}</span>
          )}
        </div>
      </div>
    );
  }

  return (
    <div className="grid gap-2">
      {model.rows.length === 0 && <p className="text-sm text-muted-foreground">{emptyText}</p>}
      {model.rows.length > 1 && (
        <div className="flex items-center gap-2 text-sm">
          <label htmlFor={`${id}-combinator`}>{t("Match")}</label>
          <Select id={`${id}-combinator`} className="w-auto" value={model.combinator} onChange={(e) => update({ ...model, combinator: e.target.value as Combinator })}>
            <option value="and">{t("all of these")}</option>
            <option value="or">{t("any of these")}</option>
          </Select>
        </div>
      )}
      {model.rows.map((row, index) => {
        const field = fields.find((f) => f.path === row.path);
        const n = index + 1;
        return (
          <div key={index} className="flex flex-wrap items-center gap-2">
            <Select aria-label={t("Condition {n} field", { n })} className="w-56" value={row.path} onChange={(e) => updateRow(index, { path: e.target.value })}>
              {field === undefined && <option value={row.path}>{row.path}</option>}
              {fields.map((f) => (
                <option key={f.path} value={f.path}>
                  {f.label}
                </option>
              ))}
            </Select>
            <Select
              aria-label={t("Condition {n} operator", { n })}
              className="w-40"
              value={row.operator}
              onChange={(e) => updateRow(index, { operator: e.target.value as ConditionOperator })}
            >
              {operatorsFor(field).map((op) => (
                <option key={op} value={op}>
                  {operatorLabels[op]}
                </option>
              ))}
            </Select>
            {!isUnary(row.operator) &&
              (field?.kind === "person" || field?.kind === "group" ? (
                <div className="w-64">
                  <PatchValueInput
                    field={{ path: field.path, label: field.label, kind: field.kind, choices: [], clearable: true }}
                    id={`${id}-value-${n}`}
                    label={t("Condition {n} value", { n })}
                    value={row.value}
                    parentValue={undefined}
                    onChange={(value) => updateRow(index, { value: typeof value === "string" ? value : "" })}
                  />
                </div>
              ) : field?.kind === "boolean" ? (
                <Select aria-label={t("Condition {n} value", { n })} className="w-48" value={row.value} onChange={(e) => updateRow(index, { value: e.target.value })}>
                  <option value="">{t("(choose)")}</option>
                  <option value="true">{t("Yes")}</option>
                  <option value="false">{t("No")}</option>
                </Select>
              ) : field?.choices && field.choices.length > 0 ? (
                <Select aria-label={t("Condition {n} value", { n })} className="w-48" value={row.value} onChange={(e) => updateRow(index, { value: e.target.value })}>
                  <option value="">{t("(choose)")}</option>
                  {field.choices.map((c) => (
                    <option key={c.key} value={c.key}>
                      {c.label}
                    </option>
                  ))}
                </Select>
              ) : (
                <Input
                  aria-label={t("Condition {n} value", { n })}
                  className="w-48"
                  type={field?.kind === "number" ? "number" : "text"}
                  value={row.value}
                  onChange={(e) => updateRow(index, { value: e.target.value })}
                />
              ))}
            <Button variant="ghost" size="sm" aria-label={t("Remove condition {n}", { n })} onClick={() => update({ ...model, rows: model.rows.filter((_, i) => i !== index) })}>
              {t("Remove")}
            </Button>
          </div>
        );
      })}
      <div className="flex flex-wrap gap-2">
        <Button
          variant="outline"
          size="sm"
          onClick={() => update({ ...model, rows: [...model.rows, { path: fields[0]?.path ?? "title", operator: "==", value: "" }] })}
        >
          {t("Add condition")}
        </Button>
        <Button variant="ghost" size="sm" onClick={showJson}>
          {t("Edit as JSON")}
        </Button>
      </div>
    </div>
  );
}
