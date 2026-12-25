import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ApiError, unwrap, type Problem, type Schemas } from "./client";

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
    enabled: key !== "",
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

export type AutomationRule = Schemas["AutomationRuleDto"];
export type AutomationRuleRequest = Schemas["CreateAutomationRuleRequest"];

/** The caller's roles and effective permissions; used only to show or hide features (the server enforces them). */
export function useMe() {
  return useQuery({
    queryKey: ["me"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/me", { signal })),
    staleTime: 5 * 60_000,
  });
}

export function useAutomationRules() {
  return useQuery({
    queryKey: ["automation", "rules"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/automation/rules", { signal })),
  });
}

/** A rule with the ETag to send back as If-Match when saving or deleting it. */
export function useAutomationRule(key: string) {
  return useQuery({
    queryKey: ["automation", "rules", key],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/automation/rules/{key}", { params: { path: { key } }, signal });
      return { rule: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useAutomationRuns(ruleKey: string | undefined) {
  return useInfiniteQuery({
    queryKey: ["automation", "runs", { ruleKey }],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/automation/runs", { params: { query: { ruleKey, before: pageParam, limit: 25 } }, signal })),
    getNextPageParam: (page) => page.nextBefore ?? undefined,
  });
}

export function useSaveAutomationRule() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ request, existing }: { request: AutomationRuleRequest; existing?: { etag: string | undefined } }) => {
      if (existing === undefined) return unwrap(await api.POST("/api/v1/automation/rules", { body: request }));
      const { key, ...update } = request;
      return unwrap(
        await api.PUT("/api/v1/automation/rules/{key}", { params: { path: { key }, header: { "If-Match": existing.etag } }, body: update }),
      );
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["automation"] }),
  });
}

export function useDeleteAutomationRule() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ key, etag }: { key: string; etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/automation/rules/{key}", { params: { path: { key }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["automation"] }),
  });
}

export function useTestAutomationRule() {
  return useMutation({
    mutationFn: async (request: Schemas["AutomationTestRequest"]) => unwrap(await api.POST("/api/v1/automation/rules/test", { body: request })),
  });
}

export type TimelineEntry = Schemas["TimelineEntryDto"];

export function useWorkItem(id: string) {
  return useQuery({
    queryKey: ["work-items", "item", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}", { params: { path: { id } }, signal })),
  });
}

export function useTimeline(id: string) {
  return useInfiniteQuery({
    queryKey: ["work-items", "timeline", id],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/work-items/{id}/timeline", { params: { path: { id }, query: { before: pageParam, limit: 50 } }, signal })),
    getNextPageParam: (page) => page.nextBefore ?? undefined,
  });
}

export function useAddNote(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (request: Schemas["AddNoteRequest"]) =>
      unwrap(await api.POST("/api/v1/work-items/{id}/notes", { params: { path: { id } }, body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["work-items", "timeline", id] }),
  });
}

export type AppNotification = Schemas["NotificationDto"];
export type NotificationKind = Schemas["NotificationKind"];

export function useNotifications() {
  return useInfiniteQuery({
    queryKey: ["notifications", "list"],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/me/notifications", { params: { query: { before: pageParam, limit: 30 } }, signal })),
    getNextPageParam: (page) => page.nextBefore ?? undefined,
  });
}

/** The unread count for the header, refreshed every minute while the app is open. */
export function useUnreadNotificationCount() {
  return useQuery({
    queryKey: ["notifications", "unread"],
    queryFn: async ({ signal }) =>
      unwrap(await api.GET("/api/v1/me/notifications", { params: { query: { unread: true, limit: 1 } }, signal })).unreadCount,
    refetchInterval: 60_000,
  });
}

export function useMarkNotificationRead() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => {
      const result = await api.POST("/api/v1/me/notifications/{id}/read", { params: { path: { id } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["notifications"] }),
  });
}

export function useMarkAllNotificationsRead() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async () => {
      const result = await api.POST("/api/v1/me/notifications/read-all");
      if (!result.response.ok) throw new ApiError(result.response.status, undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["notifications"] }),
  });
}

export function useNotificationPreferences() {
  return useQuery({
    queryKey: ["notifications", "preferences"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/me/notification-preferences", { signal })),
  });
}

export function useSaveNotificationPreferences() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (emailMuted: NotificationKind[]) =>
      unwrap(await api.PUT("/api/v1/me/notification-preferences", { body: { emailMuted } })),
    onSuccess: (data) => queryClient.setQueryData(["notifications", "preferences"], data),
  });
}
