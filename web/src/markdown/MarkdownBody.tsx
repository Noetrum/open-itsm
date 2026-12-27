import { renderMarkdown } from "./renderMarkdown";

/**
 * The only place the app inserts HTML: Markdown converted by renderMarkdown, which escapes raw HTML and sanitizes
 * the result to an allow-list. Takes Markdown, never HTML, so callers can't pass markup through.
 */
export function MarkdownBody({ markdown, className }: { markdown: string; className?: string }) {
  return <div className={className} dangerouslySetInnerHTML={{ __html: renderMarkdown(markdown) }} />;
}
