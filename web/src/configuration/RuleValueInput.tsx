import { useId, useState } from "react";
import type { ResolvedType } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { FieldError } from "@/forms/FieldError";
import { invalidProps } from "@/forms/invalidProps";
import { canEditValue } from "@/workItemCommands/patchRows";
import { PatchValueInput } from "@/workItemCommands/PatchValueInput";
import { editableFields } from "@/workItems/fieldCatalog";
import { t } from "@/i18n/i18n";

interface Props {
  type: ResolvedType;
  fieldKey: string;
  value: unknown;
  message?: string;
  /** `error` says why the formula being typed can't be used yet. */
  onChange: (value: unknown, error?: string) => void;
}

/** A default or calculated value: chosen with the field's own input, or worked out by a JSON Logic formula. */
export function RuleValueInput({ type, fieldKey, value, message, onChange }: Props) {
  const id = useId();
  const field = editableFields(type).find((f) => f.path === `ext.${fieldKey}`);
  const [formula, setFormula] = useState(() => value !== undefined && !canEditValue(field, value));
  const [json, setJson] = useState(() => (value === undefined ? "" : JSON.stringify(value, null, 2)));

  const changeJson = (text: string) => {
    setJson(text);
    if (text.trim() === "") return onChange(undefined);
    try {
      onChange(JSON.parse(text));
    } catch {
      onChange(undefined, t("This isn't valid JSON."));
    }
  };

  if (!field) return null;
  return (
    <div className="grid gap-1.5">
      <Label htmlFor={`${id}-value`}>{formula ? t("Value (JSON Logic formula)") : t("Value")}</Label>
      {formula ? (
        <>
          <Textarea id={`${id}-value`} className="font-mono text-xs" value={json} {...invalidProps(`${id}-value`, message, `${id}-hint`)} onChange={(e) => changeJson(e.target.value)} />
          <p id={`${id}-hint`} className="text-xs text-muted-foreground">
            {t("Worked out from the record, for example {example}.", { example: '{"if": [{"==": [{"var": "priority"}, 1]}, 4, 24]}' })}
          </p>
        </>
      ) : (
        <PatchValueInput field={field} id={`${id}-value`} label={t("Value")} value={value} parentValue={undefined} onChange={(v) => onChange(v)} />
      )}
      <FieldError id={`${id}-value`} message={message} />
      <div>
        {formula ? (
          <Button
            variant="ghost"
            size="sm"
            disabled={value !== undefined && !canEditValue(field, value)}
            onClick={() => {
              onChange(value);
              setFormula(false);
            }}
          >
            {t("Choose a value")}
          </Button>
        ) : (
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              setJson(value === undefined ? "" : JSON.stringify(value, null, 2));
              setFormula(true);
            }}
          >
            {t("Use a formula")}
          </Button>
        )}
      </div>
    </div>
  );
}
