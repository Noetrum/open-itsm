import type { SystemSetting } from "@/api/queries";
import { t } from "@/i18n/i18n";

/** The typed value as a whole number in the setting's range, or what's wrong with it. */
export function parseSetting(text: string, setting: Pick<SystemSetting, "minimum" | "maximum">): { value: number } | { error: string } {
  const trimmed = text.trim();
  const value = Number(trimmed);
  if (!/^\d+$/.test(trimmed) || value < setting.minimum || value > setting.maximum) {
    return { error: t("Enter a whole number from {minimum} to {maximum}.", { minimum: setting.minimum, maximum: setting.maximum }) };
  }
  return { value };
}
