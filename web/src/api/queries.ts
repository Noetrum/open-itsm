import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, unwrap, type Schemas } from "./client";

export const queryKeys = {
  workItems: (filter: string | undefined) => ["work-items", { filter }] as const,
  type: (key: string) => ["types", key] as const,
};

export function useWorkItems(filter: string | undefined) {
  return useInfiniteQuery({
    queryKey: queryKeys.workItems(filter),
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/work-items", { params: { query: { before: pageParam, filter, limit: 50 } }, signal })),
    getNextPageParam: (page) => page.nextBefore ?? undefined,
  });
}

export function useType(key: string) {
  return useQuery({
    queryKey: queryKeys.type(key),
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/types/{key}", { params: { path: { key } }, signal })),
    staleTime: 5 * 60_000,
  });
}

/**
 * Creates a work item. Each submission carries an Idempotency-Key, so a retry after a dropped
 * connection returns the original result instead of creating a duplicate.
 */
export function useCreateWorkItem() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ request, idempotencyKey }: { request: Schemas["CreateWorkItemRequest"]; idempotencyKey: string }) =>
      unwrap(await api.POST("/api/v1/work-items", { body: request, params: { header: { "Idempotency-Key": idempotencyKey } } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["work-items"] }),
  });
}
