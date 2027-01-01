import { ciStatusName } from "@/workItems/fieldCatalog";
import { FileText } from "lucide-react";
import { FormSection } from "@/forms/FormSection";
import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { FieldError } from "@/forms/FieldError";
import { invalidProps } from "@/forms/invalidProps";
import { useMemo, useState } from "react";
import { useType, type CiStatus, type ConfigurationItem } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input, Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { ExtensionFields } from "@/forms/ExtensionFields";
import { evaluateRecord, type Field, type Rule } from "@/forms/formRules";
import { ciLimits, ciRecord, extensionValues } from "./cmdbModel";
import { shipped, t } from "@/i18n/i18n";

export interface CiFormValues {
  typeKey: string;
  name: string;
  description: string | null;
  status: CiStatus;
  /** Every extension value to store (a full replace): empty values left out, hidden fields kept as saved. */
  ext: Record<string, unknown>;
}

const statuses: CiStatus[] = ["Active", "Inactive", "Retired"];
const none: readonly never[] = [];

/** Name, description, status, the type for new items, and the type's extension fields with its rules applied live. */
export function CiForm({
  initial,
  types,
  submitting,
  serverErrors,
  onSubmit,
}: {
  initial?: ConfigurationItem;
  types: readonly { key: string; name: string }[];
  submitting: boolean;
  serverErrors: Record<string, string>;
  onSubmit: (values: CiFormValues) => void;
}) {
  const [typeKey, setTypeKey] = useState(initial?.typeKey ?? types[0]?.key ?? "");
  const [name, setName] = useState(initial?.name ?? "");
  const [description, setDescription] = useState(initial?.description ?? "");
  const [status, setStatus] = useState<CiStatus>(initial?.status ?? "Active");
  const [ext, setExt] = useState<Record<string, unknown>>(() => ({ ...(initial?.ext ?? {}) }));
  const [attempted, setAttempted] = useState(false);
  const [edited, setEdited] = useState<ReadonlySet<string>>(new Set());
  const type = useType(typeKey);
  const fields: readonly Field[] = type.data?.fields ?? none;
  const rules: readonly Rule[] = type.data?.rules ?? none;

  const previous = useMemo(() => (initial ? ciRecord(initial) : null), [initial]);
  const evaluation = useMemo(
    () =>
      evaluateRecord(
        fields,
        rules,
        { typeKey, name: name.trim(), description: description.trim() === "" ? null : description, status, ownerGroupId: previous?.ownerGroupId ?? null, ext },
        previous,
      ),
    [fields, rules, typeKey, name, description, status, ext, previous],
  );
  // Server errors show until their field changes; local checks show once the user has tried to save.
  const errors: Record<string, string> = Object.fromEntries(Object.entries(serverErrors).filter(([path]) => !edited.has(path)));
  if (attempted) Object.assign(errors, evaluation.errors);
  if (attempted && name.trim() === "") errors.name = t("A name is required.");
  const messageFor = (path: string) => errors[path];

  const touch = (path: string) => setEdited((current) => new Set(current).add(path));
  // Errors without an input of their own (record-level rules, hidden fields) are listed together.
  const inline = new Set(["name", "description", "typeKey", ...fields.filter((f) => !evaluation.hidden.has(f.key)).map((f) => `ext.${f.key}`)]);
  const otherErrors = Object.entries(errors).filter(([path]) => !inline.has(path));

  return (
    <form
      noValidate
      className="grid gap-4"
      onSubmit={(e) => {
        e.preventDefault();
        setAttempted(true);
        setEdited(new Set());
        if (name.trim() === "" || Object.keys(evaluation.errors).length > 0) return;
        onSubmit({
          typeKey,
          name: name.trim(),
          description: description.trim() === "" ? null : description,
          status,
          ext: extensionValues(ext, evaluation.hidden, initial?.ext ?? null),
        });
      }}
    >
      <FormSection title={t("Basics")} icon={FileText}>
        {!initial && (
          <label className="grid gap-1.5 text-sm font-semibold text-label">
            {t("Type")}
            <Select
              value={typeKey}
              onChange={(e) => {
                setTypeKey(e.target.value);
                // Another type has other fields; values typed for the old one don't carry over.
                setExt({});
              }}
            >
              {types.map((type) => (
                <option key={type.key} value={type.key}>
                  {shipped(type.name)}
                </option>
              ))}
            </Select>
            {errors.typeKey && <span className="text-destructive">{errors.typeKey}</span>}
          </label>
        )}
        <div className="grid gap-1.5">
          <Label htmlFor="ci-name">{t("Name")}</Label>
          <Input
            id="ci-name"
            value={name}
            maxLength={ciLimits.name}
            onChange={(e) => {
              setName(e.target.value);
              touch("name");
            }}
            {...invalidProps("ci-name", errors.name)}
          />
          <FieldError id="ci-name" message={errors.name} />
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="ci-description">{t("Description (optional)")}</Label>
          <Textarea
            id="ci-description"
            {...invalidProps("ci-description", errors.description)}
            value={description}
            maxLength={ciLimits.description}
            onChange={(e) => {
              setDescription(e.target.value);
              touch("description");
            }}
          />
          <FieldError id="ci-description" message={errors.description} />
        </div>
        <label className="grid gap-1.5 text-sm font-semibold text-label">
          {t("Status")}
          <Select value={status} onChange={(e) => setStatus(e.target.value as CiStatus)}>
            {statuses.map((s) => (
              <option key={s} value={s}>
                {ciStatusName(s)}
              </option>
            ))}
          </Select>
        </label>
      </FormSection>

      {type.isPending && typeKey !== "" ? (
        <p className="text-sm text-muted-foreground">{t("Loading fields…")}</p>
      ) : type.isError ? (
        <p role="alert" className="text-sm text-destructive">
          {t("This type's fields couldn't be loaded: {problem}", { problem: type.error.message })}
        </p>
      ) : (
        <ExtensionFields
          fields={fields}
          evaluation={evaluation}
          messageFor={messageFor}
          onChange={(key, value) => {
            setExt((current) => ({ ...current, [key]: value }));
            touch(`ext.${key}`);
          }}
        />
      )}

      {otherErrors.length > 0 && (
        <FormAlert>
          {otherErrors.map(([path, message]) => (
            <p key={path}>
              {path ? `${path}: ` : ""}
              {message}
            </p>
          ))}
        </FormAlert>
      )}
      <FormActions>
        <Button type="submit" disabled={submitting || typeKey === "" || type.isPending || type.isError}>
          {submitting ? t("Saving…") : t("Save")}
        </Button>
      </FormActions>
    </form>
  );
}
