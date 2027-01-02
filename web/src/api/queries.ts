import { useCallback } from "react";
import { chatInterval, mergeChat } from "@/chat/chatModel";
import { keepPreviousData, useInfiniteQuery, useMutation, useQueries, useQuery, useQueryClient, type UseQueryResult } from "@tanstack/react-query";
import { createBatchLoader } from "./batchLoader";
import { canonicalId } from "./canonicalId";
import { api, ApiError, unwrap, type Problem, type Schemas, type ResolvedType } from "./client";
import { localizeList, localizeType } from "@/configuration/translations";
import { t } from "@/i18n/i18n";
import { refusal } from "@/i18n/refusals/refusals";

export const queryKeys = {
  workItems: (filter: string | undefined, q: string | undefined, sort?: string) => ["work-items", { filter, q, sort }] as const,
  workItemGroups: (by: string, filter: string | undefined, q: string | undefined) => ["work-items", "groups", { by, filter, q }] as const,
  type: (key: string) => ["types", key] as const,
};

/** Work items visible to the caller, narrowed by a JSON Logic filter and/or full-text search. */
/** Pages of the work item list. `keepPrevious` leaves the old list up while a changed one loads, so the page doesn't jump. */
export function useWorkItems(filter: string | undefined, q?: string, options?: { enabled?: boolean; sort?: string; keepPrevious?: boolean }) {
  return useInfiniteQuery({
    enabled: options?.enabled ?? true,
    queryKey: queryKeys.workItems(filter, q, options?.sort),
    placeholderData: options?.keepPrevious ? keepPreviousData : undefined,
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/work-items", { params: { query: { cursor: pageParam, filter, q, sort: options?.sort, limit: 50 } }, signal })),
    getNextPageParam: (page) => page.nextCursor ?? undefined,
  });
}

export type WorkItemGroup = Schemas["WorkItemGroupDto"];

/** How many work items the same list would show under each value of a field. */
export function useWorkItemGroups(by: string, filter: string | undefined, q: string | undefined) {
  return useQuery({
    queryKey: queryKeys.workItemGroups(by, filter, q),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/groups", { params: { query: { by, filter, q } }, signal })),
  });
}

export function useType(key: string) {
  return useQuery({
    queryKey: queryKeys.type(key),
    queryFn: async ({ signal }) => localizeType(unwrap(await api.GET("/api/v1/types/{key}", { params: { path: { key } }, signal }))),
    enabled: key !== "",
    staleTime: 5 * 60_000,
  });
}

const loadedTypes = (results: UseQueryResult<ResolvedType>[]) => results.flatMap((r) => r.data ?? []);

/** Several types with their fields, for lists that show items of more than one; those still loading are left out. */
export function useTypesByKey(keys: readonly string[]) {
  return useQueries({
    queries: [...new Set(keys)].map((key) => ({
      queryKey: queryKeys.type(key),
      queryFn: async ({ signal }: { signal: AbortSignal }) => localizeType(unwrap(await api.GET("/api/v1/types/{key}", { params: { path: { key } }, signal }))),
      staleTime: 5 * 60_000,
    })),
    combine: loadedTypes,
  });
}

export type ListColumns = Schemas["MyListColumnsDto"];
export type ListKind = Schemas["ListKind"];

const listColumnsKey = ["list-columns"];

/** The columns the person chose for each list, and the default ones. */
export function useListColumns() {
  return useQuery({
    queryKey: listColumnsKey,
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/me/list-columns", { signal })),
    staleTime: 5 * 60_000,
  });
}

/** Shows the choice at once and saves it behind the scenes, one after the other so the last one wins. */
export function useChooseListColumns() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationKey: listColumnsKey,
    scope: { id: "list-columns" },
    mutationFn: async ({ list, columns }: { list: ListKind; columns: readonly string[] | null }) =>
      unwrap(await api.PUT("/api/v1/me/list-columns/{list}", { params: { path: { list } }, body: { columns: columns && [...columns] } })),
    onMutate: async ({ list, columns }) => {
      await queryClient.cancelQueries({ queryKey: listColumnsKey });
      // Without the saved ones there's nothing to change yet: made-up ones would hide the other list's columns and the defaults.
      queryClient.setQueryData<ListColumns>(listColumnsKey, (old) => old && { ...old, [list === "WorkItems" ? "workItems" : "configurationItems"]: columns });
    },
    // Only after the last of several quick changes, or the list would jump back to an earlier one.
    onSettled: () => (queryClient.isMutating({ mutationKey: listColumnsKey }) === 1 ? queryClient.invalidateQueries({ queryKey: listColumnsKey }) : undefined),
  });
}

/** Changes a list's columns for everyone who hasn't chosen their own. */
export function useChooseDefaultListColumns() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Columns saved for everyone." },
    mutationFn: async ({ list, columns }: { list: ListKind; columns: readonly string[] | null }) =>
      unwrap(await api.PUT("/api/v1/list-columns/{list}", { params: { path: { list } }, body: { columns: columns && [...columns] } })),
    onSuccess: (defaults) => {
      queryClient.setQueryData<ListColumns>(listColumnsKey, (old) => old && { ...old, defaults });
      return queryClient.invalidateQueries({ queryKey: listColumnsKey });
    },
  });
}

/**
 * Creates a work item. Each submission carries an Idempotency-Key, so a retry after a dropped
 * connection returns the original result instead of creating a duplicate.
 */
export function useCreateWorkItem() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Created." },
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

