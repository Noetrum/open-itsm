import { useTypes } from "@/api/queries";

/** Turns a type's key into its name, or leaves the key while names load. */
export function useTypeName(): (key: string) => string {
  const types = useTypes().data;
  return (key) => types?.find((t) => t.key === key)?.name ?? key;
}
