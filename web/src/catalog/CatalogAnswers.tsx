import type { CatalogRequest } from "@/api/catalog";
import { Detail, DetailList } from "@/components/ui/details";

/** What was asked for from the catalog, as submitted. Answers render as text, never HTML. */
export function CatalogAnswers({ request }: { request: CatalogRequest }) {
  if (request.answers.length === 0) return null;
  return (
    <DetailList className="sm:grid-cols-2">
      {request.answers.map((a) => (
        <Detail key={a.key} label={a.label}>
          {a.text}
        </Detail>
      ))}
    </DetailList>
  );
}