/** The caller's person record (id and groups). */
export function useMyPerson() {
  return useQuery({
    queryKey: ["people", "me"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/people/me", { signal })),
    staleTime: 5 * 60_000,
  });
}

/** Every type, as summaries. */
export function useTypes() {
  return useQuery({
    queryKey: ["types"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/types", { signal })),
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

/** The automation run log, newest first, of one rule or one ticket if given (needs automation.manage). */
export function useAutomationRuns({ ruleKey, workItemId }: { ruleKey?: string; workItemId?: string }) {
  return useInfiniteQuery({
    queryKey: ["automation", "runs", { ruleKey, workItemId }],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/automation/runs", { params: { query: { ruleKey, workItemId, before: pageParam, limit: 25 } }, signal })),
    getNextPageParam: (page) => page.nextBefore ?? undefined,
  });
}

/** A ticket's ids in other systems, by the integration that linked them. */
export function useExternalRefs(workItemId: string) {
  return useQuery({
    queryKey: ["work-items", workItemId, "external-refs"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/external-refs", { params: { path: { id: workItemId } }, signal })),
  });
}

/** Webhooks whose owners let automation call them (no URLs or secrets). */
export function useAutomationWebhookTargets() {
  return useQuery({
    queryKey: ["automation", "webhook-targets"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/automation/webhook-targets", { signal })),
    staleTime: 60_000,
  });
}

export function useSaveAutomationRule() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Rule saved." },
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
    meta: { success: "Rule deleted." },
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

/** A work item with its ETag, which an update must send back as If-Match. */
export function useWorkItem(id: string) {
  return useQuery({
    queryKey: ["work-items", "item", id],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/work-items/{id}", { params: { path: { id } }, signal });
      return { item: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

/** What the caller may do with one item, within their permissions' scopes; for showing controls only. */
export function useWorkItemCapabilities(id: string) {
  return useQuery({
    queryKey: ["work-items", "capabilities", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/capabilities", { params: { path: { id } }, signal })),
  });
}

/** Changes a work item with a JSON Merge Patch. A stale ETag fails with 412, so nobody overwrites a newer change. */
export function useUpdateWorkItem(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Changes saved." },
    mutationFn: async ({ etag, patch }: { etag: string | undefined; patch: Record<string, unknown> }) =>
      unwrap(
        await api.PATCH("/api/v1/work-items/{id}", {
          params: { path: { id }, header: { "If-Match": etag } },
          body: patch,
          headers: { "Content-Type": "application/merge-patch+json" },
        }),
      ),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["work-items"] }),
    // After a conflict, reload the item so the next attempt starts from its current version.
    onError: (error) => {
      if (error instanceof ApiError && error.status === 412) void queryClient.invalidateQueries({ queryKey: ["work-items", "item", id] });
    },
  });
}

export type WorkItemRelation = Schemas["WorkItemRelationDto"];
export type WorkItemRelationKind = Schemas["WorkItemRelationKind"];

/** Work items related to this one that the caller can read. */
export function useWorkItemRelations(id: string) {
  return useQuery({
    queryKey: ["work-items", "relations", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/relations", { params: { path: { id } }, signal })),
  });
}

/** Adds (`targetId` + `kind`) or removes (`relationId`) a relation of the item. */
export function useChangeWorkItemRelation(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Related items updated." },
    mutationFn: async (change: { kind: WorkItemRelationKind; targetId: string } | { relationId: string }) => {
      if ("relationId" in change) {
        const result = await api.DELETE("/api/v1/work-items/{id}/relations/{relationId}", { params: { path: { id, relationId: change.relationId } } });
        if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
        return null;
      }
      return unwrap(await api.POST("/api/v1/work-items/{id}/relations", { params: { path: { id } }, body: change }));
    },
    // Both ends list the relation.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["work-items", "relations"] }),
  });
}

export type Escalation = Schemas["EscalationDto"];

/** Where work items can be sent, such as Jira projects. Empty until a connector offers some. */
export function useEscalationDestinations({ enabled }: { enabled: boolean }) {
  return useQuery({
    queryKey: ["escalation-destinations"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/escalation-destinations", { signal })),
    enabled,
  });
}

/** Where this item was sent, newest first. Checks for news while one is waiting to be delivered. */
export function useEscalations(id: string) {
  return useQuery({
    queryKey: ["work-items", "escalations", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/escalations", { params: { path: { id } }, signal })),
    refetchInterval: (query) => (query.state.data?.some((e) => e.status === "Pending") ? 15_000 : false),
  });
}

export function useEscalate(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Escalated." },
    mutationFn: async (request: { destinationId: string; title: string; description: string }) =>
      unwrap(await api.POST("/api/v1/work-items/{id}/escalations", { params: { path: { id } }, body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["work-items", "escalations", id] }),
  });
}

/** Withdraws an escalation that's still waiting. */
export function useCancelEscalation(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Escalation canceled." },
    mutationFn: async (escalationId: string) =>
      unwrap(await api.POST("/api/v1/work-items/{id}/escalations/{escalationId}/cancel", { params: { path: { id, escalationId } } })),
    // Also after a refusal: it was probably delivered just now.
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["work-items", "escalations", id] }),
  });
}

export type Approval = Schemas["ApprovalDto"];
export type ApprovalStage = Schemas["ApprovalStageDto"];
export type ApprovalVerdict = Schemas["ApprovalVerdict"];
export type PendingApproval = Schemas["PendingApprovalDto"];

/** Approvals of a work item, newest first. Approvers without read access get the ones they're named on. */
export function useWorkItemApprovals(id: string) {
  return useQuery({
    queryKey: ["approvals", "item", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/approvals", { params: { path: { id } }, signal })),
  });
}

/** Approvals waiting for the caller's decision. Anyone may be asked: managers approve without a role. */
export function useMyApprovals() {
  return useQuery({
    queryKey: ["approvals", "mine"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/approvals/mine", { signal })),
  });
}

export type ApprovalChange =
  | { action: "request" }
  | { action: "cancel"; approvalId: string }
  | { action: "decide"; approvalId: string; verdict: ApprovalVerdict; comment: string | null };

/** Requests, withdraws or decides an approval of a work item. */
export function useChangeApproval(workItemId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Approval updated." },
    mutationFn: async (change: ApprovalChange) => {
      const path = { id: workItemId };
      switch (change.action) {
        case "request":
          return unwrap(await api.POST("/api/v1/work-items/{id}/approvals", { params: { path }, body: {} }));
        case "cancel":
          return unwrap(await api.POST("/api/v1/work-items/{id}/approvals/{approvalId}/cancel", { params: { path: { ...path, approvalId: change.approvalId } } }));
        case "decide":
          return unwrap(
            await api.POST("/api/v1/work-items/{id}/approvals/{approvalId}/decisions", {
              params: { path: { ...path, approvalId: change.approvalId } },
              body: { verdict: change.verdict, comment: change.comment },
            }),
          );
      }
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ["approvals"] });
      // An approval decides whether the change may start; refresh it and its timeline.
      void queryClient.invalidateQueries({ queryKey: ["work-items"] });
    },
  });
}

export type ApprovalPolicy = Schemas["ApprovalPolicyDto"];
export type ApprovalPolicyStage = Schemas["ApprovalStage"];
export type ApproverSource = Schemas["ApproverSource"];
export type ApprovalPolicyRequest = Schemas["CreateApprovalPolicyRequest"];

/** Approval policies (needs approvals.manage). */
export function useApprovalPolicies() {
  return useQuery({
    queryKey: ["approval-policies"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/approval-policies", { signal })),
  });
}

/** A policy with the ETag to send back as If-Match when saving or deleting it. */
export function useApprovalPolicy(key: string) {
  return useQuery({
    queryKey: ["approval-policies", key],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/approval-policies/{key}", { params: { path: { key } }, signal });
      return { policy: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useSaveApprovalPolicy() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Policy saved." },
    mutationFn: async ({ request, existing }: { request: ApprovalPolicyRequest; existing?: { etag: string | undefined } }) => {
      if (existing === undefined) return unwrap(await api.POST("/api/v1/approval-policies", { body: request }));
      const { key, name, description, changeType, isActive, stages } = request;
      return unwrap(
        await api.PUT("/api/v1/approval-policies/{key}", {
          params: { path: { key }, header: { "If-Match": existing.etag } },
          body: { name, description, changeType, isActive, stages },
        }),
      );
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["approval-policies"] }),
  });
}

export function useDeleteApprovalPolicy() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Policy deleted." },
    mutationFn: async ({ key, etag }: { key: string; etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/approval-policies/{key}", { params: { path: { key }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["approval-policies"] }),
  });
}

export type WorkItemCommand = Schemas["WorkItemCommandDto"];
export type WorkItemCommandRequest = Schemas["CreateWorkItemCommandRequest"];
export type NoteVisibility = Schemas["NoteVisibility"];

/** The active commands for items of a type (needs workitems.update). */
export function useWorkItemCommandsForType(typeKey: string, options?: { enabled?: boolean }) {
  return useQuery({
    enabled: (options?.enabled ?? true) && typeKey !== "",
    queryKey: ["commands", "type", typeKey],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/types/{typeKey}/commands", { params: { path: { typeKey } }, signal })),
    staleTime: 60_000,
  });
}

/** Every active command the caller's roles include, of any type (needs workitems.update). */
export function useMyWorkItemCommands(options?: { enabled?: boolean }) {
  return useQuery({
    enabled: options?.enabled ?? true,
    queryKey: ["commands", "mine"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/me/commands", { signal })),
    staleTime: 60_000,
  });
}

/** The roles a command can be limited to, by name (needs metadata.manage). */
export function useWorkItemCommandRoles() {
  return useQuery({
    queryKey: ["command-roles"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/command-roles", { signal })),
  });
}

/** Runs a command on one item; its note, if any, is saved with the edit. */
export function useRunWorkItemCommand(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Command applied." },
    mutationFn: async ({ key, etag, note }: { key: string; etag: string | undefined; note: string | null }) =>
      unwrap(await api.POST("/api/v1/work-items/{id}/commands/{key}", { params: { path: { id, key }, header: { "If-Match": etag } }, body: { note } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["work-items"] }),
    // After a conflict, reload the item so the next attempt starts from its current version.
    onError: (error) => {
      if (error instanceof ApiError && error.status === 412) void queryClient.invalidateQueries({ queryKey: ["work-items", "item", id] });
    },
  });
}

/** Which of the chosen items a command can be run on; changes nothing. */
export function usePreviewWorkItemCommand() {
  return useMutation({
    mutationFn: async ({ key, request }: { key: string; request: Schemas["PreviewWorkItemCommandRequest"] }) =>
      unwrap(await api.POST("/api/v1/commands/{key}/preview", { params: { path: { key } }, body: request })),
  });
}

export function useRunWorkItemCommandOnMany() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ key, request }: { key: string; request: Schemas["RunWorkItemCommandOnManyRequest"] }) =>
      unwrap(await api.POST("/api/v1/commands/{key}/run", { params: { path: { key } }, body: request })),
    // Also after a failure: some items may have changed before it.
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["work-items"] }),
  });
}

/** Which of the chosen items a bulk update can change; changes nothing. */
export function usePreviewWorkItemBulkUpdate() {
  return useMutation({
    mutationFn: async (body: Schemas["PreviewWorkItemBulkUpdateRequest"]) => unwrap(await api.POST("/api/v1/work-items/bulk-update/preview", { body })),
  });
}

/** Sets the same fields on many work items (needs workitems.update). */
export function useBulkUpdateWorkItems() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (body: Schemas["WorkItemBulkUpdateRequest"]) => unwrap(await api.POST("/api/v1/work-items/bulk-update", { body })),
    // Also after a failure: some items may have changed before it.
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["work-items"] }),
  });
}

/** The bulk updates and commands that can be undone, newest first (needs workitems.bulk_update). */
export function useWorkItemBulkRuns({ enabled = true }: { enabled?: boolean } = {}) {
  return useQuery({
    queryKey: ["work-items", "bulk-runs"],
    enabled,
    queryFn: async () => unwrap(await api.GET("/api/v1/work-items/bulk-runs")),
  });
}

/** Puts back what a bulk update or command changed (needs workitems.bulk_update). */
export function useUndoWorkItemBulkRun() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (runId: string) => unwrap(await api.POST("/api/v1/work-items/bulk-runs/{runId}/undo", { params: { path: { runId } } })),
    // Also after a failure: some items may have changed before it.
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["work-items"] }),
  });
}

/** Every command, for configuring them (needs metadata.manage). */
export function useWorkItemCommands() {
  return useQuery({
    queryKey: ["commands", "all"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/commands", { signal })),
  });
}

export function useWorkItemCommand(key: string) {
  return useQuery({
    queryKey: ["commands", "one", key],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/commands/{key}", { params: { path: { key } }, signal });
      return { action: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useSaveWorkItemCommand() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Command saved." },
    mutationFn: async ({ request, existing }: { request: WorkItemCommandRequest; existing?: { etag: string | undefined } }) => {
      if (existing === undefined) return unwrap(await api.POST("/api/v1/commands", { body: request }));
      const { key, typeKey, name, patch, order, isActive, noteTemplate, noteVisibility, roles } = request;
      return unwrap(
        await api.PUT("/api/v1/commands/{key}", {
          params: { path: { key }, header: { "If-Match": existing.etag } },
          body: { typeKey, name, patch, order, isActive, noteTemplate, noteVisibility, roles },
        }),
      );
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["commands"] }),
  });
}

export function useDeleteWorkItemCommand() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Command deleted." },
    mutationFn: async ({ key, etag }: { key: string; etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/commands/{key}", { params: { path: { key }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["commands"] }),
  });
}

export type WorkItemReport = Schemas["WorkItemReport"];

/** Dashboard counts over the items within the caller's reports.read scope. */
export function useWorkItemReport(coreType: string, days: number, options?: { enabled?: boolean }) {
  return useQuery({
    enabled: options?.enabled ?? true,
    queryKey: ["reports", "work-items", { coreType, days }],
    queryFn: async ({ signal }) =>
      unwrap(await api.GET("/api/v1/reports/work-items", { params: { query: { coreType: coreType || undefined, days } }, signal })),
    staleTime: 60_000,
  });
}

/** Fewer than the server's limit of 100, to keep the address short. */
const loadPersonName = createBatchLoader(50, async (ids: readonly string[]) => {
  const people = unwrap(await api.GET("/api/v1/people/names", { params: { query: { id: [...ids] } } }));
  // Null rather than undefined, which a query can't hold.
  return new Map<string, string | null>(people.map((p) => [p.id, p.displayName]));
});

