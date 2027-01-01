import { useState, type KeyboardEvent } from "react";
import { usePeopleSearch } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { ErrorMessage } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

export interface PickedPerson {
  id: string;
  displayName: string;
}

interface PersonPickerProps {
  id: string;
  value: PickedPerson | null;
  invalid?: boolean;
  describedBy?: string;
  onChange: (person: PickedPerson | null) => void;
}

/**
 * Picks an active person by name. Not a <form>, so it can sit inside one: Enter searches
 * instead of submitting the surrounding form.
 */
export function PersonPicker({ id, value, invalid = false, describedBy, onChange }: PersonPickerProps) {
  const [draft, setDraft] = useState("");
  const [search, setSearch] = useState("");
  const found = usePeopleSearch(search);
  const people = (found.data ?? []).filter((p) => p.isActive);

  if (value) {
    return (
      <div className="flex items-center gap-2 text-sm">
        <span id={id}>{value.displayName}</span>
        <Button size="sm" variant="ghost" onClick={() => onChange(null)}>
          {t("Change")}
        </Button>
      </div>
    );
  }

  const run = () => setSearch(draft.trim());
  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "Enter") {
      e.preventDefault();
      run();
    }
  };

  return (
    <div className="grid gap-2">
      <div className="flex gap-2">
        <Input
          id={id}
          type="search"
          value={draft}
          maxLength={200}
          placeholder={t("Name")}
          aria-invalid={invalid || undefined}
          aria-describedby={describedBy}
          onChange={(e) => setDraft(e.target.value)}
          onKeyDown={onKeyDown}
        />
        <Button variant="outline" onClick={run}>
          {t("Find")}
        </Button>
      </div>
      {search !== "" &&
        (found.isError ? (
          <ErrorMessage onRetry={() => void found.refetch()}>{found.error.message}</ErrorMessage>
        ) : found.isPending ? (
          <p className="text-sm text-muted-foreground">{t("Searching…")}</p>
        ) : people.length === 0 ? (
          <p className="text-sm text-muted-foreground">{t("No matching people.")}</p>
        ) : (
          <ul className="grid gap-1">
            {people.map((person) => (
              <li key={person.id} className="flex items-center justify-between gap-2 text-sm">
                <span>{person.displayName}</span>
                <Button size="sm" variant="outline" onClick={() => onChange({ id: person.id, displayName: person.displayName })}>
                  {t("Select")}
                </Button>
              </li>
            ))}
          </ul>
        ))}
    </div>
  );
}
