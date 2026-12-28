import { useMe } from "@/api/queries";

/** Whether the signed-in person holds a permission. Only shapes what's shown; the API enforces it. */
export function useCan(permission: string): boolean {
  return useMe().data?.permissions.some((p) => p.permission === permission) ?? false;
}
