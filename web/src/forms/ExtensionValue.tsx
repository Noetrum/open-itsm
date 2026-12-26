import { usePerson } from "@/api/queries";
import type { ExtensionDisplayValue } from "./extensionDisplay";

/** An extension value as text; person fields show the person's name once it loads (their id if it can't be read). */
export function ExtensionValue({ value }: { value: ExtensionDisplayValue }) {
  if (value.personId !== undefined) return <PersonName id={value.personId} />;
  return <>{value.text}</>;
}

function PersonName({ id }: { id: string }) {
  const person = usePerson(id);
  return <>{person.data?.displayName ?? id}</>;
}
