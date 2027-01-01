import { useTypes } from "@/api/queries";
import { shipped } from "@/i18n/i18n";

/** Turns a type's key into its name in the chosen language, or leaves the key while names load. */
export function useTypeName(): (key: string) => string {
  const types = useTypes().data;
  return (key) => shipped(types?.find((t) => t.key === key)?.name ?? key);
}
