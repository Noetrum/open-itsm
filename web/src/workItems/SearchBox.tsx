import { useState } from "react";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";

/** Server limit on search text (WorkItemService.SearchMaxLength). */
export const searchMaxLength = 200;

/** Full-text search for work items. Searches on submit; clearing the box clears the search at once. */
export function SearchBox({ onSearch }: { onSearch: (text: string) => void }) {
  const [draft, setDraft] = useState("");
  return (
    <form
      role="search"
      className="flex items-end gap-2"
      onSubmit={(e) => {
        e.preventDefault();
        onSearch(draft.trim());
      }}
    >
      <div className="grid gap-1.5">
        <Label htmlFor="search">Search</Label>
        <Input
          id="search"
          type="search"
          value={draft}
          maxLength={searchMaxLength}
          placeholder='Words, "a phrase", -exclude or INC000123'
          onChange={(e) => {
            setDraft(e.target.value);
            if (e.target.value === "") onSearch("");
          }}
        />
      </div>
      <Button type="submit" variant="outline">
        Search
      </Button>
    </form>
  );
}
