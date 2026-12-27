import { useMe } from "@/api/queries";

/** Groups and people are picked by name, which needs people.read; without it their ids are typed. */
export function useCanReadPeople(): boolean {
  return useMe().data?.permissions.some((p) => p.permission === "people.read") ?? false;
}
