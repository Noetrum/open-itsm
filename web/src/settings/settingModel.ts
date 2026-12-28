import type { SystemSetting } from "@/api/queries";

/** The typed value as a whole number in the setting's range, or what's wrong with it. */
export function parseSetting(text: string, setting: Pick<SystemSetting, "minimum" | "maximum">): { value: number } | { error: string } {
  const trimmed = text.trim();
  const value = Number(trimmed);
  if (!/^\d+$/.test(trimmed) || value < setting.minimum || value > setting.maximum) {
    return { error: `Enter a whole number from ${setting.minimum} to ${setting.maximum}.` };
  }
  return { value };
}
