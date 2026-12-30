import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ApiError, unwrap, type Problem, type Schemas } from "./client";

export type CatalogOffer = Schemas["CatalogOfferDto"];
export type CatalogOfferQuestion = Schemas["CatalogOfferQuestionDto"];
export type CatalogItem = Schemas["CatalogItemDto"];
export type CatalogQuestion = Schemas["CatalogQuestion"];
export type CatalogQuestionType = Schemas["CatalogQuestionType"];
export type CatalogRequest = Schemas["CatalogRequestDto"];
export type CatalogTask = Schemas["CatalogTask"];
export type Fulfilment = Schemas["FulfilmentDto"];
export type FulfilmentStepStatus = Schemas["FulfilmentStepStatus"];
export type SaveCatalogItem = Schemas["SaveCatalogItemRequest"];
export type SubmitCatalogRequest = Schemas["SubmitCatalogRequest"];

/** What the caller can request (needs workitems.create). */
export function useCatalog() {
  return useQuery({
    queryKey: ["catalog"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/catalog", { signal })),
    staleTime: 60_000,
  });
}

export function useCatalogOffer(key: string) {
  return useQuery({
    queryKey: ["catalog", key],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/catalog/{key}", { params: { path: { key } }, signal })),
  });
}

/** Requests an item. Retrying with the same idempotency key can't create a second request. */
export function useSubmitCatalogRequest(key: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Request submitted." },
    mutationFn: async ({ request, idempotencyKey }: { request: SubmitCatalogRequest; idempotencyKey: string }) =>
      unwrap(await api.POST("/api/v1/catalog/{key}/requests", { params: { path: { key }, header: { "Idempotency-Key": idempotencyKey } }, body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["work-items"] }),
  });
}

/** A catalog request's tasks, read from the request or from one of them. `request` is null for other work items. */
export function useFulfilment(workItemId: string, { enabled = true } = {}) {
  return useQuery({
    queryKey: ["work-items", workItemId, "fulfilment"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/fulfilment", { params: { path: { id: workItemId } }, signal })),
    enabled,
  });
}

/** Every item, inactive ones included (needs catalog.manage). */
export function useCatalogItems() {
  return useQuery({
    queryKey: ["catalog-items"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/catalog-items", { signal })),
  });
}

/** An item with the ETag to send back as If-Match when saving or deleting it. */
export function useCatalogItem(key: string) {
  return useQuery({
    queryKey: ["catalog-items", key],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/catalog-items/{key}", { params: { path: { key } }, signal });
      return { item: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

/** Approval policies an item can name (needs catalog.manage). */
export function useCatalogPolicies() {
  return useQuery({
    queryKey: ["catalog-policies"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/catalog-policies", { signal })),
  });
}

/** Value lists, for categories and for questions whose options come from one. */
export function useValueLists() {
  return useQuery({
    queryKey: ["lists"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/lists", { signal })),
    staleTime: 5 * 60_000,
  });
}

export function useCatalogCategories() {
  const list = useQuery({
    queryKey: ["lists", "catalog_category"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/lists/{key}", { params: { path: { key: "catalog_category" } }, signal })),
    staleTime: 5 * 60_000,
  });
  return list.data?.values ?? [];
}

export function useSaveCatalogItem() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Catalog item saved." },
    mutationFn: async ({ key, item, existing }: { key: string; item: SaveCatalogItem; existing?: { etag: string | undefined } }) =>
      existing === undefined
        ? unwrap(await api.POST("/api/v1/catalog-items", { body: { key, item } }))
        : unwrap(await api.PUT("/api/v1/catalog-items/{key}", { params: { path: { key }, header: { "If-Match": existing.etag } }, body: item })),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["catalog"] });
      return queryClient.invalidateQueries({ queryKey: ["catalog-items"] });
    },
  });
}

export function useDeleteCatalogItem() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Catalog item deleted." },
    mutationFn: async ({ key, etag }: { key: string; etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/catalog-items/{key}", { params: { path: { key }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["catalog"] });
      return queryClient.invalidateQueries({ queryKey: ["catalog-items"], exact: true });
    },
  });
}
