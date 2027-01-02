import { t } from "@/i18n/i18n";

/** What uses a list, which the server names in English, such as "field incident.category". */
export function describeUse(use: string): string {
  const [, kind, name = ""] = /^(field|lifecycle of|built-in field) (\S+)$/.exec(use) ?? [];
  if (kind === "field") return t("field {name}", { name });
  if (kind === "lifecycle of") return t("lifecycle of {name}", { name });
  if (kind === "built-in field") return t("built-in field {name}", { name });
  if (use === "knowledge article categories") return t("knowledge article categories");
  return use === "service catalog categories" ? t("service catalog categories") : use;
}
