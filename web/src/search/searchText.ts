import { fieldErrors } from "@/api/problems";
import { t } from "@/i18n/i18n";

/** Why a list couldn't be searched: what's wrong with the search text, when that's it. */
export const listError = (error: Error): string => fieldErrors(error).q ?? error.message;

/** Says that nothing matches, and why that may be when the text has something like a field in it. */
export const nothingMatches = (text: string): string =>
  [
    t('Nothing matches "{text}".', { text }),
    ...(/(^|\s)-?[\p{L}][\p{L}\p{N}_.-]*[:=<>]\S/u.test(text) ? [t("Text before a colon that isn't a field's name is searched for as words: check its spelling.")] : []),
  ].join(" ");
