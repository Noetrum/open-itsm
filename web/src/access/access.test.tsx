import * as confirms from "@/components/ui/confirm";
import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { describeGrants, expiryFrom, roleKeyError, toGrantSet, toGrants, toggle } from "@/access/accessModel";
import { RoleAssignmentsPage } from "@/routes/RoleAssignmentsPage";
import { GroupPage } from "@/routes/GroupsPage";
import { RolePage } from "@/routes/RolesPage";
import { renderWithRouter } from "@/test/renderWithRouter";

type Call = { mutate: ReturnType<typeof vi.fn>; isPending: boolean; error: null };

const state = vi.hoisted(() => ({ permissions: [] as string[], calls: {} as Record<string, Call>, role: null as unknown, filters: [] as object[] }));

function call(name: string): Call {
  state.calls[name] ??= { mutate: vi.fn(), isPending: false, error: null };
  return state.calls[name];
}

const catalog = [
  { name: "workitems.read", description: "Read work items", isScoped: true, isPrivileged: false },
  { name: "audit.read", description: "Read the audit log", isScoped: false, isPrivileged: false },
  { name: "roles.manage", description: "Manage roles", isScoped: false, isPrivileged: true },
];

const custom = {
  key: "night_desk",
  name: "Night desk",
  description: "Covers nights",
  isPrivileged: false,
  isBuiltIn: false,
  grants: [{ permission: "workitems.read", scope: "Group" }, { permission: "audit.read", scope: "All" }],
};

const securityAdmin = { key: "security_admin", name: "Security Admin", description: "", isPrivileged: true, isBuiltIn: true, grants: [] };

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: ["All"] })) } }),
  useGroups: () => ({ data: [{ id: "g1", name: "Night shift" }] }),
  usePeopleSearch: () => ({ data: [] }),
}));

vi.mock("@/api/integrations", () => ({ usePermissionCatalog: () => ({ isPending: false, isError: false, data: catalog }) }));

vi.mock("@/api/access", () => ({
  useRoles: () => ({ isPending: false, isError: false, data: [custom, securityAdmin] }),
  useRole: () => ({ isPending: false, isError: false, data: { role: state.role, etag: '"5"' } }),
  useCreateRole: () => call("create"),
  useUpdateRole: () => call("update"),
  useDeleteRole: () => call("delete"),
  useRoleAssignments: (filter: object) => (state.filters.push(filter), {
    isPending: false,
    isError: false,
    data: [
      {
        id: "a1",
        roleKey: "security_admin",
        roleName: "Security Admin",
        isPrivileged: true,
        person: { id: "p1", name: "Sam" },
        group: null,
        expiresAt: "2027-01-01T00:00:00Z",
        isActive: true,
        reason: "Audit season",
        assignedBy: { id: "p0", name: "Root" },
        createdAt: "2026-12-01T00:00:00Z",
      },
    ],
  }),
  useAssignRole: () => call("assign"),
  useRevokeRoleAssignment: () => call("revoke"),
  useGroupDetail: () => ({
    isPending: false,
    isError: false,
    data: {
      id: "g1",
      key: "night",
      name: "Night shift",
      description: null,
      externalId: "idp-night",
      members: [
        { personId: "p1", displayName: "Sam", source: "Manual" },
        { personId: "p2", displayName: "Kim", source: "IdentityProvider" },
      ],
    },
  }),
  useCreateGroup: () => call("createGroup"),
  useChangeGroupMember: () => call("member"),
}));

describe("access model", () => {
  it("round-trips grants and edits them by scope", () => {
    const set = toGrantSet(custom.grants);
    expect(toGrants(set, catalog)).toEqual([
      { permission: "audit.read", scope: null },
      { permission: "workitems.read", scope: "Group" },
    ]);
    const widened = toggle(set, "workitems.read", "Own", true);
    expect(toGrants(widened, catalog)).toContainEqual({ permission: "workitems.read", scope: "Own" });
    expect(toGrants(toggle(toggle(set, "workitems.read", "Group", false), "audit.read", null, false), catalog)).toEqual([]);
    expect(describeGrants(custom.grants)).toBe("workitems.read (Group), audit.read (All)");
    expect(roleKeyError("night_desk")).toBeUndefined();
    expect(roleKeyError("Night")).toBeDefined();
    expect(expiryFrom("")).toBeUndefined();
    expect(expiryFrom("2027-01-01T09:00")).toBe(new Date(2027, 0, 1, 9, 0).toISOString());
  });
});

