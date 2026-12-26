import type { Field, FormEvaluation } from "./formRules";
import { FieldInput } from "./FieldInput";
import { FormRow } from "./FormRow";

interface ExtensionFieldsProps {
  fields: readonly Field[];
  evaluation: Pick<FormEvaluation, "hidden" | "required" | "readOnly" | "allowedOptions" | "ext">;
  /** The message to show for a path (`ext.<key>`), if any. */
  messageFor: (path: string) => string | undefined;
  onChange: (key: string, value: unknown) => void;
}

/** A type's extension fields, as its rules currently shape them: hidden, required, read-only or narrowed. */
export function ExtensionFields({ fields, evaluation, messageFor, onChange }: ExtensionFieldsProps) {
  return (
    <>
      {fields
        .filter((field) => !evaluation.hidden.has(field.key))
        .map((field) => {
          const id = `ext-${field.key}`;
          const message = messageFor(`ext.${field.key}`);
          return (
            <FormRow key={field.key} id={id} label={field.label} hint={field.description} required={evaluation.required.has(field.key)} message={message}>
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
          );
        })}
    </>
  );
}
