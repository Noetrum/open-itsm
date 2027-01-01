import type { Article, ArticleRequest, ArticleRevision, ArticleStatus } from "@/api/queries";
import type { BadgeTone } from "@/components/ui/badge";
import { locale, t } from "@/i18n/i18n";

type Me = { permissions: readonly { permission: string }[] } | undefined;

const has = (me: Me, permission: string) => me?.permissions.some((p) => p.permission === permission) ?? false;

/** Reads articles (kb.read): published public ones, or more with kb.draft. Only hides controls; the API enforces access. */
export const canReadArticles = (me: Me) => has(me, "kb.read") || has(me, "kb.draft") || has(me, "kb.publish");

/** Writes drafts (kb.draft). Only hides controls; the API enforces access. */
export const canWriteArticles = (me: Me) => has(me, "kb.draft") || has(me, "kb.publish");

/** Publishes, retires and edits what readers see (kb.publish). */
export const canPublishArticles = (me: Me) => has(me, "kb.publish");

/**
 * Whether the caller may edit (or delete) this article directly: writers (kb.draft) their own drafts; knowledge
 * managers (kb.publish) drafts, articles in review and retired ones. Published articles change through revisions.
 */
export function canEdit(article: Pick<Article, "status" | "author">, me: Me, myPersonId: string | undefined): boolean {
  if (article.status === "Published") return false;
  if (canPublishArticles(me)) return true;
  return article.status === "Draft" && has(me, "kb.draft") && myPersonId !== undefined && article.author.id === myPersonId;
}

/** Whether the caller may change this revision: its author while it's a draft, knowledge managers always. */
export function canChangeRevision(revision: Pick<ArticleRevision, "status" | "author">, me: Me, myPersonId: string | undefined): boolean {
  if (revision.status === "Published") return false;
  if (canPublishArticles(me)) return true;
  return revision.status === "Draft" && has(me, "kb.draft") && myPersonId !== undefined && revision.author.id === myPersonId;
}

/** Server limits (Article.*MaxLength). */
export const articleLimits = { title: 200, summary: 500, body: 100_000 } as const;

export function validateArticle(request: ArticleRequest): Record<string, string> {
  const errors: Record<string, string> = {};
  const title = request.title?.trim() ?? "";
  if (title === "") errors.title = t("A title is required.");
  else if (title.length > articleLimits.title) errors.title = t("Titles can be at most {count} characters.", { count: articleLimits.title.toLocaleString(locale()) });
  if ((request.summary?.trim().length ?? 0) > articleLimits.summary) errors.summary = t("Summaries can be at most {count} characters.", { count: articleLimits.summary.toLocaleString(locale()) });
  const body = request.body?.trim() ?? "";
  if (body === "") errors.body = t("A body is required.");
  else if (body.length > articleLimits.body) errors.body = t("Bodies can be at most {count} characters.", { count: articleLimits.body.toLocaleString(locale()) });
  return errors;
}

/** Label for a status, tolerating values added later. */
export function statusLabel(status: string): string {
  const labels: Record<string, string> = { Draft: t("Draft|article"), InReview: t("In review|article"), Published: t("Published|article"), Retired: t("Retired|article") };
  return labels[status] ?? status;
}

/** Label for an audience; unknown values are shown as restricted. */
export function audienceLabel(audience: string): string {
  return audience === "Public" ? t("Everyone (portal)") : t("Staff only");
}

const statusTones: Record<ArticleStatus, BadgeTone> = { Draft: "neutral", InReview: "warning", Published: "success", Retired: "caution" };

export function statusTone(status: ArticleStatus): BadgeTone {
  return statusTones[status] ?? "neutral";
}
