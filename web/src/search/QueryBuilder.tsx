import { useState } from "react";
import { useTypes } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { FilterEditor, type FilterResult } from "./FilterEditor";
import type { SearchFamily } from "./searchFields";
import { ErrorMessage } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

interface QueryBuilderProps {
  /** The filter to start from, as JSON Logic text. Re-key the builder to load another. */
  initial: string;
  onSearch: (filter: string) => void;
  /** What is searched; work items by default. */
  family?: SearchFamily;
}

/**
 * Builds a search of a list and runs it. Nothing runs until Search is pressed, so half-made conditions never empty
 * the list.
 */
export function QueryBuilder({ initial, onSearch, family }: QueryBuilderProps) {
  const types = useTypes();
  const [result, setResult] = useState<FilterResult>({ filter: initial });
  const [attempted, setAttempted] = useState(false);
  if (types.isPending) return <p role="status">{t("Loading fields…")}</p>;
  if (types.isError) {
    return (
      <ErrorMessage onRetry={() => void types.refetch()}>{types.error.message}</ErrorMessage>
    );
  }
  return (
    <form
      aria-label={t("Advanced search")}
      className="grid gap-3 text-sm"
      onSubmit={(e) => {
        e.preventDefault();
        setAttempted(true);
        if ("filter" in result) onSearch(result.filter);
      }}
    >
      <FilterEditor
        initial={initial}
        types={types.data}
        title={t("Search")}
        family={family}
        onChange={(next) => {
          setAttempted(false);
          setResult(next);
        }}
      />
      {attempted && "error" in result && (
        <p role="alert" className="text-destructive">
          {result.error}
        </p>
      )}
      <div>
        <Button type="submit">{t("Run search")}</Button>
      </div>
    </form>
  );
}