/** One person (needs people.read). */
export function usePerson(id: string | null, options?: { enabled?: boolean }) {
  return useQuery({
    queryKey: ["people", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/people/{id}", { params: { path: { id: id ?? "" } }, signal })),
    enabled: id !== null && (options?.enabled ?? true),
    staleTime: 5 * 60_000,
  });
}

/**
 * A person's name, or undefined while it loads and when it can't be read (that needs people.read). Names asked for at the same time,
 * by the cells of a list say, share requests.
 */
export function usePersonName(personId: string) {
  // Names come back under the server's spelling of the id, which needn't be how the field has it.
  const id = canonicalId(personId);
  return useQuery({ queryKey: ["people", "name", id], queryFn: () => loadPersonName(id), staleTime: 5 * 60_000 }).data;
}

/** All groups (needs people.read). */
export function useGroups(options?: { enabled?: boolean }) {
  return useQuery({
    queryKey: ["groups"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/groups", { signal })),
    enabled: options?.enabled ?? true,
    staleTime: 5 * 60_000,
  });
}

/** A group with its members (needs people.read). */
export function useGroup(id: string | null) {
  return useQuery({
    queryKey: ["groups", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/groups/{id}", { params: { path: { id: id ?? "" } }, signal })),
    enabled: id !== null,
    staleTime: 60_000,
  });
}

/** People matching a name or email (needs people.read). */
export function usePeopleSearch(search: string) {
  return useQuery({
    queryKey: ["people", "search", search],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/people", { params: { query: { search, limit: 10 } }, signal })),
    enabled: search !== "",
  });
}

export type TimelineFilter = Schemas["TimelineFilter"];

export function useTimeline(id: string, show: TimelineFilter = "All") {
  return useInfiniteQuery({
    queryKey: ["work-items", "timeline", id, show],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/work-items/{id}/timeline", { params: { path: { id }, query: { before: pageParam, limit: 50, show } }, signal })),
    getNextPageParam: (page) => page.nextBefore ?? undefined,
  });
}

export function useAddNote(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Added to the timeline." },
    mutationFn: async (request: Schemas["AddNoteRequest"]) =>
      unwrap(await api.POST("/api/v1/work-items/{id}/notes", { params: { path: { id } }, body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["work-items", "timeline", id] }),
  });
}

export type WorkItemAttachment = Schemas["AttachmentDto"];

export function useWorkItemAttachments(id: string) {
  return useQuery({
    queryKey: ["work-items", "attachments", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/attachments", { params: { path: { id } }, signal })),
  });
}

/** Adds files one after the other. The first that's refused stops the rest; those before it are kept. */
export function useAddWorkItemAttachments(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Files added." },
    mutationFn: async ({ files, visibility }: { files: File[]; visibility: Schemas["NoteVisibility"] }) => {
      for (const file of files) {
        const result = await api.POST("/api/v1/work-items/{id}/attachments", {
          params: { path: { id }, query: { fileName: file.name, visibility } },
          // The document describes the raw request body as text; the file is sent as it is.
          body: file as unknown as string,
          bodySerializer: (body: unknown) => body as BodyInit,
          headers: { "Content-Type": "application/octet-stream" },
        });
        if (!result.response.ok) {
          const problem = result.error as Problem | undefined;
          const reason = Object.values(problem?.errors ?? {})[0]?.[0] ?? problem?.detail ?? problem?.title;
          throw new ApiError(result.response.status, { ...problem, detail: `${file.name}: ${reason === undefined ? t("couldn't be added.") : refusal(reason)}` });
        }
      }
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["work-items", "attachments", id] }),
  });
}

export function useRemoveWorkItemAttachment(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "File removed." },
    mutationFn: async (attachmentId: string) => {
      const result = await api.DELETE("/api/v1/work-items/{id}/attachments/{attachmentId}", { params: { path: { id, attachmentId } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["work-items", "attachments", id] }),
  });
}

/** Fetched rather than linked to, as a plain link wouldn't carry the access token. */
export async function downloadWorkItemAttachment(id: string, attachmentId: string): Promise<Blob> {
  const result = await api.GET("/api/v1/work-items/{id}/attachments/{attachmentId}", { params: { path: { id, attachmentId } }, parseAs: "blob" });
  return unwrap(result as { data?: Blob; error?: unknown; response: Response });
}

export function useWorkItemWatchers(id: string) {
  return useQuery({
    queryKey: ["work-items", "watchers", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/watchers", { params: { path: { id } }, signal })),
  });
}

/** Starts or stops following a work item: yourself or, with a person's id, someone else. */
export function useChangeWatcher(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ watch, personId }: { watch: boolean; personId?: string }) => {
      if (personId === undefined) {
        const own = { params: { path: { id } } };
        return unwrap(await (watch ? api.PUT("/api/v1/work-items/{id}/watching", own) : api.DELETE("/api/v1/work-items/{id}/watching", own)));
      }
      const other = { params: { path: { id, personId } } };
      return unwrap(await (watch ? api.PUT("/api/v1/work-items/{id}/watchers/{personId}", other) : api.DELETE("/api/v1/work-items/{id}/watchers/{personId}", other)));
    },
    onSuccess: (watchers) => queryClient.setQueryData(["work-items", "watchers", id], watchers),
  });
}

export type WorkItemTime = Schemas["WorkItemTimeDto"];
export type LogTimeRequest = Schemas["LogTimeRequest"];

export function useWorkItemTime(id: string) {
  return useQuery({
    queryKey: ["work-items", "time", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/time", { params: { path: { id } }, signal })),
  });
}

/** Adds time you spent on a work item, or removes an entry of yours. */
export function useChangeWorkItemTime(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (change: { log: LogTimeRequest } | { remove: string }) =>
      "log" in change
        ? unwrap(await api.POST("/api/v1/work-items/{id}/time", { params: { path: { id } }, body: change.log }))
        : unwrap(await api.DELETE("/api/v1/work-items/{id}/time/{entryId}", { params: { path: { id, entryId: change.remove } } })),
    onSuccess: (time) => queryClient.setQueryData(["work-items", "time", id], time),
  });
}

export type WorkItemSurvey = Schemas["SurveyDto"];

export function useWorkItemSurvey(id: string) {
  return useQuery({
    queryKey: ["work-items", "survey", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/survey", { params: { path: { id } }, signal })),
  });
}

export function useAnswerSurvey(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Thanks for your feedback." },
    mutationFn: async (body: Schemas["AnswerSurveyRequest"]) => unwrap(await api.PUT("/api/v1/work-items/{id}/survey", { params: { path: { id } }, body })),
    onSuccess: (survey) => queryClient.setQueryData(["work-items", "survey", id], survey),
  });
}

export type SurveyResult = Schemas["SurveyResultDto"];

/** The newest ratings requesters gave, on items the caller may report on and read internal notes of. */
export function useSurveyResults(coreType: string, days: number, maxScore?: number) {
  return useQuery({
    queryKey: ["reports", "satisfaction", { coreType, days, maxScore }],
    queryFn: async ({ signal }) =>
      unwrap(await api.GET("/api/v1/reports/satisfaction", { params: { query: { coreType: coreType || undefined, days, maxScore } }, signal })),
    staleTime: 60_000,
  });
}

export type AssignmentMode = Schemas["AssignmentMode"];
export type TeamMember = Schemas["TeamMemberDto"];

export function useAutomaticAssignment() {
  return useQuery({
    queryKey: ["automatic-assignment", "teams"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/automatic-assignment", { signal })),
  });
}

export function useSetAutomaticAssignment() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Automatic assignment saved." },
    mutationFn: async ({ groupId, mode }: { groupId: string; mode: AssignmentMode }) =>
      unwrap(await api.PUT("/api/v1/automatic-assignment/{groupId}", { params: { path: { groupId } }, body: { mode } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["automatic-assignment"] }),
  });
}

export function useAssignmentMembers(groupId: string) {
  return useQuery({
    queryKey: ["automatic-assignment", "members", groupId],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/automatic-assignment/{groupId}/members", { params: { path: { groupId } }, signal })),
  });
}

/** Pauses or resumes automatic assignment for someone; pausing lasts until it's resumed. */
export function usePauseAssignment() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ personId, pause }: { personId: string; pause: boolean }) => {
      const params = { path: { personId } };
      return unwrap(
        pause ? await api.PUT("/api/v1/automatic-assignment/pauses/{personId}", { params, body: {} }) : await api.DELETE("/api/v1/automatic-assignment/pauses/{personId}", { params }),
      );
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["automatic-assignment"] }),
  });
}

export function useMyAssignmentPause() {
  return useQuery({
    queryKey: ["automatic-assignment", "mine"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/me/assignment-pause", { signal })),
  });
}

/** Undefined ends the pause; null pauses until it's ended. */
export function useChangeMyAssignmentPause() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (until: string | null | undefined) =>
      unwrap(until === undefined ? await api.DELETE("/api/v1/me/assignment-pause") : await api.PUT("/api/v1/me/assignment-pause", { body: { until } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["automatic-assignment"] }),
  });
}

export type RecurringTicket = Schemas["RecurringTicketDto"];
export type Recurrence = Schemas["RecurrenceDto"];
export type SaveRecurringTicketRequest = Schemas["SaveRecurringTicketRequest"];

export function useRecurringTickets() {
  return useQuery({
    queryKey: ["recurring-tickets", "all"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/recurring-tickets", { signal })),
  });
}

export function useRecurringTicket(id: string) {
  return useQuery({
    queryKey: ["recurring-tickets", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/recurring-tickets/{id}", { params: { path: { id } }, signal })),
  });
}

export function useSaveRecurringTicket() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Recurring ticket saved." },
    mutationFn: async ({ request, existing }: { request: SaveRecurringTicketRequest; existing?: { id: string; etag: string } }) =>
      existing
        ? unwrap(await api.PUT("/api/v1/recurring-tickets/{id}", { params: { path: { id: existing.id }, header: { "If-Match": existing.etag } }, body: request }))
        : unwrap(await api.POST("/api/v1/recurring-tickets", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["recurring-tickets"] }),
  });
}

