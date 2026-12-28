import { useState } from "react";
import { useTypes } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { FilterEditor, type FilterResult } from "./FilterEditor";

interface QueryBuilderProps {
  /** The filter to start from, as JSON Logic text. Re-key the builder to load another. */
  initial: string;
  onSearch: (filter: string) => void;
}

/**
 * Builds a work item search and runs it. Nothing runs until Search is pressed, so half-made conditions never empty
 * the list.
 */
export function QueryBuilder({ initial, onSearch }: QueryBuilderProps) {
  const types = useTypes();
  const [result, setResult] = useState<FilterResult>({ filter: initial });
  const [attempted, setAttempted] = useState(false);
  if (types.isPending) return <p role="status">Loading fields…</p>;
  if (types.isError) {
    return (
      <p role="alert" className="text-destructive">
        {types.error.message}
      </p>
    );
  }
  return (
    <form
      aria-label="Advanced search"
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
        title="Search"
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
        <Button type="submit">Run search</Button>
      </div>
    </form>
  );
}
