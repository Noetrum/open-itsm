import { useState } from "react";
import type { Article, ArticleRequest } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { articleLimits, validateArticle } from "./knowledgeModel";

const textArea = "min-h-24 w-full rounded-md border bg-background px-3 py-2 text-sm";

/** Title, summary, body and audience. New articles start Internal, so nothing reaches the portal by accident. */
export function ArticleForm({
  initial,
  submitting,
  serverErrors,
  onSubmit,
}: {
  initial?: Article;
  submitting: boolean;
  serverErrors: Record<string, string>;
  onSubmit: (request: ArticleRequest) => void;
}) {
  const [title, setTitle] = useState(initial?.title ?? "");
  const [summary, setSummary] = useState(initial?.summary ?? "");
  const [body, setBody] = useState(initial?.body ?? "");
  const [audience, setAudience] = useState<"Internal" | "Public">(initial?.audience === "Public" ? "Public" : "Internal");
  const [errors, setErrors] = useState<Record<string, string>>({});
  const shown = { ...serverErrors, ...errors };

  return (
    <form
      className="grid gap-4 p-4"
      onSubmit={(e) => {
        e.preventDefault();
        const request: ArticleRequest = { title, summary: summary.trim() === "" ? null : summary, body, audience };
        const found = validateArticle(request);
        setErrors(found);
        if (Object.keys(found).length === 0) onSubmit(request);
      }}
    >
      <div className="grid gap-1.5">
        <Label htmlFor="article-title">Title</Label>
        <Input id="article-title" value={title} maxLength={articleLimits.title} onChange={(e) => setTitle(e.target.value)} aria-invalid={!!shown.title} />
        {shown.title && <p className="text-sm text-destructive">{shown.title}</p>}
      </div>
      <div className="grid gap-1.5">
        <Label htmlFor="article-summary">Summary (optional)</Label>
        <Input id="article-summary" value={summary} maxLength={articleLimits.summary} onChange={(e) => setSummary(e.target.value)} aria-invalid={!!shown.summary} />
        {shown.summary && <p className="text-sm text-destructive">{shown.summary}</p>}
      </div>
      <div className="grid gap-1.5">
        <Label htmlFor="article-body">Body</Label>
        <textarea
          id="article-body"
          className={`${textArea} min-h-64 font-mono`}
          value={body}
          maxLength={articleLimits.body}
          onChange={(e) => setBody(e.target.value)}
          aria-invalid={!!shown.body}
        />
        {shown.body && <p className="text-sm text-destructive">{shown.body}</p>}
      </div>
      <fieldset className="grid gap-1.5">
        <legend className="text-sm font-medium">Audience</legend>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="audience" checked={audience === "Internal"} onChange={() => setAudience("Internal")} />
          Staff only
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="radio" name="audience" checked={audience === "Public"} onChange={() => setAudience("Public")} />
          Everyone, including the self-service portal (once published)
        </label>
      </fieldset>
      <div>
        <Button type="submit" disabled={submitting}>
          {submitting ? "Saving…" : "Save"}
        </Button>
      </div>
    </form>
  );
}