export function useDeleteRecurringTicket() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Recurring ticket deleted." },
    mutationFn: async ({ id, etag }: { id: string; etag: string }) => {
      const result = await api.DELETE("/api/v1/recurring-tickets/{id}", { params: { path: { id }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["recurring-tickets", "all"] }),
  });
}

export type SavedReport = Schemas["SavedReportDto"];
export type ReportDefinition = Schemas["ReportDefinition"];
export type ReportFigures = Schemas["ReportFigures"];
export type ReportSharing = Schemas["ReportSharingDto"];
export type SavedDashboard = Schemas["DashboardDto"];

/** Your saved reports and those shared with you (needs reports.read). */
export function useSavedReports() {
  return useQuery({
    queryKey: ["saved-reports", "all"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/saved-reports", { signal })),
  });
}

export function useSavedReport(id: string) {
  return useQuery({
    queryKey: ["saved-reports", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/saved-reports/{id}", { params: { path: { id } }, signal })),
  });
}

/** What a saved report shows you now. */
export function useReportFigures(id: string) {
  return useQuery({
    queryKey: ["saved-reports", id, "figures"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/saved-reports/{id}/figures", { params: { path: { id } }, signal })),
  });
}

/** What a report would show, before it's saved. */
export function useReportPreview(definition: ReportDefinition | undefined) {
  return useQuery({
    queryKey: ["report-preview", definition],
    enabled: definition !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.POST("/api/v1/saved-reports/preview", { body: definition as ReportDefinition, signal })),
  });
}

export function useSaveReport() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Report saved." },
    mutationFn: async ({ request, existing }: { request: Schemas["SaveReportRequest"]; existing?: { id: string; version: string } }) =>
      existing
        ? unwrap(await api.PUT("/api/v1/saved-reports/{id}", { params: { path: { id: existing.id }, header: { "If-Match": existing.version } }, body: request }))
        : unwrap(await api.POST("/api/v1/saved-reports", { body: request })),
    // Dashboards carry the reports they show.
    onSuccess: () => Promise.all(["saved-reports", "dashboards"].map((key) => queryClient.invalidateQueries({ queryKey: [key] }))),
  });
}

export function useDeleteReport() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Report deleted." },
    mutationFn: async ({ id, version }: { id: string; version: string }) => {
      const result = await api.DELETE("/api/v1/saved-reports/{id}", { params: { path: { id }, header: { "If-Match": version } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => Promise.all([["saved-reports", "all"], ["dashboards"]].map((queryKey) => queryClient.invalidateQueries({ queryKey }))),
  });
}

/** The roles a report or dashboard can be shared with (needs reports.share). */
export function useReportRoles({ enabled }: { enabled: boolean }) {
  return useQuery({
    queryKey: ["report-roles"],
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/report-roles", { signal })),
  });
}

export type ReportFile = Schemas["ReportFile"];
export type ReportExportLevel = Schemas["ReportExportLevel"];
export type ReportImportSharing = Schemas["ReportImportSharing"];
export type ReportImportItem = Schemas["ReportImportItem"];
export type ReportImportResult = Schemas["ReportImportResult"];

/** The reports and dashboards shared at least this widely, as a file to import elsewhere (needs reports.read). */
export async function exportReports(level: ReportExportLevel): Promise<ReportFile> {
  return unwrap(await api.GET("/api/v1/saved-reports/export", { params: { query: { level } } }));
}

/** Adds a file's reports and dashboards as your own, or with dryRun only reports what would happen. A refused file (422) resolves with its report. */
export function useImportReports() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ file, dryRun, sharing }: { file: ReportFile; dryRun: boolean; sharing: ReportImportSharing }) => {
      const result = await api.POST("/api/v1/saved-reports/import", { params: { query: { dryRun, sharing } }, body: file });
      if (result.response.status === 422 && result.error) return result.error as ReportImportResult;
      return unwrap(result);
    },
    onSuccess: (result) => (result.applied ? Promise.all(["saved-reports", "dashboards"].map((key) => queryClient.invalidateQueries({ queryKey: [key] }))) : undefined),
  });
}

/** Your dashboards and those shared with you (needs reports.read). */
export function useSavedDashboards() {
  return useQuery({
    queryKey: ["dashboards", "all"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/dashboards", { signal })),
  });
}

export function useSavedDashboard(id: string) {
  return useQuery({
    queryKey: ["dashboards", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/dashboards/{id}", { params: { path: { id } }, signal })),
  });
}

export function useSaveDashboard() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Dashboard saved." },
    mutationFn: async ({ request, existing }: { request: Schemas["SaveDashboardRequest"]; existing?: { id: string; version: string } }) =>
      existing
        ? unwrap(await api.PUT("/api/v1/dashboards/{id}", { params: { path: { id: existing.id }, header: { "If-Match": existing.version } }, body: request }))
        : unwrap(await api.POST("/api/v1/dashboards", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["dashboards"] }),
  });
}

export function useDeleteDashboard() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Dashboard deleted." },
    mutationFn: async ({ id, version }: { id: string; version: string }) => {
      const result = await api.DELETE("/api/v1/dashboards/{id}", { params: { path: { id }, header: { "If-Match": version } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["dashboards", "all"] }),
  });
}

export type HomePage = Schemas["HomePageDto"];

/** The dashboard you chose to open Noetrum with (needs reports.read). */
export function useHomePage({ enabled = true }: { enabled?: boolean } = {}) {
  return useQuery({
    queryKey: ["home-page"],
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/me/home-page", { signal })),
  });
}

export function useSetHomePage() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Home page changed." },
    mutationFn: async (home: HomePage) => unwrap(await api.PUT("/api/v1/me/home-page", { body: home })),
    onSuccess: (data) => queryClient.setQueryData(["home-page"], data),
  });
}

export type Announcement = Schemas["AnnouncementDto"];
export type ManagedAnnouncement = Schemas["ManagedAnnouncementDto"];
export type SaveAnnouncementRequest = Schemas["SaveAnnouncementRequest"];

/** What to show above every page. Checked again now and then, so an outage reaches people who leave the app open. */
export function useCurrentAnnouncements() {
  return useQuery({
    queryKey: ["announcements", "current"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/announcements/current", { signal })),
    refetchInterval: 2 * 60_000,
  });
}

export function useAnnouncements() {
  return useQuery({
    queryKey: ["announcements", "all"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/announcements", { signal })),
  });
}

export function useSaveAnnouncement() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Announcement saved." },
    mutationFn: async ({ request, existing }: { request: SaveAnnouncementRequest; existing?: { id: string; etag: string } }) =>
      existing
        ? unwrap(await api.PUT("/api/v1/announcements/{id}", { params: { path: { id: existing.id }, header: { "If-Match": existing.etag } }, body: request }))
        : unwrap(await api.POST("/api/v1/announcements", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["announcements"] }),
  });
}

export function useDeleteAnnouncement() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Announcement deleted." },
    mutationFn: async ({ id, etag }: { id: string; etag: string }) => {
      const result = await api.DELETE("/api/v1/announcements/{id}", { params: { path: { id }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["announcements"] }),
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
    meta: { success: "Preferences saved." },
    mutationFn: async (emailMuted: NotificationKind[]) =>
      unwrap(await api.PUT("/api/v1/me/notification-preferences", { body: { emailMuted } })),
    onSuccess: (data) => queryClient.setQueryData(["notifications", "preferences"], data),
  });
}

/** The language notifications and emails are written in. */
export function useSetNotificationLanguage() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (language: string) => unwrap(await api.PUT("/api/v1/me/notification-language", { body: { language } })),
    onSuccess: (data) => queryClient.setQueryData(["notifications", "preferences"], data),
  });
}

export type WorkItemSla = Schemas["WorkItemSlaDto"];
export type SlaTimer = Schemas["SlaTimerDto"];
export type SlaCalendar = Schemas["SlaCalendarDto"];
export type SlaCalendarRequest = Schemas["CreateSlaCalendarRequest"];
export type SlaPolicy = Schemas["SlaPolicyDto"];
export type SlaPolicyRequest = Schemas["CreateSlaPolicyRequest"];

