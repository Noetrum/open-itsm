import { useState } from "react";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { t } from "@/i18n/i18n";

/** Server limit on search text (WorkItemService.SearchMaxLength). */
export const searchMaxLength = 200;

/** Full-text search. Searches on submit; clearing the box clears the search at once. Re-key it to reset to a new `initial`. */
export function SearchBox({
  onSearch,
  initial = "",
  id = "search",
  label = t("Search"),
  placeholder = t('Words, "a phrase", -exclude or INC000123'),
}: {
  onSearch: (text: string) => void;
  id?: string;
  label?: string;
  placeholder?: string;
  initial?: string;
}) {
  const [draft, setDraft] = useState(initial);
  return (
    <form
      role="search"
      className="flex max-w-full items-end gap-2"
      onSubmit={(e) => {
        e.preventDefault();
        onSearch(draft.trim());
      }}
    >
      <div className="grid min-w-0 grid-cols-1 gap-1.5">
        <Label htmlFor={id}>{label}</Label>
        <Input
          id={id}
          type="search"
          className="w-80 max-w-full"
          value={draft}
          maxLength={searchMaxLength}
          placeholder={placeholder}
          onChange={(e) => {
            setDraft(e.target.value);
            if (e.target.value === "") onSearch("");
          }}
        />
      </div>
      <Button type="submit" variant="outline">
        {t("Search")}
      </Button>
    </form>
  );
}
