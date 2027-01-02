import { useMutation, useQuery, useQueryClient, type QueryClient } from "@tanstack/react-query";
import { api, unwrap, type Schemas } from "./client";

export type Role = Schemas["RoleDto"];
export type Grant = Schemas["GrantDto"];
export type RoleAssignment = Schemas["RoleAssignmentDto"];

/** Refreshes the changed data and the caller's own access, which the change may have altered. */
function refreshAccess(queryClient: QueryClient, queryKey: readonly string[]) {
  void queryClient.invalidateQueries({ queryKey: ["me"] });
  void queryClient.invalidateQueries({ queryKey: ["people", "me"] });
  return queryClient.invalidateQueries({ queryKey });
}

function ensureOk(result: { error?: unknown; response: Response }) {
  if (!result.response.ok) unwrap({ ...result, data: undefined });
}

export function useRoles() {
  return useQuery({
    queryKey: ["roles"],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/roles", { signal })),
  });
}

/** A role with the ETag to send back as If-Match. */
export function useRole(key: string) {
  return useQuery({
    queryKey: ["roles", key],
    queryFn: async ({ signal }) => {
      const result = await api.GET("/api/v1/roles/{key}", { params: { path: { key } }, signal });
      return { role: unwrap(result), etag: result.response.headers.get("ETag") ?? undefined };
    },
  });
}

export function useCreateRole() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Role created." },
    mutationFn: async (request: Schemas["CreateRoleRequest"]) => unwrap(await api.POST("/api/v1/roles", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["roles"] }),
  });
}

export function useUpdateRole(key: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Role saved." },
    mutationFn: async ({ etag, request }: { etag: string | undefined; request: Schemas["UpdateRoleRequest"] }) =>
      unwrap(await api.PUT("/api/v1/roles/{key}", { params: { path: { key }, header: { "If-Match": etag } }, body: request })),
    // Not after a failure: reloading would restart the form and drop the person's edits and the error.
    onSuccess: () => refreshAccess(queryClient, ["roles"]),
  });
}

export function useDeleteRole(key: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Role deleted." },
    mutationFn: async (etag: string | undefined) => ensureOk(await api.DELETE("/api/v1/roles/{key}", { params: { path: { key }, header: { "If-Match": etag } } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["roles"] }),
  });
}

export type AssignmentFilter = { roleKey?: string; personId?: string; groupId?: string; includeExpired?: boolean };

export function useRoleAssignments(filter: AssignmentFilter) {
  return useQuery({
    queryKey: ["role-assignments", filter],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/role-assignments", { params: { query: filter }, signal })),
  });
}

export function useAssignRole() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Role assigned." },
    mutationFn: async (request: Schemas["AssignRoleRequest"]) => unwrap(await api.POST("/api/v1/role-assignments", { body: request })),
    onSuccess: () => refreshAccess(queryClient, ["role-assignments"]),
  });
}

export function useRevokeRoleAssignment() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Role assignment revoked." },
    mutationFn: async (id: string) => ensureOk(await api.DELETE("/api/v1/role-assignments/{id}", { params: { path: { id } } })),
    onSettled: () => refreshAccess(queryClient, ["role-assignments"]),
  });
}

export function useGroupDetail(id: string) {
  return useQuery({
    queryKey: ["groups", id],
    queryFn: async ({ signal }) => unwrap(await api.GET("/api/v1/groups/{id}", { params: { path: { id } }, signal })),
  });
}

export function useCreateGroup() {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Group created." },
    mutationFn: async (request: Schemas["CreateGroupRequest"]) => unwrap(await api.POST("/api/v1/groups", { body: request })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["groups"] }),
  });
}

/** Adds (or removes) a person as a manual member of a group. */
export function useChangeGroupMember(id: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Group members updated." },
    mutationFn: async ({ personId, add }: { personId: string; add: boolean }) => {
      const params = { params: { path: { id, personId } } };
      ensureOk(add ? await api.PUT("/api/v1/groups/{id}/members/{personId}", params) : await api.DELETE("/api/v1/groups/{id}/members/{personId}", params));
    },
    onSettled: () => refreshAccess(queryClient, ["groups"]),
  });
}

/** Sets who someone reports to, or null for nobody (needs people.manage). */
export function useSetManager(personId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    meta: { success: "Manager saved." },
    mutationFn: async (managerId: string | null) => ensureOk(await api.PUT("/api/v1/people/{id}/manager", { params: { path: { id: personId } }, body: { managerId } })),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ["people", personId] }),
  });
}
