import { helpUrl, type HelpTopic } from "./helpTopics";
import { t } from "@/i18n/i18n";

/** A small "Help" link to the administrator guide, opened in a new tab. Sits inside a page's heading. */
export function HelpLink({ topic }: { topic: HelpTopic }) {
  return (
    <a
      href={helpUrl(topic)}
      target="_blank"
      rel="noopener noreferrer"
      className="ml-2 align-middle text-xs font-normal text-muted-foreground underline-offset-4 hover:text-foreground hover:underline"
    >
      {t("Help")}<span className="sr-only"> {t("(administrator guide, opens in a new tab)")}</span>
    </a>
  );
}
