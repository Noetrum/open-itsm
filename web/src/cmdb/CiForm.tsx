import { useState } from "react";
import type { CiStatus, ConfigurationItem } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { ciLimits } from "./cmdbModel";

export interface CiFormValues {
  typeKey: string;
  name: string;
  description: string | null;
  status: CiStatus;
}

const statuses: CiStatus[] = ["Active", "Inactive", "Retired"];

/** Name, description, status, and the type for new items. Extension fields keep their values (edit them through the API). */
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
  const [nameError, setNameError] = useState<string>();
  const errors: Record<string, string> = nameError ? { ...serverErrors, name: nameError } : serverErrors;

  return (
    <form
      className="grid gap-4 p-4"
      onSubmit={(e) => {
        e.preventDefault();
        if (name.trim() === "") {
          setNameError("A name is required.");
          return;
        }
        setNameError(undefined);
        onSubmit({ typeKey, name: name.trim(), description: description.trim() === "" ? null : description, status });
      }}
    >
      {!initial && (
        <label className="grid gap-1.5 text-sm font-medium">
          Type
          <select className="h-9 rounded-md border bg-background px-2 font-normal" value={typeKey} onChange={(e) => setTypeKey(e.target.value)}>
            {types.map((t) => (
              <option key={t.key} value={t.key}>
                {t.name}
              </option>
            ))}
          </select>
          {errors.typeKey && <span className="text-destructive">{errors.typeKey}</span>}
        </label>
      )}
      <div className="grid gap-1.5">
        <Label htmlFor="ci-name">Name</Label>
        <Input id="ci-name" value={name} maxLength={ciLimits.name} onChange={(e) => setName(e.target.value)} aria-invalid={!!errors.name} />
        {errors.name && <p className="text-sm text-destructive">{errors.name}</p>}
      </div>
      <div className="grid gap-1.5">
        <Label htmlFor="ci-description">Description (optional)</Label>
        <textarea
          id="ci-description"
          className="min-h-24 w-full rounded-md border bg-background px-3 py-2 text-sm"
          value={description}
          maxLength={ciLimits.description}
          onChange={(e) => setDescription(e.target.value)}
        />
        {errors.description && <p className="text-sm text-destructive">{errors.description}</p>}
      </div>
      <label className="grid gap-1.5 text-sm font-medium">
        Status
        <select className="h-9 rounded-md border bg-background px-2 font-normal" value={status} onChange={(e) => setStatus(e.target.value as CiStatus)}>
          {statuses.map((s) => (
            <option key={s} value={s}>
              {s}
            </option>
          ))}
        </select>
      </label>
      {Object.entries(errors)
        .filter(([key]) => key.startsWith("ext"))
        .map(([key, message]) => (
          <p key={key} className="text-sm text-destructive">
            {key}: {message}
          </p>
        ))}
      <div>
        <Button type="submit" disabled={submitting || typeKey === ""}>
          {submitting ? "Saving…" : "Save"}
        </Button>
      </div>
    </form>
  );
}
