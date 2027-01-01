import { FormActions } from "@/forms/FormActions";
import { useId, useState, type FormEvent } from "react";
import type { CreateTypeRequest, TypeDefinition, TypeSummary, UpdateTypeRequest } from "@/api/configuration";
import { keyFromLabel } from "@/catalog/itemModel";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { isKey, keyRule } from "./keys";
import { TypeOptions } from "./TypeOptions";
import { typeLimits } from "./typeModel";

interface Props {
  types: readonly TypeSummary[];
  parentKey?: string;
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (request: CreateTypeRequest) => void;
}

/** Defines a new type. */
export function TypeForm({ types, parentKey, submitting, serverErrors, onSubmit }: Props) {
  const id = useId();
  const [name, setName] = useState("");
  const [typedKey, setTypedKey] = useState<string>();
  const [description, setDescription] = useState("");
  const [parent, setParent] = useState(() => (types.some((t) => t.key === parentKey) ? (parentKey ?? "") : ""));
  const [isAbstract, setIsAbstract] = useState(false);
  const [attempted, setAttempted] = useState(false);

  const key = typedKey ?? keyFromLabel(name);
  const errors: Record<string, string> = {};
  if (name.trim() === "") errors.name = "Enter a name.";
  if (!isKey(key)) errors.key = keyRule;
  if (parent === "") errors.parentKey = "Choose a type.";
  const messages: Readonly<Record<string, string>> = attempted && Object.keys(errors).length > 0 ? errors : serverErrors;

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if (Object.keys(errors).length === 0) onSubmit({ key, name: name.trim(), parentKey: parent, description: description.trim() || null, isAbstract });
  };

  return (
    <form className="grid gap-4" noValidate onSubmit={submit}>
      <FormRow id={`${id}-parent`} label="Derived from" required hint="The new type gets this type's fields, rules and lifecycle, and is treated like it in SLAs, approvals and reports." message={messages.parentKey}>
        <Select id={`${id}-parent`} value={parent} {...invalidProps(`${id}-parent`, messages.parentKey)} onChange={(e) => setParent(e.target.value)}>
          <option value="">Choose…</option>
          <TypeOptions types={types} />
        </Select>
      </FormRow>
      <div className="grid items-start gap-4 sm:grid-cols-2">
        <FormRow id={`${id}-name`} label="Name" required message={messages.name}>
          <Input id={`${id}-name`} value={name} maxLength={typeLimits.name} placeholder="Hardware request" {...invalidProps(`${id}-name`, messages.name)} onChange={(e) => setName(e.target.value)} />
        </FormRow>
        <FormRow id={`${id}-key`} label="Key" required hint="Permanent: records and integrations refer to the type by it." message={messages.key}>
          <Input id={`${id}-key`} value={key} className="font-mono" {...invalidProps(`${id}-key`, messages.key)} onChange={(e) => setTypedKey(e.target.value)} />
        </FormRow>
      </div>
      <FormRow id={`${id}-description`} label="Description" message={messages.description}>
        <Textarea
          id={`${id}-description`}
          className="min-h-16"
          value={description}
          maxLength={typeLimits.description}
          {...invalidProps(`${id}-description`, messages.description)}
          onChange={(e) => setDescription(e.target.value)}
        />
      </FormRow>
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={isAbstract} onChange={(e) => setIsAbstract(e.target.checked)} />
        Only groups other types: nobody can create records of it
      </label>
      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Saving…" : "Create type"}
        </Button>
      </FormActions>
    </form>
  );
}

interface EditProps {
  type: TypeDefinition;
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (request: UpdateTypeRequest) => void;
  onCancel: () => void;
}

/** Renames and describes a type. Its key and what it's derived from stay. */
export function EditTypeForm({ type, submitting, serverErrors, onSubmit, onCancel }: EditProps) {
  const id = useId();
  const [name, setName] = useState(type.name);
  const [description, setDescription] = useState(type.description ?? "");
  const [isAbstract, setIsAbstract] = useState(type.isAbstract);
  const [attempted, setAttempted] = useState(false);
  const nameMessage = attempted && name.trim() === "" ? "Enter a name." : serverErrors.name;

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setAttempted(true);
    if (name.trim() !== "") onSubmit({ name: name.trim(), description: description.trim() || null, isAbstract });
  };

  return (
    <form className="grid gap-4" noValidate onSubmit={submit} aria-label="Edit type">
      <FormRow id={`${id}-name`} label="Name" required message={nameMessage}>
        <Input id={`${id}-name`} value={name} maxLength={typeLimits.name} {...invalidProps(`${id}-name`, nameMessage)} onChange={(e) => setName(e.target.value)} />
      </FormRow>
      <FormRow id={`${id}-description`} label="Description" message={serverErrors.description}>
        <Textarea
          id={`${id}-description`}
          className="min-h-16"
          value={description}
          maxLength={typeLimits.description}
          {...invalidProps(`${id}-description`, serverErrors.description)}
          onChange={(e) => setDescription(e.target.value)}
        />
      </FormRow>
      {type.isAbstract && (
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={isAbstract} onChange={(e) => setIsAbstract(e.target.checked)} />
          Only groups other types. Once unticked and saved, this can&apos;t be turned back on.
        </label>
      )}
      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Saving…" : "Save type"}
        </Button>
        <Button variant="outline" onClick={onCancel}>
          Cancel
        </Button>
      </FormActions>
    </form>
  );
}
