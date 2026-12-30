import type { Article } from "@/api/queries";
import { MarkdownBody } from "@/markdown/MarkdownBody";
import { PageTitle } from "@/components/ui/PageTitle";

/** An article's text. The body is Markdown, rendered to sanitized HTML (see renderMarkdown). */
export function ArticleView({ article }: { article: Article }) {
  return (
    <article className="grid gap-3">
      <div>
        <p className="font-mono text-xs text-muted-foreground">{article.number}</p>
        <PageTitle>{article.title}</PageTitle>
        {article.summary && <p className="text-muted-foreground">{article.summary}</p>}
      </div>
      <MarkdownBody markdown={article.body} className="article-body break-words text-sm leading-relaxed" />
      <p className="text-xs text-muted-foreground">
        Updated {new Date(article.updatedAt).toLocaleDateString()}
      </p>
    </article>
  );
}
