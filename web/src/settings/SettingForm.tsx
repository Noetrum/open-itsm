import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useResetSystemSetting, useSaveSystemSetting, type SystemSetting } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input, Select } from "@/components/ui/input";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { parseSetting } from "./settingModel";
import { shipped, t } from "@/i18n/i18n";

function generalError(error: unknown): string | undefined {
  if (error instanceof ApiError && error.status === 412) return t("Someone else changed this setting. Reload the page to see their change, then save again.");
  if (Object.keys(fieldErrors(error)).length > 0) return undefined;
  return error instanceof Error ? error.message : undefined;
}

/** One setting with its own Save, so a mistake or conflict in one doesn't hold up the others. */
export function SettingForm({ setting }: { setting: SystemSetting }) {
  const [text, setText] = useState(String(setting.value));
  const [mistake, setMistake] = useState<string>();
  const save = useSaveSystemSetting();
  const reset = useResetSystemSetting();
  const id = `setting-${setting.key}`;
  const message = mistake ?? fieldErrors(save.error)["value"];
  const general = generalError(save.error) ?? generalError(reset.error);
  const busy = save.isPending || reset.isPending;

  return (
    <Card>
      <form
        noValidate
        aria-label={shipped(setting.name)}
        className="grid gap-3"
        onSubmit={(event) => {
          event.preventDefault();
          reset.reset();
          const parsed = parseSetting(text, setting);
          setMistake("error" in parsed ? parsed.error : undefined);
          if ("value" in parsed) save.mutate({ key: setting.key, etag: setting.etag, value: parsed.value });
        }}
      >
        <FormRow id={id} label={shipped(setting.name)} message={message}>
          {setting.isSwitch ? (
            <Select id={id} className="max-w-40" value={text} onChange={(event) => setText(event.target.value)} {...invalidProps(id, message, `${id}-hint`)}>
              <option value="0">{t("Off")}</option>
              <option value="1">{t("On")}</option>
            </Select>
          ) : (
            <Input
              id={id}
              className="max-w-40"
              inputMode="numeric"
              value={text}
              onChange={(event) => setText(event.target.value)}
              {...invalidProps(id, message, `${id}-hint`)}
            />
          )}
        </FormRow>
        <p id={`${id}-hint`} className="text-xs text-muted-foreground">
          {shipped(setting.description)}{" "}
          {setting.isSwitch
            ? setting.defaultValue === 0 ? t("The default is off.") : t("The default is on.")
            : t("From {minimum} to {maximum}; the default is {defaultValue}.", { minimum: setting.minimum, maximum: setting.maximum, defaultValue: setting.defaultValue })}
        </p>
        {general && (
          <p role="alert" className="text-sm text-destructive">
            {general}
          </p>
        )}
        <div className="flex flex-wrap items-center gap-3">
          <Button type="submit" size="sm" disabled={busy}>
            {t("Save")}
          </Button>
          {setting.isCustomized && (
            <Button
              variant="outline"
              size="sm"
              disabled={busy}
              onClick={() => {
                save.reset();
                setMistake(undefined);
                reset.mutate({ key: setting.key, etag: setting.etag });
              }}
            >
              {t("Reset to default")}
            </Button>
          )}
          {setting.isCustomized && <Badge>{t("Changed from default")}</Badge>}
        </div>
      </form>
    </Card>
  );
}