/** The item's SLA timers, refreshed every minute so elapsed and remaining time stay current. */
export function useWorkItemSla(id: string, options?: { enabled?: boolean }) {
  return useQuery({
    enabled: options?.enabled ?? true,
    queryKey: ["work-items", "sla", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/sla", { params: { path: { id } }, signal })),
    refetchInterval: 60_000,
  });
}

/** The most items one request takes; the server refuses more. */
const slaBatch = 100;

export interface ListedSlas {
  /** By work item id. An item missing here has no SLA, unless some are still loading or failed to load. */
  byItem: ReadonlyMap<string, WorkItemSla>;
  isPending: boolean;
  isError: boolean;
}

/** The SLA timers of the listed items, refreshed every minute like a single item's. */
export function useWorkItemSlas(ids: readonly string[]): ListedSlas {
  const batches = Array.from({ length: Math.ceil(ids.length / slaBatch) }, (_, i) => ids.slice(i * slaBatch, (i + 1) * slaBatch));
  return useQueries({
    queries: batches.map((batch) => ({
      queryKey: ["work-items", "sla", "list", batch],
      queryFn: async ({ signal }: { signal: AbortSignal }) => unwrap(await api.GET("/api/v1/work-items/sla", { params: { query: { id: [...batch] } }, signal })),
      refetchInterval: 60_000,
      placeholderData: keepPreviousData,
    })),
    combine: slaByItem,
  });
}

/** Declared once, so the result is only worked out again when the answers change. */
function slaByItem(results: UseQueryResult<WorkItemSla[]>[]): ListedSlas {
  return {
    byItem: new Map(results.flatMap((r) => r.data ?? []).map((sla) => [sla.workItemId, sla])),
    isPending: results.some((r) => r.isPending || r.isPlaceholderData),
    isError: results.some((r) => r.isError),
  };
}

export function useSlaCalendars() {
  return useQuery({
    queryKey: ["sla", "calendars"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/sla/calendars", { signal })),
  });
}

/** A calendar with the ETag to send back as If-Match when saving or deleting it. */
export function useSlaCalendar(key: string) {
  return useQuery({
    queryKey: ["sla", "calendars", key],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/sla/calendars/{key}", { params: { path: { key } }, signal });
      return { calendar: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useSaveSlaCalendar() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Calendar saved." },
    mutationFn: async ({ request, existing }: { request: SlaCalendarRequest; existing?: { etag: string | undefined } }) => {
      if (existing === undefined) return unwrap(await api.POST("/api/v1/sla/calendars", { body: request }));
      const { key, ...update } = request;
      return unwrap(await api.PUT("/api/v1/sla/calendars/{key}", { params: { path: { key }, header: { "If-Match": existing.etag } }, body: update }));
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["sla"] }),
  });
}

export function useDeleteSlaCalendar() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Calendar deleted." },
    mutationFn: async ({ key, etag }: { key: string; etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/sla/calendars/{key}", { params: { path: { key }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["sla"] }),
  });
}

export function useSlaPolicies() {
  return useQuery({
    queryKey: ["sla", "policies"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/sla/policies", { signal })),
  });
}

/** A policy with the ETag to send back as If-Match when saving or deleting it. */
export function useSlaPolicy(key: string) {
  return useQuery({
    queryKey: ["sla", "policies", key],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/sla/policies/{key}", { params: { path: { key } }, signal });
      return { policy: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useSaveSlaPolicy() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Policy saved." },
    mutationFn: async ({ request, existing }: { request: SlaPolicyRequest; existing?: { etag: string | undefined } }) => {
      if (existing === undefined) return unwrap(await api.POST("/api/v1/sla/policies", { body: request }));
      const { key, ...update } = request;
      return unwrap(await api.PUT("/api/v1/sla/policies/{key}", { params: { path: { key }, header: { "If-Match": existing.etag } }, body: update }));
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["sla"] }),
  });
}

export function useDeleteSlaPolicy() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Policy deleted." },
    mutationFn: async ({ key, etag }: { key: string; etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/sla/policies/{key}", { params: { path: { key }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["sla"] }),
  });
}

export type SystemSetting = Schemas["SystemSettingDto"];

/** Settings that can be changed while the app runs, each with the ETag to send back when changing it (needs system.manage). */
export function useSystemSettings() {
  return useQuery({
    queryKey: ["settings"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/settings", { signal })),
  });
}

export function useSaveSystemSetting() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Setting saved." },
    mutationFn: async ({ key, etag, value }: { key: string; etag: string; value: number }) =>
      unwrap(await api.PUT("/api/v1/settings/{key}", { params: { path: { key }, header: { "If-Match": etag } }, body: { value } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["settings"] }),
  });
}

/** Removes the saved value, so the default applies again. */
export function useResetSystemSetting() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Setting reset to its default." },
    mutationFn: async ({ key, etag }: { key: string; etag: string }) =>
      unwrap(await api.DELETE("/api/v1/settings/{key}", { params: { path: { key }, header: { "If-Match": etag } } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["settings"] }),
  });
}

export type Article = Schemas["ArticleDto"];
export type ArticleSummary = Schemas["ArticleSummaryDto"];
export type ArticleRequest = Schemas["CreateArticleRequest"];
export type ArticleStatus = Article["status"];

/** Articles the caller may read: newest first, or the best matches for `q` (searches aren't paged). */
export function useArticles(q: string | undefined, status?: ArticleStatus, options?: { enabled?: boolean; category?: string }) {
  const category = options?.category || undefined;
  return useInfiniteQuery({
    enabled: options?.enabled ?? true,
    queryKey: ["knowledge", "articles", { q, status, category }],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(
        await api.GET("/api/v1/knowledge/articles", {
          params: { query: { q: q || undefined, status, category, before: pageParam } },
          signal,
        }),
      ),
    getNextPageParam: (last) => last.nextBefore ?? undefined,
  });
}

export interface Choice {
  key: string;
  label: string;
}

/** Knowledge categories (the knowledge_category list): active ones to offer, and labels for every value. */
export function useKnowledgeCategories() {
  const list = useQuery({
    queryKey: ["lists", "knowledge_category"],
    queryFn: async ({ signal }) => localizeList(unwrap(await api.GET("/api/v1/lists/{key}", { params: { path: { key: "knowledge_category" } }, signal }))),
    staleTime: 5 * 60_000,
  });
  const values = list.data?.values ?? [];
  return {
    active: values.filter((v) => v.isActive).map((v): Choice => ({ key: v.key, label: v.label })),
    labels: new Map(values.map((v) => [v.key, v.label])),
  };
}

/** An article with the ETag to send back as If-Match when changing it. */
export function useArticle(id: string) {
  return useQuery({
    queryKey: ["knowledge", "articles", id],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/knowledge/articles/{id}", { params: { path: { id } }, signal });
      return { article: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useSaveArticle() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Article saved." },
    mutationFn: async ({ request, existing }: { request: ArticleRequest; existing?: { id: string; etag: string | undefined } }) =>
      existing === undefined
        ? unwrap(await api.POST("/api/v1/knowledge/articles", { body: request }))
        : unwrap(
            await api.PUT("/api/v1/knowledge/articles/{id}", {
              params: { path: { id: existing.id }, header: { "If-Match": existing.etag } },
              body: request,
            }),
          ),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["knowledge"] }),
  });
}

/** Publishes (or restores), retires, submits for review, or returns to draft an article. */
export function useArticleTransition() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Article updated." },
    mutationFn: async ({ id, etag, to }: { id: string; etag: string | undefined; to: "publish" | "retire" | "submit" | "return" }) => {
      const options = { params: { path: { id }, header: { "If-Match": etag } } };
      switch (to) {
        case "publish":
          return unwrap(await api.POST("/api/v1/knowledge/articles/{id}/publish", options));
        case "retire":
          return unwrap(await api.POST("/api/v1/knowledge/articles/{id}/retire", options));
        case "submit":
          return unwrap(await api.POST("/api/v1/knowledge/articles/{id}/submit", options));
        case "return":
          return unwrap(await api.POST("/api/v1/knowledge/articles/{id}/return", options));
      }
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["knowledge"] }),
  });
}

export function useDeleteArticle() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Draft deleted." },
    mutationFn: async ({ id, etag }: { id: string; etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/knowledge/articles/{id}", { params: { path: { id }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["knowledge"] }),
  });
}

export type ArticleRevision = Schemas["ArticleRevisionDto"];
export type ArticleRevisionSummary = Schemas["ArticleRevisionSummaryDto"];

/** An article's revisions, newest first (writers only). */
export function useArticleRevisions(articleId: string, options?: { enabled?: boolean }) {
  return useQuery({
    queryKey: ["knowledge", "revisions", articleId],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/knowledge/articles/{id}/revisions", { params: { path: { id: articleId } }, signal })),
    enabled: options?.enabled ?? true,
  });
}

/** A revision with the ETag to send back as If-Match. */
export function useArticleRevision(articleId: string, revisionId: string | null) {
  return useQuery({
    queryKey: ["knowledge", "revisions", articleId, revisionId],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/knowledge/articles/{id}/revisions/{revisionId}", {
        params: { path: { id: articleId, revisionId: revisionId ?? "" } },
        signal,
      });
      return { revision: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
    enabled: revisionId !== null,
  });
}

type RevisionChange =
  | { action: "start" }
  | { action: "save"; revisionId: string; etag: string | undefined; request: ArticleRequest }
  | { action: "submit" | "return" | "publish" | "discard"; revisionId: string; etag: string | undefined };

/** Starts, saves, submits, returns, publishes or discards a revision of the article. */
export function useChangeRevision(articleId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Revision updated." },
    mutationFn: async (change: RevisionChange): Promise<unknown> => {
      if (change.action === "start") {
        return unwrap(await api.POST("/api/v1/knowledge/articles/{id}/revisions", { params: { path: { id: articleId } } }));
      }

      const options = { params: { path: { id: articleId, revisionId: change.revisionId }, header: { "If-Match": change.etag } } };
      switch (change.action) {
        case "save":
          return unwrap(await api.PUT("/api/v1/knowledge/articles/{id}/revisions/{revisionId}", { ...options, body: change.request }));
        case "submit":
          return unwrap(await api.POST("/api/v1/knowledge/articles/{id}/revisions/{revisionId}/submit", options));
        case "return":
          return unwrap(await api.POST("/api/v1/knowledge/articles/{id}/revisions/{revisionId}/return", options));
        case "publish":
          return unwrap(await api.POST("/api/v1/knowledge/articles/{id}/revisions/{revisionId}/publish", options));
        case "discard": {
          const result = await api.DELETE("/api/v1/knowledge/articles/{id}/revisions/{revisionId}", options);
          if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
          return null;
        }
      }
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["knowledge"] }),
  });
}

export type ConfigurationItem = Schemas["ConfigurationItemDto"];
export type ConfigurationItemSummary = Schemas["ConfigurationItemSummaryDto"];
export type ConfigurationItemListItem = Schemas["ConfigurationItemListItemDto"];
export type CiStatus = ConfigurationItem["status"];
export type Relationship = Schemas["RelationshipDto"];
export type RelationshipKind = Relationship["kind"];
export type LinkedWorkItem = Schemas["LinkedWorkItemDto"];

/** What a list of configuration items is narrowed to; every condition must hold. */
export interface CiListQuery {
  q?: string;
  type?: string;
  status?: CiStatus;
  /** Only synced items their integration hasn't sent for that long (stale ones). */
  notSeenForDays?: number;
  /** Only items with a date that ends soon. */
  expiring?: boolean;
  /** JSON Logic text. */
  filter?: string;
}

/** The query as the API takes it. */
const ciListParams = ({ q, type, status, notSeenForDays, expiring, filter }: CiListQuery) => ({
  q: q || undefined,
  type: type || undefined,
  status,
  expiring: expiring || undefined,
  filter: filter || undefined,
  seenBefore: notSeenForDays === undefined ? undefined : new Date(Date.now() - notSeenForDays * 86_400_000).toISOString(),
});

