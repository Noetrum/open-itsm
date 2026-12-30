import { keepPreviousData, useInfiniteQuery, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, unwrap, type Schemas } from "./client";

export type IntegrationClient = Schemas["IntegrationClientDto"];
export type ApiKey = Schemas["ApiKeyDto"];
export type CreatedApiKey = Schemas["CreatedApiKeyDto"];
export type EnrolledAgent = Schemas["EnrolledAgentDto"];
export type AllowedNetwork = Schemas["AllowedNetworkDto"];
export type PermissionInfo = Schemas["PermissionDto"];

const keys = {
  clients: ["integrations", "clients"] as const,
  client: (clientId: string) => ["integrations", "clients", clientId] as const,
};

/** Throws an ApiError for a failed call that has no response body to read (DELETE). */
function ensureOk(result: { error?: unknown; response: Response }) {
  if (!result.response.ok) unwrap({ ...result, data: undefined });
}

export function useIntegrationClients() {
  return useQuery({
    queryKey: keys.clients,
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/integrations/clients", { signal })),
  });
}

/** A client with the ETag to send back as If-Match. */
export function useIntegrationClient(clientId: string) {
  return useQuery({
    queryKey: [...keys.client(clientId), "details"],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/integrations/clients/{clientId}", { params: { path: { clientId } }, signal });
      return { client: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useCreateIntegrationClient() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Client registered." },
    mutationFn: async (request: Schemas["CreateIntegrationClientRequest"]) => unwrap(await api.POST("/api/v1/integrations/clients", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: keys.clients }),
  });
}

export function useUpdateIntegrationClient(clientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Client saved." },
    mutationFn: async ({ etag, request }: { etag: string | undefined; request: Schemas["UpdateIntegrationClientRequest"] }) =>
      unwrap(await api.PUT("/api/v1/integrations/clients/{clientId}", { params: { path: { clientId }, header: { "If-Match": etag } }, body: request })),
    // Not after a failure: reloading would restart the form and drop the person's edits and the error.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: keys.clients }),
  });
}

export function useDeleteIntegrationClient(clientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Client deleted." },
    mutationFn: async (etag: string | undefined) =>
      ensureOk(await api.DELETE("/api/v1/integrations/clients/{clientId}", { params: { path: { clientId }, header: { "If-Match": etag } } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: keys.clients }),
  });
}

/** Every permission the server publishes, to grant to clients. */
export function usePermissionCatalog() {
  return useQuery({
    queryKey: ["permissions"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/permissions", { signal })),
    staleTime: 5 * 60_000,
  });
}

/** A client's permissions with their ETag. Reading and changing them needs roles.assign. */
export function useClientPermissions(clientId: string, enabled: boolean) {
  return useQuery({
    enabled,
    queryKey: [...keys.client(clientId), "permissions"],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/integrations/clients/{clientId}/permissions", { params: { path: { clientId } }, signal });
      return { permissions: unwrap(result).permissions, etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useSetClientPermissions(clientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Permissions saved." },
    mutationFn: async ({ etag, permissions }: { etag: string | undefined; permissions: string[] }) =>
      unwrap(
        await api.PUT("/api/v1/integrations/clients/{clientId}/permissions", { params: { path: { clientId }, header: { "If-Match": etag } }, body: { permissions } }),
      ),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: keys.clients }),
  });
}

export function useApiKeys(clientId: string) {
  return useQuery({
    queryKey: [...keys.client(clientId), "api-keys"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/integrations/clients/{clientId}/api-keys", { params: { path: { clientId } }, signal })),
  });
}

/** Issues a key. The secret is in the result only; it can't be read again. */
export function useCreateApiKey(clientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    // Don't keep the secret in the mutation cache once the page is gone.
    gcTime: 0,
    mutationFn: async (request: Schemas["CreateApiKeyRequest"]) =>
      unwrap(await api.POST("/api/v1/integrations/clients/{clientId}/api-keys", { params: { path: { clientId } }, body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: keys.clients }),
  });
}

export function useRevokeApiKey(clientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Key revoked." },
    mutationFn: async (id: string) => ensureOk(await api.DELETE("/api/v1/integrations/clients/{clientId}/api-keys/{id}", { params: { path: { clientId, id } } })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: keys.clients }),
  });
}

/** The devices whose agents enrolled with a client, newest first. */
export function useEnrolledAgents(clientId: string, search: string) {
  return useInfiniteQuery({
    queryKey: [...keys.client(clientId), "agents", { search }],
    placeholderData: keepPreviousData,
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(
        await api.GET("/api/v1/integrations/clients/{clientId}/agents", {
          params: { path: { clientId }, query: { search: search || undefined, after: pageParam } },
          signal,
        }),
      ),
    getNextPageParam: (page) => page.next ?? undefined,
  });
}

