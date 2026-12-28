import { useSystemSettings } from "@/api/queries";
import { HelpLink } from "@/help/HelpLink";
import { SettingForm } from "@/settings/SettingForm";

export function SettingsPage() {
  const settings = useSystemSettings();

  return (
    <section className="mx-auto grid max-w-3xl gap-4">
      <div>
        <h1 className="text-xl font-semibold">Settings <HelpLink topic="settings" /></h1>
        <p className="text-sm text-muted-foreground">Limits that apply to everyone, as soon as they&apos;re saved. Changes are recorded in the audit log.</p>
      </div>
      <p role="status" className="text-muted-foreground empty:hidden">{settings.isPending ? "Loading…" : ""}</p>
      {settings.isError && (
        <p role="alert" className="text-destructive">
          {settings.error.message}
        </p>
      )}
      {/* Keyed by ETag so a saved or reloaded setting starts from its current value. */}
      {settings.data?.map((setting) => <SettingForm key={`${setting.key}:${setting.etag}`} setting={setting} />)}
    </section>
  );
}