/** Configuration items: newest first, or the best matches for `q` (searches aren't paged). */
export function useConfigurationItems(query: CiListQuery, options?: { enabled?: boolean }) {
  return useInfiniteQuery({
    enabled: options?.enabled ?? true,
    queryKey: ["cmdb", "items", query],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(
        await api.GET("/api/v1/cmdb/items", {
          params: {
            query: { ...ciListParams(query), before: pageParam },
          },
          signal,
        }),
      ),
    getNextPageParam: (last) => last.nextBefore ?? undefined,
  });
}

export type CiCommand = Schemas["CiCommandDto"];
export type CiCommandRequest = Schemas["CreateCiCommandRequest"];

/** The active commands the caller's roles include; with a type, those offered on its items (needs cmdb.manage). */
export function useMyCiCommands(options?: { typeKey?: string; enabled?: boolean }) {
  const type = options?.typeKey;
  return useQuery({
    enabled: options?.enabled ?? true,
    queryKey: ["cmdb-commands", "mine", type],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/me/cmdb-commands", { params: { query: { type } }, signal })),
    staleTime: 60_000,
  });
}

export function useRunCiCommand(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Command applied." },
    mutationFn: async ({ key, etag }: { key: string; etag: string | undefined }) =>
      unwrap(await api.POST("/api/v1/cmdb/items/{id}/commands/{key}", { params: { path: { id, key }, header: { "If-Match": etag } } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb"] }),
    // After a conflict, reload the item so the next attempt starts from its current version.
    onError: (error) => {
      if (error instanceof ApiError && error.status === 412) void queryClient.invalidateQueries({ queryKey: ["cmdb", "items", id] });
    },
  });
}

/** Chosen items, or everything a list shows, as a command or bulk update takes them. */
const ciTarget = (target: readonly string[] | CiListQuery) =>
  "length" in target ? { itemIds: [...target], expiring: false } : { ...ciListParams(target), expiring: target.expiring ?? false };

/** Which of these items, or of those a list shows, a bulk update can change; changes nothing. */
export function usePreviewCiBulkUpdate() {
  return useMutation({
    mutationFn: async ({ typeKey, target }: { typeKey: string; target: readonly string[] | CiListQuery }) =>
      unwrap(await api.POST("/api/v1/cmdb/items/bulk-update/preview", { body: { typeKey, target: ciTarget(target) } })),
  });
}

/** Sets the same fields on many configuration items (needs cmdb.manage). */
export function useBulkUpdateCis() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (body: Schemas["CiBulkUpdateRequest"]) => unwrap(await api.POST("/api/v1/cmdb/items/bulk-update", { body })),
    // Also after a failure: some items may have changed before it.
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["cmdb"] }),
  });
}

/** Which of these items, or of those a list shows, a command can be run on; changes nothing. */
export function usePreviewCiCommand() {
  return useMutation({
    mutationFn: async ({ key, target }: { key: string; target: readonly string[] | CiListQuery }) =>
      unwrap(
        await api.POST("/api/v1/cmdb/commands/{key}/preview", {
          params: { path: { key } },
          body: ciTarget(target),
        }),
      ),
  });
}

export function useRunCiCommandOnMany() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ key, itemIds }: { key: string; itemIds: string[] }) =>
      unwrap(await api.POST("/api/v1/cmdb/commands/{key}/run", { params: { path: { key } }, body: { itemIds } })),
    // Also after a failure: some items may have changed before it.
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["cmdb"] }),
  });
}

/** The bulk updates and commands that can be undone, newest first (needs cmdb.bulk_update). */
export function useCiBulkRuns({ enabled = true }: { enabled?: boolean } = {}) {
  return useQuery({
    queryKey: ["cmdb", "bulk-runs"],
    enabled,
    queryFn: async () => unwrap(await api.GET("/api/v1/cmdb/items/bulk-runs")),
  });
}

/** Puts back what a bulk update or command changed (needs cmdb.bulk_update). */
export function useUndoCiBulkRun() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (runId: string) => unwrap(await api.POST("/api/v1/cmdb/items/bulk-runs/{runId}/undo", { params: { path: { runId } } })),
    // Also after a failure: some items may have changed before it.
    onSettled: () => queryClient.invalidateQueries({ queryKey: ["cmdb"] }),
  });
}

/** Every command for configuration items, for configuring them (needs metadata.manage). */
export function useCiCommands() {
  return useQuery({
    queryKey: ["cmdb-commands", "all"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/commands", { signal })),
  });
}

export function useCiCommand(key: string) {
  return useQuery({
    queryKey: ["cmdb-commands", "one", key],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/cmdb/commands/{key}", { params: { path: { key } }, signal });
      return { action: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useSaveCiCommand() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Command saved." },
    mutationFn: async ({ request, existing }: { request: CiCommandRequest; existing?: { etag: string | undefined } }) => {
      if (existing === undefined) return unwrap(await api.POST("/api/v1/cmdb/commands", { body: request }));
      const { key, ...body } = request;
      return unwrap(await api.PUT("/api/v1/cmdb/commands/{key}", { params: { path: { key }, header: { "If-Match": existing.etag } }, body }));
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb-commands"] }),
  });
}

export function useDeleteCiCommand() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Command deleted." },
    mutationFn: async ({ key, etag }: { key: string; etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/cmdb/commands/{key}", { params: { path: { key }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb-commands"] }),
  });
}

/** An item with the ETag to send back as If-Match when changing it. */
export function useConfigurationItem(id: string) {
  return useQuery({
    queryKey: ["cmdb", "items", id],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/cmdb/items/{id}", { params: { path: { id } }, signal });
      return { item: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useCreateConfigurationItem() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Configuration item created." },
    mutationFn: async (request: Schemas["CreateConfigurationItemRequest"]) => unwrap(await api.POST("/api/v1/cmdb/items", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb"] }),
  });
}

export type CiImportResult = Schemas["CiImportResult"];

/** Creates many configuration items at once, all or nothing; with dryRun, only checks them (needs cmdb.manage). */
export function useImportConfigurationItems() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (request: Schemas["ImportConfigurationItemsRequest"]) => unwrap(await api.POST("/api/v1/cmdb/items/import", { body: request })),
    onSuccess: (result) => {
      if (!result.dryRun) void queryClient.invalidateQueries({ queryKey: ["cmdb"] });
    },
  });
}

export function useUpdateConfigurationItem() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Configuration item saved." },
    mutationFn: async ({ id, etag, request }: { id: string; etag: string | undefined; request: Schemas["UpdateConfigurationItemRequest"] }) =>
      unwrap(await api.PUT("/api/v1/cmdb/items/{id}", { params: { path: { id }, header: { "If-Match": etag } }, body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb"] }),
  });
}

/** Detaches an item from the integration that syncs it (people with cmdb.manage only). */
export function useUnlinkConfigurationItem() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Source unlinked." },
    mutationFn: async ({ id, source, etag }: { id: string; source: string; etag: string | undefined }) =>
      unwrap(await api.DELETE("/api/v1/cmdb/items/{id}/external", { params: { path: { id }, query: { source }, header: { "If-Match": etag } } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb"] }),
  });
}

