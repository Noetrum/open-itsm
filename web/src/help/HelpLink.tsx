import { helpUrl, type HelpTopic } from "./helpTopics";

/** A small "Help" link to the administrator guide, opened in a new tab. Sits inside a page's heading. */
export function HelpLink({ topic }: { topic: HelpTopic }) {
  return (
    <a
      href={helpUrl(topic)}
      target="_blank"
      rel="noopener noreferrer"
      className="ml-2 align-middle text-xs font-normal text-muted-foreground underline-offset-4 hover:text-foreground hover:underline"
    >
      Help<span className="sr-only"> (administrator guide, opens in a new tab)</span>
    </a>
  );
}
