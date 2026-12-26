import { usePerson } from "@/api/queries";
import { PersonPicker } from "@/workItems/PersonPicker";

interface PersonFieldInputProps {
  id: string;
  value: unknown;
  invalid: boolean;
  describedBy?: string;
  disabled: boolean;
  onChange: (value: string | null) => void;
}

/** A person extension field: stores the person's id, shows and picks them by name. */
export function PersonFieldInput({ id, value, invalid, describedBy, disabled, onChange }: PersonFieldInputProps) {
  const personId = typeof value === "string" && value !== "" ? value : null;
  const person = usePerson(personId, { enabled: personId !== null });

  if (disabled) {
    return (
      <span id={id} className="text-sm">
        {personId === null ? "—" : (person.data?.displayName ?? personId)}
      </span>
    );
  }

  return (
    <PersonPicker
      id={id}
      value={personId === null ? null : { id: personId, displayName: person.data?.displayName ?? personId }}
      invalid={invalid}
      describedBy={describedBy}
      onChange={(picked) => onChange(picked?.id ?? null)}
    />
  );
}