describe("RolePage", () => {
  beforeEach(() => {
    state.calls = {};
    state.permissions = ["roles.read", "roles.manage"];
  });

  it("edits a custom role's grants with its ETag", async () => {
    state.role = custom;
    await renderWithRouter(<RolePage roleKey="night_desk" />);
    await userEvent.click(await screen.findByRole("checkbox", { name: "workitems.read All" }));
    await userEvent.click(screen.getByRole("checkbox", { name: "audit.read" }));
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(call("update").mutate.mock.calls[0][0]).toEqual({
      etag: '"5"',
      request: { name: "Night desk", description: "Covers nights", grants: [{ permission: "workitems.read", scope: "Group" }, { permission: "workitems.read", scope: "All" }] },
    });
  });

  it("shows built-in roles read-only", async () => {
    state.role = securityAdmin;
    await renderWithRouter(<RolePage roleKey="security_admin" />);
    expect(await screen.findByText("Built in")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Save" })).not.toBeInTheDocument();
  });
});

describe("RoleAssignmentsPage", () => {
  beforeEach(() => {
    state.calls = {};
  });

  it("needs an expiry for privileged roles and revokes with roles.assign", async () => {
    vi.spyOn(confirms, "confirmAction").mockResolvedValue(true);
    state.permissions = ["roles.read", "roles.assign"];
    await renderWithRouter(<RoleAssignmentsPage role="security_admin" />);
    await userEvent.selectOptions(await screen.findByLabelText("To"), "group");
    await userEvent.selectOptions(screen.getByLabelText("Group"), "g1");
    await userEvent.click(screen.getByRole("button", { name: "Assign" }));
    expect(call("assign").mutate).not.toHaveBeenCalled();

    await userEvent.type(screen.getByLabelText("Expires"), "2027-01-01T09:00");
    await userEvent.click(screen.getByRole("button", { name: "Assign" }));
    expect(call("assign").mutate.mock.calls[0][0]).toEqual({
      roleKey: "security_admin",
      personId: null,
      groupId: "g1",
      expiresAt: new Date(2027, 0, 1, 9, 0).toISOString(),
      reason: null,
    });

    await userEvent.click(screen.getByRole("button", { name: "Revoke" }));
    expect(call("revoke").mutate).toHaveBeenCalledWith("a1");
  });

  it("filters by role and group", async () => {
    state.permissions = ["roles.read"];
    await renderWithRouter(<RoleAssignmentsPage />);
    await userEvent.selectOptions(await screen.findByLabelText("Held by group"), "Night shift");
    await userEvent.selectOptions(screen.getByLabelText("Role"), "Night desk");
    expect(state.filters.at(-1)).toEqual({ roleKey: "night_desk", groupId: "g1", personId: undefined, includeExpired: undefined });
    expect(screen.getByLabelText("Held by person")).toBeInTheDocument();
  });

  it("lists assignments without changing them for readers", async () => {
    state.permissions = ["roles.read"];
    await renderWithRouter(<RoleAssignmentsPage />);
    expect(await screen.findByText("Audit season")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Assign" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Revoke" })).not.toBeInTheDocument();
  });
});

describe("GroupPage", () => {
  beforeEach(() => {
    state.calls = {};
  });

  it("removes only manual members, and only for groups.manage", async () => {
    state.permissions = ["people.read", "groups.manage"];
    const { unmount } = await renderWithRouter(<GroupPage id="g1" />);
    await userEvent.click(await screen.findByRole("button", { name: "Remove" }));
    expect(call("member").mutate.mock.calls[0][0]).toEqual({ personId: "p1", add: false });
    expect(screen.getByText("From identity provider")).toBeInTheDocument();
    unmount();

    state.permissions = ["people.read"];
    await renderWithRouter(<GroupPage id="g1" />);
    expect(await screen.findByText("Sam")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Remove" })).not.toBeInTheDocument();
  });
});
