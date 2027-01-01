import { locale, plural } from "@/i18n/i18n";


/** In the units the size limit is set in, where 1 MB is 1,024 KB. */
export function formatFileSize(bytes: number): string {
  if (bytes < 1024) return plural(bytes, "{count} byte", "{count} bytes");
  const kilobytes = bytes / 1024;
  const [value, unit] = kilobytes < 1023.5 ? [kilobytes, "KB"] : [kilobytes / 1024, "MB"];
  return `${(value < 10 ? Number(value.toFixed(1)) : Math.round(value)).toLocaleString(locale())} ${unit}`;
}
