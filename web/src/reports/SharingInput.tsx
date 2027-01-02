import { useId } from "react";
import { useMe, useReportRoles, type ReportSharing } from "@/api/queries";
import { Select } from "@/components/ui/input";
import { Loading } from "@/components/ui/states";
import { FormRow } from "@/forms/FormRow";
import { shipped, t } from "@/i18n/i18n";

interface SharingInputProps {
  value: ReportSharing;
  error?: string | undefined;
  onChange: (sharing: ReportSharing) => void;
}

/** Who else sees a report or dashboard. Left out for people who can't share. */
export function SharingInput({ value, error, onChange }: SharingInputProps) {
  const id = useId();
  const canShare = useMe().data?.permissions.some((p) => p.permission === "reports.share") ?? false;
  const roles = useReportRoles({ enabled: canShare });
  if (!canShare) return null;
  // Roles deleted since stay listed, so they can be unticked.
  const choices = [...(roles.data ?? []).map((r) => ({ key: r.key, name: shipped(r.name) })), ...value.roles.filter((r) => roles.data && !roles.data.some((known) => known.key === r)).map((key) => ({ key, name: t("{name} (deleted)", { name: key }) }))];
  return (
    <div className="grid gap-3">
      <FormRow id={id} label={t("Who sees it")} hint={t("Everyone gets figures over only the tickets they can see themselves.")} message={value.audience === "Roles" ? undefined : error}>
        <Select id={id} value={value.audience} onChange={(e) => onChange({ audience: e.target.value as ReportSharing["audience"], roles: [] })}>
          <option value="Private">{t("Only me")}</option>
          <option value="Everyone">{t("Everyone who can see reports")}</option>
          <option value="Roles">{t("Some roles")}</option>
        </Select>
      </FormRow>
      {value.audience === "Roles" && (
        <fieldset className="grid gap-1.5">
          <legend className="mb-1 text-sm font-semibold text-label">{t("Roles")}</legend>
          {roles.isPending && <Loading />}
          {choices.map((r) => (
            <label key={r.key} className="flex items-center gap-2 text-sm">
              <input
                type="checkbox"
                checked={value.roles.includes(r.key)}
                onChange={(e) => onChange({ ...value, roles: e.target.checked ? [...value.roles, r.key] : value.roles.filter((role) => role !== r.key) })}
              />
              {r.name}
            </label>
          ))}
          {error && (
            <p role="alert" className="text-sm text-destructive">
              {error}
            </p>
          )}
        </fieldset>
      )}
    </div>
  );
}