export function useRelationships(id: string) {
  return useQuery({
    queryKey: ["cmdb", "relationships", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/items/{id}/relationships", { params: { path: { id } }, signal })),
  });
}

export type Impact = Schemas["ImpactDto"];
export type ImpactDirection = Schemas["ImpactDirection"];

/** What an outage or change of the item affects, or what it needs. */
export function useItemImpact(id: string, direction: ImpactDirection) {
  return useQuery({
    queryKey: ["cmdb", "relationships", id, "impact", direction],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/items/{id}/impact", { params: { path: { id }, query: { direction } }, signal })),
  });
}

/** The same, from all the items linked to a ticket. */
export function useWorkItemImpact(id: string, direction: ImpactDirection) {
  return useQuery({
    queryKey: ["cmdb", "for-work-item", id, "impact", direction],
    queryFn: async ({ signal }) =>
      unwrap(await api.GET("/api/v1/work-items/{id}/configuration-items/impact", { params: { path: { id }, query: { direction } }, signal })),
  });
}

export function useAddRelationship(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Relationship added." },
    mutationFn: async (request: { kind: RelationshipKind; targetId: string }) =>
      unwrap(await api.POST("/api/v1/cmdb/items/{id}/relationships", { params: { path: { id } }, body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb", "relationships"] }),
  });
}

export function useRemoveRelationship() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Relationship removed." },
    mutationFn: async (relationshipId: string) => {
      const result = await api.DELETE("/api/v1/cmdb/relationships/{relationshipId}", { params: { path: { relationshipId } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb", "relationships"] }),
  });
}

export function useItemWorkItems(id: string) {
  return useQuery({
    queryKey: ["cmdb", "work-items", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/items/{id}/work-items", { params: { path: { id } }, signal })),
  });
}

export type ItemSoftware = Schemas["ItemSoftwareDto"];

/** What's installed on a configuration item, as last reported. */
/** An item's changes as timeline entries, so they read like a work item's. */
export function useItemHistory(id: string) {
  return useInfiniteQuery({
    queryKey: ["cmdb", "history", id],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/cmdb/items/{id}/history", { params: { path: { id }, query: { before: pageParam, limit: 20 } }, signal })),
    getNextPageParam: (page) => page.nextBefore ?? undefined,
    select: (data) => ({
      ...data,
      entries: data.pages.flatMap((page) => page.items).map((entry): TimelineEntry => ({ ...entry, actor: { ...entry.actor, automationRule: null }, note: null })),
    }),
  });
}

export function useItemSoftware(id: string) {
  return useQuery({
    queryKey: ["cmdb", "item-software", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/items/{id}/software", { params: { path: { id } }, signal })),
  });
}

export type Licence = Schemas["LicenceDto"];
export type LicencePurchase = Schemas["LicencePurchase"];

export function useLicences() {
  return useQuery({
    queryKey: ["cmdb", "licences", "all"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/licences", { signal })),
  });
}

export function useLicence(id: string) {
  return useQuery({
    queryKey: ["cmdb", "licences", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/licences/{id}", { params: { path: { id } }, signal })),
  });
}

/** Creates a licence, or replaces the one given. */
export function useSaveLicence() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Licence saved." },
    mutationFn: async ({ request, existing }: { request: Schemas["SaveLicenceRequest"]; existing?: { id: string; version: string } }) =>
      existing
        ? unwrap(await api.PUT("/api/v1/cmdb/licences/{id}", { params: { path: { id: existing.id }, header: { "If-Match": existing.version } }, body: request }))
        : unwrap(await api.POST("/api/v1/cmdb/licences", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb", "licences"] }),
  });
}

export function useDeleteLicence() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Licence deleted." },
    mutationFn: async ({ id, version }: { id: string; version: string }) => {
      const result = await api.DELETE("/api/v1/cmdb/licences/{id}", { params: { path: { id }, header: { "If-Match": version } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    // Not the licence itself, which its page would ask for again before it closes.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb", "licences", "all"] }),
  });
}

export type Supplier = Schemas["SupplierDto"];
export type Agreement = Schemas["AgreementDto"];
export type AgreementSummary = Schemas["AgreementSummary"];

export function useSuppliers() {
  return useQuery({
    queryKey: ["cmdb", "suppliers"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/suppliers", { signal })),
  });
}

/** Contracts and orders, those ending soonest first. */
export function useAgreements({ q, kind, supplierId }: { q: string; kind: Agreement["kind"] | undefined; supplierId?: string }) {
  return useQuery({
    queryKey: ["cmdb", "agreements", "list", q, kind ?? null, supplierId ?? null],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/agreements", { params: { query: { q: q || undefined, kind, supplierId } }, signal })),
  });
}

export function useAgreement(id: string) {
  return useQuery({
    queryKey: ["cmdb", "agreements", "one", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/agreements/{id}", { params: { path: { id } }, signal })),
  });
}

/** The contracts and orders for a configuration item. */
export function useItemAgreements(itemId: string, options?: { enabled?: boolean }) {
  return useQuery({
    enabled: options?.enabled ?? true,
    queryKey: ["cmdb", "agreements", "list", "of", itemId],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/items/{id}/agreements", { params: { path: { id: itemId } }, signal })),
  });
}

/** Creates a contract or order, or replaces the one given. */
export function useSaveAgreement() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Contract or order saved." },
    mutationFn: async ({ request, existing }: { request: Schemas["SaveAgreementRequest"]; existing?: { id: string; version: string } }) =>
      existing
        ? unwrap(await api.PUT("/api/v1/cmdb/agreements/{id}", { params: { path: { id: existing.id }, header: { "If-Match": existing.version } }, body: request }))
        : unwrap(await api.POST("/api/v1/cmdb/agreements", { body: request })),
    onSuccess: () => Promise.all(["agreements", "suppliers"].map((key) => queryClient.invalidateQueries({ queryKey: ["cmdb", key] }))),
  });
}

export function useDeleteAgreement() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Contract or order deleted." },
    mutationFn: async ({ id, version }: { id: string; version: string }) => {
      const result = await api.DELETE("/api/v1/cmdb/agreements/{id}", { params: { path: { id }, header: { "If-Match": version } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    // Not the one deleted, which its page would ask for again before it closes.
    onSuccess: () => Promise.all([["cmdb", "agreements", "list"], ["cmdb", "suppliers"]].map((queryKey) => queryClient.invalidateQueries({ queryKey }))),
  });
}

/** Creates a supplier, or replaces the one given. */
export function useSaveSupplier() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Supplier saved." },
    mutationFn: async ({ request, existing }: { request: Schemas["SaveSupplierRequest"]; existing?: { id: string; version: string } }) =>
      existing
        ? unwrap(await api.PUT("/api/v1/cmdb/suppliers/{id}", { params: { path: { id: existing.id }, header: { "If-Match": existing.version } }, body: request }))
        : unwrap(await api.POST("/api/v1/cmdb/suppliers", { body: request })),
    onSuccess: () => Promise.all(["agreements", "suppliers"].map((key) => queryClient.invalidateQueries({ queryKey: ["cmdb", key] }))),
  });
}

export function useDeleteSupplier() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Supplier deleted." },
    mutationFn: async ({ id, version }: { id: string; version: string }) => {
      const result = await api.DELETE("/api/v1/cmdb/suppliers/{id}", { params: { path: { id }, header: { "If-Match": version } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    // Not the one deleted, which its page would ask for again before it closes.
    onSuccess: () => Promise.all([["cmdb", "agreements", "list"], ["cmdb", "suppliers"]].map((queryKey) => queryClient.invalidateQueries({ queryKey }))),
  });
}

/** Software installed anywhere, by name. */
export function useSoftwareList(q: string) {
  return useInfiniteQuery({
    queryKey: ["cmdb", "software", "list", q],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/cmdb/software", { params: { query: { q: q || undefined, after: pageParam } }, signal })),
    getNextPageParam: (last) => last.next ?? undefined,
  });
}

/** A program with its versions. */
export function useSoftware(id: string) {
  return useQuery({
    queryKey: ["cmdb", "software", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/software/{id}", { params: { path: { id } }, signal })),
  });
}

/** The configuration items that have a program; an empty version means those whose version is unknown. */
export function useSoftwareItems(id: string, version: string | undefined) {
  return useInfiniteQuery({
    queryKey: ["cmdb", "software", id, "items", version ?? null],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/cmdb/software/{id}/items", { params: { path: { id }, query: { version, after: pageParam } }, signal })),
    getNextPageParam: (last) => last.next ?? undefined,
  });
}

/** Configuration items a work item is about. */
export type ArticleWorkItem = Schemas["ArticleWorkItemDto"];

/** Knowledge articles linked to a work item that the caller may read (needs kb.read). */
export function useWorkItemArticles(workItemId: string, options?: { enabled?: boolean }) {
  return useQuery({
    enabled: options?.enabled ?? true,
    queryKey: ["knowledge", "for-work-item", workItemId],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/articles", { params: { path: { id: workItemId } }, signal })),
  });
}

/** Work items an article is linked to, among those the caller may read. */
export function useArticleWorkItems(articleId: string) {
  return useQuery({
    queryKey: ["knowledge", "work-items", articleId],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/knowledge/articles/{id}/work-items", { params: { path: { id: articleId } }, signal })),
  });
}

export function useLinkArticle(workItemId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Linked articles updated." },
    mutationFn: async ({ articleId, link }: { articleId: string; link: boolean }) => {
      const options = { params: { path: { id: workItemId, articleId } } };
      const result = link ? await api.PUT("/api/v1/work-items/{id}/articles/{articleId}", options) : await api.DELETE("/api/v1/work-items/{id}/articles/{articleId}", options);
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["knowledge"] }),
  });
}

export function useWorkItemConfigurationItems(workItemId: string, options?: { enabled?: boolean }) {
  return useQuery({
    enabled: options?.enabled ?? true,
    queryKey: ["cmdb", "for-work-item", workItemId],
    queryFn: async ({ signal }) =>
      unwrap(await api.GET("/api/v1/work-items/{id}/configuration-items", { params: { path: { id: workItemId } }, signal })),
  });
}

export function useLinkConfigurationItem(workItemId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Linked configuration items updated." },
    mutationFn: async ({ itemId, link }: { itemId: string; link: boolean }) => {
      const options = { params: { path: { id: workItemId, itemId } } };
      const result = link
        ? await api.PUT("/api/v1/work-items/{id}/configuration-items/{itemId}", options)
        : await api.DELETE("/api/v1/work-items/{id}/configuration-items/{itemId}", options);
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb"] }),
  });
}

export type SavedView = Schemas["SavedViewDto"];

/** The caller's own saved work item views. */
export function useSavedViews() {
  return useQuery({
    queryKey: ["saved-views"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/me/work-item-views", { signal })),
  });
}

/** Creates a view, or replaces one when an id is given. */
export function useSaveView() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "View saved." },
    mutationFn: async ({ id, body }: { id?: string; body: Schemas["SaveViewRequest"] }) =>
      id
        ? unwrap(await api.PUT("/api/v1/me/work-item-views/{id}", { params: { path: { id } }, body }))
        : unwrap(await api.POST("/api/v1/me/work-item-views", { body })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["saved-views"] }),
  });
}

export function useDeleteView() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "View deleted." },
    mutationFn: async (id: string) => {
      const result = await api.DELETE("/api/v1/me/work-item-views/{id}", { params: { path: { id } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["saved-views"] }),
  });
}

export type ConfigurationPackage = Schemas["ConfigurationPackage"];
export type MetadataImportResult = Schemas["MetadataImportResult"];

export async function exportMetadataPackage(): Promise<ConfigurationPackage> {
  return unwrap(await api.GET("/api/v1/metadata/package"));
}

/**
 * Imports a package, or with dryRun only reports what would happen. A refused package (422) resolves with its report.
 * Update mode also changes existing entries to match the package.
 */
export function useImportMetadataPackage() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ pkg, dryRun, update = false }: { pkg: ConfigurationPackage; dryRun: boolean; update?: boolean }) => {
      const query = update ? { dryRun, mode: "update" } : { dryRun };
      const result = await api.POST("/api/v1/metadata/package/import", { params: { query }, body: pkg });
      if (result.response.status === 422 && result.error) return result.error as MetadataImportResult;
      return unwrap(result);
    },
    onSuccess: (result) => {
      if (result.applied) {
        // A package can change any kind of configuration, so nothing cached is sure to be current.
        void queryClient.invalidateQueries();
      }
    },
  });
}

export type AuditEntry = Schemas["AuditEntryDto"];

export type AuditFilter = { entityType?: string; entityId?: string; actorId?: string; from?: string; to?: string };

/** The audit log, newest first, narrowed by the filter. Readable with audit.read. */
export function useAuditLog(filter: AuditFilter) {
  return useInfiniteQuery({
    queryKey: ["audit", filter],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) => unwrap(await api.GET("/api/v1/audit", { params: { query: { ...filter, before: pageParam, limit: 50 } }, signal })),
    getNextPageParam: (page) => page.nextBefore ?? undefined,
  });
}

