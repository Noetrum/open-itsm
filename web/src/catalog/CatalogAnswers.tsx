import type { CatalogRequest } from "@/api/catalog";

/** What was asked for from the catalog, as submitted. Answers render as text, never HTML. */
export function CatalogAnswers({ request }: { request: CatalogRequest }) {
  if (request.answers.length === 0) return null;
  return (
    <dl className="grid gap-3 sm:grid-cols-2">
      {request.answers.map((a) => (
        <div key={a.key} className="grid gap-0.5">
          <dt className="text-xs font-medium text-muted-foreground">{a.label}</dt>
          <dd className="whitespace-pre-wrap break-words text-sm">{a.text}</dd>
        </div>
      ))}
    </dl>
  );
}
