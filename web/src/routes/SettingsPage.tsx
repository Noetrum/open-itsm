import { useSystemSettings } from "@/api/queries";
import { HelpLink } from "@/help/HelpLink";
import { SettingForm } from "@/settings/SettingForm";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

export function SettingsPage() {
  const settings = useSystemSettings();

  return (
    <section className="mx-auto grid max-w-3xl gap-4">
      <div>
        <PageTitle>{t("Settings")} <HelpLink topic="settings" /></PageTitle>
        <p className="text-sm text-muted-foreground">{t("Limits and choices that apply to everyone, as soon as they're saved. Changes are recorded in the audit log.")}</p>
      </div>
      <p role="status" className="text-muted-foreground empty:hidden">{settings.isPending ? t("Loading…") : ""}</p>
      {settings.isError && (
        <ErrorMessage onRetry={() => void settings.refetch()}>{settings.error.message}</ErrorMessage>
      )}
      {/* Keyed by ETag so a saved or reloaded setting starts from its current value. */}
      {settings.data?.map((setting) => <SettingForm key={`${setting.key}:${setting.etag}`} setting={setting} />)}
    </section>
  );
}
