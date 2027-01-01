import { ListPlus } from "lucide-react";
import { FormSection } from "./FormSection";
import type { Field, FormEvaluation } from "./formRules";
import { FieldInput } from "./FieldInput";
import { FormRow } from "./FormRow";
import { shipped, t } from "@/i18n/i18n";

interface ExtensionFieldsProps {
  fields: readonly Field[];
  evaluation: Pick<FormEvaluation, "hidden" | "required" | "readOnly" | "allowedOptions" | "ext">;
  /** The message to show for a path (`ext.<key>`), if any. */
  messageFor: (path: string) => string | undefined;
  onChange: (key: string, value: unknown) => void;
}

const wide = new Set<Field["type"]>(["LongText", "MultiChoice", "Person"]);

/** A type's extension fields, as its rules currently shape them: hidden, required, read-only or narrowed. Nothing when there are none to show. */
export function ExtensionFields({ fields, evaluation, messageFor, onChange }: ExtensionFieldsProps) {
  const shown = fields.filter((field) => !evaluation.hidden.has(field.key));
  if (shown.length === 0) return null;
  return (
    <FormSection title={t("More details")} icon={ListPlus} className="sm:grid-cols-2">
      {shown.map((field) => {
        const id = `ext-${field.key}`;
        const message = messageFor(`ext.${field.key}`);
        return (
          <div key={field.key} className={wide.has(field.type) ? "min-w-0 sm:col-span-2" : "min-w-0"}>
            <FormRow id={id} label={shipped(field.label)} hint={field.description ? shipped(field.description) : field.description} required={evaluation.required.has(field.key)} message={message} inline={field.type === "Boolean"}>
              <FieldInput
                field={field}
                id={id}
                value={evaluation.ext[field.key]}
                invalid={message !== undefined}
                describedBy={message ? `${id}-message` : undefined}
                disabled={evaluation.readOnly.has(field.key)}
                options={evaluation.allowedOptions.get(field.key)}
                onChange={(value) => onChange(field.key, value)}
              />
            </FormRow>
          </div>
        );
      })}
    </FormSection>
  );
}
