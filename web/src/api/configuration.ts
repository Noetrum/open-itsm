import { useMutation, useQuery, useQueryClient, type QueryClient } from "@tanstack/react-query";
import { api, ApiError, unwrap, type Problem, type Schemas } from "./client";

export type TypeSummary = Schemas["TypeSummaryDto"];
export type CreateTypeRequest = Schemas["CreateTypeRequest"];
export type AddFieldRequest = Schemas["AddFieldRequest"];
export type FieldType = Schemas["FieldType"];
export type ValueList = Schemas["ValueListDto"];
export type ValueListItem = Schemas["ValueListItemRequest"];
export type SaveValueList = Schemas["UpdateValueListRequest"];

/** Types show their lists' values and lists show the fields using them, so a change to either refreshes both. */
function refreshConfiguration(queryClient: QueryClient) {
  void queryClient.invalidateQueries({ queryKey: ["lists"] });
  return queryClient.invalidateQueries({ queryKey: ["types"] });
}

/** A value list with the ETag to send back as If-Match; built-in lists have none, because they can't change. */
export function useValueList(key: string | null) {
  return useQuery({
    // Apart from the plain lists other pages read under ["lists", key].
    queryKey: ["lists", "versioned", key],
    enabled: key !== null,
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/lists/{key}", { params: { path: { key: key ?? "" } }, signal });
      return { list: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useSaveValueList() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ key, list, existing }: { key: string; list: SaveValueList; existing?: { etag: string | undefined } }) =>
      existing === undefined
        ? unwrap(await api.POST("/api/v1/lists", { body: { key, ...list } }))
        : unwrap(await api.PUT("/api/v1/lists/{key}", { params: { path: { key }, header: { "If-Match": existing.etag } }, body: list })),
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

export function useDeleteValueList() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ key, etag }: { key: string; etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/lists/{key}", { params: { path: { key }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    // Exact, so the deleted list isn't fetched again before the page is left.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["lists"], exact: true }),
  });
}

export function useCreateType() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (request: CreateTypeRequest) => unwrap(await api.POST("/api/v1/types", { body: request })),
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

export function useAddField(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (request: AddFieldRequest) => unwrap(await api.POST("/api/v1/types/{key}/fields", { params: { path: { key: typeKey } }, body: request })),
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

export type Lifecycle = Schemas["LifecycleDto"];
export type SetLifecycle = Schemas["SetLifecycleRequest"];

/** The lifecycle a type follows, its own or inherited. Only its own has an ETag, needed to change or delete it. */
export function useLifecycle(typeKey: string) {
  return useQuery({
    // Under "types", so a change to any type or list refreshes it.
    queryKey: ["types", "lifecycle", typeKey],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/types/{key}/lifecycle", { params: { path: { key: typeKey } }, signal });
      return { lifecycle: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useSetLifecycle(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ lifecycle, etag }: { lifecycle: SetLifecycle; etag: string | undefined }) =>
      unwrap(await api.PUT("/api/v1/types/{key}/lifecycle", { params: { path: { key: typeKey }, header: { "If-Match": etag } }, body: lifecycle })),
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

export function useDeleteLifecycle(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ etag }: { etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/types/{key}/lifecycle", { params: { path: { key: typeKey }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => refreshConfiguration(queryClient),
  });
}