/** Stops a device's key and keeps the device from enrolling again. */
export function useBlockAgent(clientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Device blocked." },
    mutationFn: async (id: string) =>
      ensureOk(await api.POST("/api/v1/integrations/clients/{clientId}/agents/{id}/block", { params: { path: { clientId, id } } })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: [...keys.client(clientId), "agents"] }),
  });
}

/** Forgets a device, so it can enrol again. */
export function useReleaseAgent(clientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Device released." },
    mutationFn: async (id: string) =>
      ensureOk(await api.DELETE("/api/v1/integrations/clients/{clientId}/agents/{id}", { params: { path: { clientId, id } } })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: [...keys.client(clientId), "agents"] }),
  });
}

export function useAllowedNetworks(clientId: string) {
  return useQuery({
    queryKey: [...keys.client(clientId), "networks"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/integrations/allowed-networks", { params: { query: { clientId } }, signal })),
  });
}

export function useAddAllowedNetwork(clientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Network added." },
    mutationFn: async ({ network, description }: { network: string; description: string }) =>
      unwrap(await api.POST("/api/v1/integrations/allowed-networks", { body: { clientId, network, description } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: [...keys.client(clientId), "networks"] }),
  });
}

export function useRemoveAllowedNetwork(clientId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Network removed." },
    mutationFn: async (id: string) => ensureOk(await api.DELETE("/api/v1/integrations/allowed-networks/{id}", { params: { path: { id } } })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: [...keys.client(clientId), "networks"] }),
  });
}

export type Webhook = Schemas["WebhookDto"];
export type WebhookDelivery = Schemas["WebhookDeliveryDto"];

const webhookKeys = {
  all: ["integrations", "webhooks"] as const,
  one: (id: string) => ["integrations", "webhooks", id] as const,
};

export function useWebhooks() {
  return useQuery({
    queryKey: webhookKeys.all,
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/integrations/webhooks", { signal })),
  });
}

export function useWebhook(id: string) {
  return useQuery({
    queryKey: [...webhookKeys.one(id), "details"],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/integrations/webhooks/{id}", { params: { path: { id } }, signal });
      return { webhook: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

/** Creates a webhook. Its signing secret is in the result only. */
export function useCreateWebhook() {
  const queryClient = useQueryClient();
  return useMutation({
    gcTime: 0,
    mutationFn: async (request: Schemas["CreateWebhookRequest"]) => unwrap(await api.POST("/api/v1/integrations/webhooks", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: webhookKeys.all }),
  });
}

export function useUpdateWebhook(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Webhook saved." },
    mutationFn: async ({ etag, request }: { etag: string | undefined; request: Schemas["UpdateWebhookRequest"] }) =>
      unwrap(await api.PUT("/api/v1/integrations/webhooks/{id}", { params: { path: { id }, header: { "If-Match": etag } }, body: request })),
    // Not after a failure: reloading would restart the form and drop the person's edits and the error.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: webhookKeys.all }),
  });
}

export function useDeleteWebhook(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Webhook deleted." },
    mutationFn: async (etag: string | undefined) =>
      ensureOk(await api.DELETE("/api/v1/integrations/webhooks/{id}", { params: { path: { id }, header: { "If-Match": etag } } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: webhookKeys.all }),
  });
}

/** Replaces the signing secret; the new one is in the result only. */
export function useRotateWebhookSecret(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    gcTime: 0,
    mutationFn: async (etag: string | undefined) =>
      unwrap(await api.POST("/api/v1/integrations/webhooks/{id}/rotate-secret", { params: { path: { id }, header: { "If-Match": etag } } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: webhookKeys.one(id) }),
  });
}

export function useWebhookDeliveries(id: string, status: WebhookDelivery["status"] | undefined) {
  return useQuery({
    queryKey: [...webhookKeys.one(id), "deliveries", { status }],
    queryFn: async ({ signal }) =>
      unwrap(await api.GET("/api/v1/integrations/webhooks/{id}/deliveries", { params: { path: { id }, query: { status, limit: 50 } }, signal })),
  });
}

export function useRedeliver(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Delivery queued again." },
    mutationFn: async (deliveryId: string) =>
      unwrap(await api.POST("/api/v1/integrations/webhooks/{id}/deliveries/{deliveryId}/redeliver", { params: { path: { id, deliveryId } } })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: [...webhookKeys.one(id), "deliveries"] }),
  });
}

export function useAllowedOrigins() {
  return useQuery({
    queryKey: ["integrations", "origins"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/integrations/allowed-origins", { signal })),
  });
}

export function useAddAllowedOrigin() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Origin added." },
    mutationFn: async ({ origin, description }: { origin: string; description: string }) =>
      unwrap(await api.POST("/api/v1/integrations/allowed-origins", { body: { origin, description } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["integrations", "origins"] }),
  });
}

export function useRemoveAllowedOrigin() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Origin removed." },
    mutationFn: async (id: string) => ensureOk(await api.DELETE("/api/v1/integrations/allowed-origins/{id}", { params: { path: { id } } })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["integrations", "origins"] }),
  });
}