/** The work items matching the list's filter and search, as a CSV file. Refused when more match than the export limit in the system settings. */
export async function exportWorkItems(filter: string | undefined, q: string | undefined, sort: string | undefined): Promise<Blob> {
  const result = await api.GET("/api/v1/work-items/export", { params: { query: { filter, q, sort } }, parseAs: "blob" });
  return unwrap(result as { data?: Blob; error?: unknown; response: Response });
}

export type IdentificationRules = Schemas["IdentificationRulesDto"];

/** A configuration item type's effective identification rules; the ETag is set only when the type declares its own. */
export function useIdentificationRules(typeKey: string) {
  return useQuery({
    queryKey: ["cmdb", "identification", typeKey],
    enabled: typeKey !== "",
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/cmdb/identification-rules/{typeKey}", { params: { path: { typeKey } }, signal });
      return { rules: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

/** The types with identification rules of their own. */
export function useDeclaredIdentificationRules() {
  return useQuery({
    queryKey: ["cmdb", "identification", { declared: true }],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/identification-rules", { signal })),
  });
}

/** Declares or replaces (with the ETag) a type's identification rules (needs cmdb.manage). */
export function useSetIdentificationRules(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Identification rules saved." },
    mutationFn: async ({ etag, rules }: { etag: string | undefined; rules: string[][] }) =>
      unwrap(
        await api.PUT("/api/v1/cmdb/identification-rules/{typeKey}", {
          params: { path: { typeKey }, header: etag === undefined ? undefined : { "If-Match": etag } },
          body: { rules },
        }),
      ),
    // Derived types inherit them, so every type's effective rules may have changed.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb", "identification"] }),
  });
}

/** Removes a type's own identification rules so it inherits again. */
export function useDeleteIdentificationRules(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Now using the inherited rules." },
    mutationFn: async (etag: string | undefined) => {
      const result = await api.DELETE("/api/v1/cmdb/identification-rules/{typeKey}", { params: { path: { typeKey }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb", "identification"] }),
  });
}

export type SourcePrecedence = Schemas["SourcePrecedenceDto"];

/** A configuration item type's effective order of precedence; the ETag is set only when the type declares its own. */
export function useSourcePrecedence(typeKey: string) {
  return useQuery({
    queryKey: ["cmdb", "precedence", typeKey],
    enabled: typeKey !== "",
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/cmdb/source-precedence/{typeKey}", { params: { path: { typeKey } }, signal });
      return { precedence: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

/** The types with an order of precedence of their own. */
export function useDeclaredSourcePrecedence() {
  return useQuery({
    queryKey: ["cmdb", "precedence", { declared: true }],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/source-precedence", { signal })),
  });
}

/** Declares or replaces (with the ETag) a type's order of precedence (needs cmdb.manage). */
export function useSetSourcePrecedence(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Source order saved." },
    mutationFn: async ({ etag, sources }: { etag: string | undefined; sources: string[] }) =>
      unwrap(
        await api.PUT("/api/v1/cmdb/source-precedence/{typeKey}", {
          params: { path: { typeKey }, header: etag === undefined ? undefined : { "If-Match": etag } },
          body: { sources },
        }),
      ),
    // Derived types inherit it, so every type's effective order may have changed.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb", "precedence"] }),
  });
}

/** Removes a type's own order of precedence so it inherits again. */
export function useDeleteSourcePrecedence(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Now using the inherited order." },
    mutationFn: async (etag: string | undefined) => {
      const result = await api.DELETE("/api/v1/cmdb/source-precedence/{typeKey}", { params: { path: { typeKey }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["cmdb", "precedence"] }),
  });
}

/** The client ids of the integrations that sync at least one configuration item. */
export function useCiSources() {
  return useQuery({
    queryKey: ["cmdb", "sources"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/cmdb/sources", { signal })),
  });
}

export type IntakeMessage = Schemas["IntakeMessageDto"];
export type IntakeOutcome = IntakeMessage["outcome"];

/** The email intake processing log, newest first (audit.read). */
export function useIntakeMessages({ outcome, mailbox }: { outcome?: IntakeOutcome; mailbox?: string }) {
  return useInfiniteQuery({
    queryKey: ["email-intake", "messages", { outcome, mailbox }],
    initialPageParam: undefined as string | undefined,
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET("/api/v1/email-intake/messages", { params: { query: { outcome, mailbox, before: pageParam } }, signal })),
    getNextPageParam: (page) => page.nextBefore ?? undefined,
  });
}

export type Release = Schemas["ReleaseDto"];
export type SaveReleaseRequest = Schemas["SaveReleaseRequest"];

export function useReleases() {
  return useQuery({
    queryKey: ["releases", "list"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/releases", { signal })),
  });
}

export function useRelease(id: string) {
  return useQuery({
    queryKey: ["releases", "item", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/releases/{id}", { params: { path: { id } }, signal })),
  });
}

/** The release a change is in, if any. */
export function useWorkItemRelease(workItemId: string) {
  return useQuery({
    queryKey: ["releases", "of", workItemId],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/work-items/{id}/release", { params: { path: { id: workItemId } }, signal })),
  });
}

/** Adds a release, or replaces one. A stale version fails with 412. */
export function useSaveRelease() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Release saved." },
    mutationFn: async ({ request, existing }: { request: SaveReleaseRequest; existing?: { id: string; version: string } }) =>
      existing
        ? unwrap(await api.PUT("/api/v1/releases/{id}", { params: { path: { id: existing.id }, header: { "If-Match": existing.version } }, body: request }))
        : unwrap(await api.POST("/api/v1/releases", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["releases"] }),
  });
}

export function useDeleteRelease() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Release deleted." },
    mutationFn: async ({ id, version }: { id: string; version: string }) => {
      const result = await api.DELETE("/api/v1/releases/{id}", { params: { path: { id }, header: { "If-Match": version } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["releases", "list"] }),
  });
}

/** Puts a change in a release, or takes it out. */
export function useReleaseChange(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Changes updated." },
    mutationFn: async ({ changeId, add }: { changeId: string; add: boolean }) => {
      const params = { path: { id, changeId } };
      const result = add ? await api.PUT("/api/v1/releases/{id}/changes/{changeId}", { params }) : await api.DELETE("/api/v1/releases/{id}/changes/{changeId}", { params });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["releases"] }),
  });
}

export type WorkItemChat = Schemas["WorkItemChatDto"];
export type MyChats = Schemas["MyChatsDto"];

/** A work item's latest chat with all its messages. Asks only for those it doesn't have yet. */
export function useWorkItemChat(id: string) {
  const queryClient = useQueryClient();
  const queryKey = ["chats", "work-item", id];
  return useQuery({
    queryKey,
    queryFn: async ({ signal }) => {
      const read = async (after: number) => unwrap(await api.GET("/api/v1/work-items/{id}/chat", { params: { path: { id }, query: { after } }, signal }));
      const before = queryClient.getQueryData<WorkItemChat>(queryKey);
      const { merged, complete } = mergeChat(before, await read(before?.messages.at(-1)?.sequence ?? 0));
      return complete ? merged : read(0);
    },
    refetchInterval: (query) => chatInterval(query.state.data),
    // Someone talking often looks something up in another tab.
    refetchIntervalInBackground: true,
  });
}

export type ChatAction = { action: "start" | "send"; body: string; idempotencyKey: string } | { action: "accept" } | { action: "end" };

export function useChatAction(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (change: ChatAction) => {
      const path = { id };
      if (change.action === "accept") return void unwrap(await api.POST("/api/v1/work-items/{id}/chat/accept", { params: { path } }));
      if (change.action === "end") {
        const result = await api.POST("/api/v1/work-items/{id}/chat/end", { params: { path } });
        if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
        return;
      }
      const options = { params: { path, header: { "Idempotency-Key": change.idempotencyKey } }, body: { body: change.body } };
      unwrap(change.action === "start" ? await api.POST("/api/v1/work-items/{id}/chat", options) : await api.POST("/api/v1/work-items/{id}/chat/messages", options));
    },
    onSettled: (_data, _error, { action }) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ["chats"] }),
        // Accepting can assign the ticket.
        action === "accept" && queryClient.invalidateQueries({ queryKey: ["work-items"] }),
      ]),
  });
}

/** Says what someone has seen, and that they're still there. A failure needs no message: the next one follows soon. */
export async function markChatSeen(id: string, sequence: number): Promise<void> {
  await api.PUT("/api/v1/work-items/{id}/chat/seen", { params: { path: { id } }, body: { sequence } });
}

/** A chat's messages reach the timeline at once, but it's only read again when the chat is over. */
export function useRefreshTimeline(id: string) {
  const queryClient = useQueryClient();
  return useCallback(() => queryClient.invalidateQueries({ queryKey: ["work-items", "timeline", id] }), [queryClient, id]);
}

export function useMyChats(enabled = true) {
  return useQuery({
    queryKey: ["chats", "mine"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/me/chats", { signal })),
    enabled,
    refetchInterval: (query) => (query.state.data?.availableUntil || query.state.data?.items.some((c) => c.status === "Active") ? 5_000 : 60_000),
    refetchIntervalInBackground: true,
  });
}

export function useChatAvailability() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (available: boolean) => {
      const result = available ? await api.PUT("/api/v1/me/chat-availability") : await api.DELETE("/api/v1/me/chat-availability");
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["chats", "mine"] }),
  });
}

export function useChatTeams() {
  return useQuery({
    queryKey: ["chats", "teams"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/chat-teams", { signal })),
  });
}

export function useSetChatTeam() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Live chat saved." },
    mutationFn: async ({ groupId, isOn }: { groupId: string; isOn: boolean }) => {
      const params = { path: { groupId } };
      const result = isOn ? await api.PUT("/api/v1/chat-teams/{groupId}", { params }) : await api.DELETE("/api/v1/chat-teams/{groupId}", { params });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["chats", "teams"] }),
  });
}
