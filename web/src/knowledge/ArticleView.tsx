import type { Article } from "@/api/queries";

/** An article's text. The body is shown as plain text (never as HTML), keeping its line breaks. */
export function ArticleView({ article }: { article: Article }) {
  return (
    <article className="grid gap-3">
      <div>
        <p className="font-mono text-xs text-muted-foreground">{article.number}</p>
        <h1 className="text-xl font-semibold">{article.title}</h1>
        {article.summary && <p className="text-muted-foreground">{article.summary}</p>}
      </div>
      <div className="whitespace-pre-wrap break-words text-sm leading-relaxed">{article.body}</div>
      <p className="text-xs text-muted-foreground">
        Updated {new Date(article.updatedAt).toLocaleDateString()}
      </p>
    </article>
  );
}
