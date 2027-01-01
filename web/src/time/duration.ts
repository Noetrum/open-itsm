import { locale } from "@/i18n/i18n";


const maxMinutes = 24 * 60;

/** Reads what people type for a duration: "90", "1h 30m", "1:30", "1.5h" or "45m". Undefined when it isn't one from a minute to a day. */
export function parseDuration(text: string): number | undefined {
  const input = text.trim().toLowerCase().replace(",", ".");
  let minutes: number | undefined;
  const clock = /^(\d{1,2}):([0-5]\d)$/.exec(input);
  const words = /^(?:(\d+(?:\.\d+)?)\s*h(?:ours?|rs?)?)?\s*(?:(\d+)\s*m(?:in(?:ute)?s?)?)?$/.exec(input);
  if (clock) minutes = Number(clock[1]) * 60 + Number(clock[2]);
  else if (/^\d+$/.test(input)) minutes = Number(input);
  else if (input !== "" && words) minutes = Math.round(Number(words[1] ?? 0) * 60) + Number(words[2] ?? 0);
  return minutes !== undefined && minutes >= 1 && minutes <= maxMinutes ? minutes : undefined;
}

/** "1 h 30 min", "45 min" or "2 h". */
export function formatDuration(minutes: number): string {
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  if (hours === 0) return `${rest} min`;
  return rest === 0 ? `${hours.toLocaleString(locale())} h` : `${hours.toLocaleString(locale())} h ${rest} min`;
}
