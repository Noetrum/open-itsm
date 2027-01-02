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
    meta: { success: "Value list saved." },
    mutationFn: async ({ key, list, existing }: { key: string; list: SaveValueList; existing?: { etag: string | undefined } }) =>
      existing === undefined
        ? unwrap(await api.POST("/api/v1/lists", { body: { key, ...list } }))
        : unwrap(await api.PUT("/api/v1/lists/{key}", { params: { path: { key }, header: { "If-Match": existing.etag } }, body: list })),
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

/** Changes a list's key; fields and lifecycles that use it move with it. */
export function useRenameValueList() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Key changed." },
    mutationFn: async ({ key, newKey, etag }: { key: string; newKey: string; etag: string | undefined }) =>
      unwrap(await api.POST("/api/v1/lists/{key}/rename", { params: { path: { key }, header: { "If-Match": etag } }, body: { key: newKey } })),
    // Not the list under its old key: the page shows it until it's left, and it isn't there any more.
    onSuccess: (_, { key }) => {
      void queryClient.invalidateQueries({ queryKey: ["lists"], predicate: (query) => query.queryKey.at(-1) !== key });
      void queryClient.invalidateQueries({ queryKey: ["types"] });
    },
  });
}

export function useDeleteValueList() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Value list deleted." },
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
    meta: { success: "Type created." },
    mutationFn: async (request: CreateTypeRequest) => unwrap(await api.POST("/api/v1/types", { body: request })),
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

export function useAddField(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Field added." },
    mutationFn: async (request: AddFieldRequest) => unwrap(await api.POST("/api/v1/types/{key}/fields", { params: { path: { key: typeKey } }, body: request })),
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

export type TypeDefinition = Schemas["TypeDefinitionDto"];
export type UpdateTypeRequest = Schemas["UpdateTypeRequest"];
export type FieldDefinition = Schemas["FieldDefinitionDto"];

/** An admin-defined type as declared, with the ETag to send back as If-Match. */
export function useTypeDefinition(typeKey: string) {
  return useQuery({
    // Under "types", so a change to any type or list refreshes it.
    queryKey: ["types", "definition", typeKey],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/types/{key}/definition", { params: { path: { key: typeKey } }, signal });
      return { type: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useUpdateType(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Type saved." },
    mutationFn: async ({ request, etag }: { request: UpdateTypeRequest; etag: string | undefined }) =>
      unwrap(await api.PUT("/api/v1/types/{key}/definition", { params: { path: { key: typeKey }, header: { "If-Match": etag } }, body: request })),
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

/** One of the type's own fields, with the ETag to send back as If-Match. */
export function useField(typeKey: string, fieldKey: string) {
  return useQuery({
    queryKey: ["types", "fields", typeKey, fieldKey],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/types/{key}/fields/{fieldKey}", { params: { path: { key: typeKey, fieldKey } }, signal });
      return { field: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useUpdateField(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Field saved." },
    mutationFn: async ({ field, etag }: { field: AddFieldRequest; etag: string | undefined }) =>
      unwrap(
        await api.PUT("/api/v1/types/{key}/fields/{fieldKey}", {
          params: { path: { key: typeKey, fieldKey: field.key }, header: { "If-Match": etag } },
          body: {
            label: field.label,
            description: field.description,
            isRequired: field.isRequired,
            requiredWhen: field.requiredWhen,
            options: field.options,
            maxLength: field.maxLength,
            isIndexed: field.isIndexed,
            sortOrder: field.sortOrder,
            translations: field.translations,
          },
        }),
      ),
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
    meta: { success: "Lifecycle saved." },
    mutationFn: async ({ lifecycle, etag }: { lifecycle: SetLifecycle; etag: string | undefined }) =>
      unwrap(await api.PUT("/api/v1/types/{key}/lifecycle", { params: { path: { key: typeKey }, header: { "If-Match": etag } }, body: lifecycle })),
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

export function useDeleteLifecycle(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Lifecycle removed." },
    mutationFn: async ({ etag }: { etag: string | undefined }) => {
      const result = await api.DELETE("/api/v1/types/{key}/lifecycle", { params: { path: { key: typeKey }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

export type RuleKind = Schemas["RuleKind"];
export type RuleDefinition = Schemas["RuleDefinitionDto"];
export type AddRuleRequest = Schemas["AddRuleRequest"];
export type DryRunRequest = Schemas["RuleDryRunRequest"];
export type DryRunResult = Schemas["ValidateRecordResponse"];

/** Rules declared on the type itself, including those that switch an inherited rule off. Needs rules.manage. */
export function useOwnRules(typeKey: string, options: { enabled: boolean }) {
  return useQuery({
    // Under "types", so a change to any type or list refreshes it.
    queryKey: ["types", "rules", typeKey],
    enabled: options.enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/types/{key}/rules", { params: { path: { key: typeKey } }, signal })),
  });
}

/** Reads a rule's current ETag for changing or deleting it. */
async function readRule(typeKey: string, ruleKey: string) {
  const result = await api.GET("/api/v1/types/{key}/rules/{ruleKey}", { params: { path: { key: typeKey, ruleKey } } });
  return { rule: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
}

/** One of the type's own rules, with the ETag to send back as If-Match. */
export function useRule(typeKey: string, ruleKey: string | null) {
  return useQuery({
    queryKey: ["types", "rules", typeKey, ruleKey],
    enabled: ruleKey !== null,
    queryFn: () => readRule(typeKey, ruleKey ?? ""),
  });
}

export function useSaveRule(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Rule saved." },
    mutationFn: async ({ rule, existing }: { rule: AddRuleRequest; existing?: { etag: string | undefined } }) => {
      if (existing === undefined) {
        unwrap(await api.POST("/api/v1/types/{key}/rules", { params: { path: { key: typeKey } }, body: rule }));
        return;
      }
      const { ruleKey } = rule;
      const update = {
        condition: rule.condition,
        message: rule.message,
        fieldKey: rule.fieldKey,
        priority: rule.priority,
        isDisabled: rule.isDisabled,
        value: rule.value,
        assignments: rule.assignments,
        allowedOptions: rule.allowedOptions,
      };
      unwrap(await api.PUT("/api/v1/types/{key}/rules/{ruleKey}", { params: { path: { key: typeKey, ruleKey }, header: { "If-Match": existing.etag } }, body: update }));
    },
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

/** Deletes one of the type's own rules; an inherited rule it replaced or switched off applies again. */
export function useDeleteRule(typeKey: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Rule deleted." },
    mutationFn: async (ruleKey: string) => {
      const { etag } = await readRule(typeKey, ruleKey);
      const result = await api.DELETE("/api/v1/types/{key}/rules/{ruleKey}", { params: { path: { key: typeKey, ruleKey }, header: { "If-Match": etag } } });
      if (!result.response.ok) throw new ApiError(result.response.status, result.error as Problem | undefined);
    },
    onSuccess: () => refreshConfiguration(queryClient),
  });
}

/** Runs the type's rules, with an unsaved draft, over a made-up record. Nothing is saved. */
export function useDryRunRules(typeKey: string) {
  return useMutation({
    mutationFn: async (request: DryRunRequest) => unwrap(await api.POST("/api/v1/types/{key}/rules/dry-run", { params: { path: { key: typeKey } }, body: request })),
  });
}
