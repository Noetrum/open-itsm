import type { NotificationKind } from "@/api/queries";
import { kindLabels } from "./kindLabels";
import { t } from "@/i18n/i18n";


/** One checkbox per kind: checked means "email me". Kinds the server adds later keep their current setting. */
export function EmailPreferences({
  muted,
  disabled,
  onChange,
}: {
  muted: NotificationKind[];
  disabled: boolean;
  onChange: (muted: NotificationKind[]) => void;
}) {
  const toggle = (kind: NotificationKind, email: boolean) =>
    onChange(email ? muted.filter((k) => k !== kind) : [...muted, kind]);

  return (
    <fieldset className="grid gap-2" disabled={disabled}>
      <legend className="mb-1 font-semibold">{t("Email me when…")}</legend>
      {(Object.keys(kindLabels) as NotificationKind[]).map((kind) => (
        <label key={kind} className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={!muted.includes(kind)} onChange={(event) => toggle(kind, event.target.checked)} />
          {kindLabels[kind]}
        </label>
      ))}
    </fieldset>
  );
}
