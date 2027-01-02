import { language } from "./i18n";

/** Pages whose text is translated. The others are still in English, whatever the language. */
const translated = [/^\/$/, /^\/portal(\/|$)/, /^\/notifications$/, /^\/approvals$/, /^\/work-items(\/[^/]+(\/impact)?)?$/, /^\/cmdb(?!\/(import|identification|precedence)$)(\/|$)/, /^\/(knowledge|releases|reports|dashboards?)(\/|$)/, /^\/(chats|change-calendar)$/, /^\/(automation|recurring-tickets|sla|approval-policies|catalog-items)(\/|$)/, /^\/(commands|automatic-assignment|announcements|list-columns|metadata-package)$/, /^\/(types|lists|roles|groups|people|integrations)(\/|$)/, /^\/(new-role|role-assignments|settings|audit|email-intake)$/];

/** The `lang` of a page that isn't in the document's language, so screen readers pronounce it as what it is. */
export const pageLanguage = (path: string | undefined) => (language() === "en" || path === undefined || translated.some((p) => p.test(path)) ? undefined : "en");
