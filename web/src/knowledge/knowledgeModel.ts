import type { Article, ArticleRequest } from "@/api/queries";

type Me = { permissions: readonly { permission: string }[] } | undefined;

const has = (me: Me, permission: string) => me?.permissions.some((p) => p.permission === permission) ?? false;

/** Writes drafts (kb.draft). Only hides controls; the API enforces access. */
export const canWriteArticles = (me: Me) => has(me, "kb.draft") || has(me, "kb.publish");

/** Publishes, retires and edits what readers see (kb.publish). */
export const canPublishArticles = (me: Me) => has(me, "kb.publish");

/**
 * Whether the caller may edit (or delete) this article: knowledge managers (kb.publish) anything; writers (kb.draft)
 * only their own drafts.
 */
export function canEdit(article: Pick<Article, "status" | "author">, me: Me, myPersonId: string | undefined): boolean {
  if (canPublishArticles(me)) return true;
  return article.status === "Draft" && has(me, "kb.draft") && myPersonId !== undefined && article.author.id === myPersonId;
}

/** Server limits (Article.*MaxLength). */
export const articleLimits = { title: 200, summary: 500, body: 100_000 } as const;

export function validateArticle(request: ArticleRequest): Record<string, string> {
  const errors: Record<string, string> = {};
  const title = request.title?.trim() ?? "";
  if (title === "") errors.title = "A title is required.";
  else if (title.length > articleLimits.title) errors.title = `Titles can be at most ${articleLimits.title} characters.`;
  if ((request.summary?.trim().length ?? 0) > articleLimits.summary) errors.summary = `Summaries can be at most ${articleLimits.summary} characters.`;
  const body = request.body?.trim() ?? "";
  if (body === "") errors.body = "A body is required.";
  else if (body.length > articleLimits.body) errors.body = `Bodies can be at most ${articleLimits.body} characters.`;
  return errors;
}

/** Label for a status, tolerating values added later. */
export function statusLabel(status: string): string {
  return status === "Draft" ? "Draft" : status === "Published" ? "Published" : status === "Retired" ? "Retired" : status;
}

/** Label for an audience; unknown values are shown as restricted. */
export function audienceLabel(audience: string): string {
  return audience === "Public" ? "Everyone (portal)" : "Staff only";
}
