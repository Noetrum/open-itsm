import * as confirms from "@/components/ui/confirm";
import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { dateInputValue, detailsKey, keyExpiry, parseCondition, parseRateLimit, sortKeys } from "@/integrations/integrationModel";
import { IntegrationClientPage } from "@/routes/IntegrationClientPage";
import { IntegrationsPage } from "@/routes/IntegrationsPage";
import { WebhookPage } from "@/routes/WebhooksPage";
import { renderWithRouter } from "@/test/renderWithRouter";

type Call = { mutate: ReturnType<typeof vi.fn>; reset: ReturnType<typeof vi.fn>; isPending: boolean; error: null };

const state = vi.hoisted(() => ({
  permissions: [] as string[],
  calls: {} as Record<string, Call>,
  agents: [] as { id: string; externalId: string; name: string; status: string; enrolledAt: string; keyExpiresAt: string | null }[],
  agentSearch: "",
}));

function call(name: string): Call {
  state.calls[name] ??= { mutate: vi.fn(), reset: vi.fn(), isPending: false, error: null };
  return state.calls[name];
}

const client = {
  clientId: "erp",
  name: "ERP",
  description: "",
  isEnabled: true,
  permissions: ["workitems.read", "events.read"],
  rateLimitPerMinute: null,
  activeApiKeys: 1,
  createdAt: "2026-12-01T00:00:00Z",
  updatedAt: "2026-12-01T00:00:00Z",
};

const key = (id: string, status: string, createdAt: string) => ({
  id,
  name: `key ${id}`,
  prefix: `nk_${id}`,
  permissions: [],
  status,
  createdAt,
  expiresAt: "2027-03-01T00:00:00Z",
  revokedAt: null,
});

const webhook = {
  id: "w1",
  clientId: "erp",
  name: "ERP sync",
  url: "https://erp.example/hook",
  eventTypes: ["workitem.created"],
  condition: null,
  isEnabled: true,
  createdAt: "2026-12-01T00:00:00Z",
  updatedAt: "2026-12-01T00:00:00Z",
};

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: ["All"] })) } }),
}));

vi.mock("@/api/integrations", () => ({
  useIntegrationClient: () => ({ isPending: false, isError: false, data: { client, etag: '"3"' } }),
  useIntegrationClients: () => ({ isPending: false, isError: false, data: [client] }),
  useCreateIntegrationClient: () => call("createClient"),
  useAllowedOrigins: () => ({ isPending: false, isError: false, data: [{ id: "o1", origin: "https://portal.example", description: "Portal", createdAt: "" }] }),
  useAddAllowedOrigin: () => call("addOrigin"),
  useRemoveAllowedOrigin: () => call("removeOrigin"),
  useUpdateIntegrationClient: () => call("update"),
  useDeleteIntegrationClient: () => call("delete"),
  useClientPermissions: () => ({ isPending: false, data: { permissions: client.permissions, etag: '"4"' } }),
  usePermissionCatalog: () => ({
    isPending: false,
    data: [
      { name: "workitems.read", description: "Read", isScoped: true, isPrivileged: false },
      { name: "roles.manage", description: "Roles", isScoped: false, isPrivileged: true },
    ],
  }),
  useSetClientPermissions: () => call("setPermissions"),
  useAllowedNetworks: () => ({ isPending: false, isError: false, data: [] }),
  useAddAllowedNetwork: () => call("addNetwork"),
  useRemoveAllowedNetwork: () => call("removeNetwork"),
  useApiKeys: () => ({ isPending: false, isError: false, data: [key("a", "Revoked", "2026-12-02"), key("b", "Active", "2026-12-01")] }),
  useCreateApiKey: () => call("createKey"),
  useRevokeApiKey: () => call("revokeKey"),
  useEnrolledAgents: (_: string, search: string) => {
    state.agentSearch = search;
    return { isPending: false, isError: false, hasNextPage: false, data: { pages: [{ items: state.agents, next: null }] } };
  },
  useBlockAgent: () => call("blockAgent"),
  useReleaseAgent: () => call("releaseAgent"),
  useWebhook: () => ({ isPending: false, isError: false, data: { webhook, etag: '"9"' } }),
  useUpdateWebhook: () => call("updateWebhook"),
  useDeleteWebhook: () => call("deleteWebhook"),
  useRotateWebhookSecret: () => call("rotate"),
  useWebhookDeliveries: () => ({
    isPending: false,
    isError: false,
    data: [
      {
        id: "d1",
        eventId: "e1",
        eventType: "workitem.created",
        status: "DeadLettered",
        attempts: 8,
        nextAttemptAt: null,
        lastStatusCode: 500,
        lastError: "Server error",
        createdAt: "2026-12-01T00:00:00Z",
        lastAttemptAt: null,
        deliveredAt: null,
      },
    ],
  }),
  useRedeliver: () => call("redeliver"),
}));

describe("integration model", () => {
  it("keys the details form by the details only", () => {
    const same = detailsKey(client);
    expect(detailsKey({ ...client, permissions: ["events.read"], updatedAt: "2026-12-26T00:00:00Z", activeApiKeys: 3 })).toBe(same);
    expect(detailsKey({ ...client, name: "ERP 2" })).not.toBe(same);
    expect(detailsKey({ ...client, rateLimitPerMinute: 60 })).not.toBe(same);
  });

  it("checks key expiry, rate limits and conditions", () => {
    const now = new Date(2026, 11, 26, 10, 0);
    expect(dateInputValue(now, 90)).toBe("2027-03-26");
    expect(keyExpiry("2027-03-26", now)).toBe(new Date(2027, 2, 26).toISOString());
    expect(keyExpiry("2026-12-26", now)).toBeUndefined();
    expect(keyExpiry(dateInputValue(now, 366), now)).toBeUndefined();
    expect(keyExpiry("soon", now)).toBeUndefined();
    expect(parseRateLimit("")).toEqual({ value: null });
    expect(parseRateLimit("120")).toEqual({ value: 120 });
    expect(parseRateLimit("0")).toHaveProperty("error");
    expect(parseRateLimit("1.5")).toHaveProperty("error");
    expect(parseCondition("")).toEqual({ condition: null });
    expect(parseCondition('{"==":[1,1]}')).toEqual({ condition: { "==": [1, 1] } });
    expect(parseCondition("[]")).toHaveProperty("error");
    expect(sortKeys([key("a", "Revoked", "2026-12-02"), key("b", "Active", "2026-12-01")] as never).map((k) => k.id)).toEqual(["b", "a"]);
  });
});

describe("IntegrationClientPage", () => {
  beforeEach(() => {
    state.calls = {};
    state.permissions = ["integrations.manage"];
    state.agents = [];
  });

  it("shows a new API key once and only until it is dismissed", async () => {
    await renderWithRouter(<IntegrationClientPage clientId="erp" />);
    await userEvent.type(await screen.findByLabelText("Key name"), "nightly");
    await userEvent.click(screen.getByRole("button", { name: "Issue key" }));
    const [request, options] = call("createKey").mutate.mock.calls[0] as [{ name: string; expiresAt: string; permissions: null }, { onSuccess: (r: unknown) => void }];
    expect(request).toMatchObject({ name: "nightly", permissions: null });
    expect(Date.parse(request.expiresAt)).toBeGreaterThan(Date.now());

    options.onSuccess({ apiKey: key("c", "Active", "2026-12-26"), key: "nk_secret_value" });
    expect(await screen.findByText("nk_secret_value")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "I've saved it" }));
    expect(screen.queryByText("nk_secret_value")).not.toBeInTheDocument();
  });

  it("revokes only active keys and needs roles.assign to change permissions", async () => {
    vi.spyOn(confirms, "confirmAction").mockResolvedValue(true);
    const { unmount } = await renderWithRouter(<IntegrationClientPage clientId="erp" />);
    const revoke = await screen.findAllByRole("button", { name: "Revoke" });
    expect(revoke).toHaveLength(1);
    await userEvent.click(revoke[0]);
    expect(call("revokeKey").mutate).toHaveBeenCalledWith("b");
    expect(screen.getByText(/Changing them needs roles.assign/)).toBeInTheDocument();
    unmount();

    state.permissions = ["integrations.manage", "roles.assign"];
    await renderWithRouter(<IntegrationClientPage clientId="erp" />);
    expect(await screen.findByText("Privileged")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("checkbox", { name: /roles\.manage/ }));
    await userEvent.click(screen.getByRole("button", { name: "Save permissions" }));
    expect(call("setPermissions").mutate.mock.calls[0][0]).toEqual({ etag: '"4"', permissions: ["events.read", "roles.manage", "workitems.read"] });
  });

  it("saves details with the ETag and refuses a bad rate limit", async () => {
    await renderWithRouter(<IntegrationClientPage clientId="erp" />);
    await userEvent.type(await screen.findByLabelText("Requests per minute"), "abc");
    await userEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(call("update").mutate).not.toHaveBeenCalled();
    expect(screen.getByRole("alert")).toHaveTextContent("whole number");

    await userEvent.clear(screen.getByLabelText("Requests per minute"));
    await userEvent.click(screen.getByRole("button", { name: "Disable" }));
    expect(call("update").mutate).toHaveBeenCalledWith({ etag: '"3"', request: { name: "ERP", description: "", isEnabled: false, rateLimitPerMinute: null } });
  });
});

describe("Enrolled devices", () => {
  const agent = (id: string, status: string) => ({
    id,
    externalId: `serial-${id}`,
    name: `PC ${id}`,
    status,
    enrolledAt: "2026-12-01T00:00:00Z",
    keyExpiresAt: status === "Blocked" ? null : "2027-03-01T00:00:00Z",
  });

  beforeEach(() => {
    state.calls = {};
    state.permissions = ["integrations.manage"];
    state.agents = [];
  });

  it("stay out of the way for clients without any", async () => {
    await renderWithRouter(<IntegrationClientPage clientId="erp" />);
    expect(await screen.findByText("API keys")).toBeInTheDocument();
    expect(screen.queryByText("Enrolled devices")).not.toBeInTheDocument();
  });

  it("can be found, blocked and released, after confirming", async () => {
    const confirm = vi.spyOn(confirms, "confirmAction").mockResolvedValue(false);
    state.agents = [agent("a", "Active"), agent("b", "Blocked")];
    await renderWithRouter(<IntegrationClientPage clientId="erp" />);

    await userEvent.type(await screen.findByLabelText("Name or id"), " PC ");
    await userEvent.click(screen.getByRole("button", { name: "Find devices" }));
    expect(state.agentSearch).toBe("PC");

    expect(screen.queryByRole("button", { name: "Block PC b" })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Block PC a" }));
    expect(call("blockAgent").mutate).not.toHaveBeenCalled();
    confirm.mockResolvedValue(true);
    await userEvent.click(screen.getByRole("button", { name: "Block PC a" }));
    expect(call("blockAgent").mutate).toHaveBeenCalledWith("a");
    await userEvent.click(screen.getByRole("button", { name: "Release PC b" }));
    expect(call("releaseAgent").mutate).toHaveBeenCalledWith("b");
  });
});

describe("WebhookPage", () => {
  beforeEach(() => {
    state.calls = {};
  });

  it("sends dead-lettered deliveries again and shows a rotated secret", async () => {
    vi.spyOn(confirms, "confirmAction").mockResolvedValue(true);
    await renderWithRouter(<WebhookPage id="w1" />);
    expect(await screen.findByText("HTTP 500")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Send again" }));
    expect(call("redeliver").mutate).toHaveBeenCalledWith("d1");

    await userEvent.click(screen.getByRole("button", { name: "Rotate secret" }));
    const [etag, options] = call("rotate").mutate.mock.calls[0] as [string, { onSuccess: (r: { secret: string }) => void }];
    expect(etag).toBe('"9"');
    options.onSuccess({ secret: "whsec_new" });
    expect(await screen.findByText("whsec_new")).toBeInTheDocument();
  });
});

describe("IntegrationsPage", () => {
  beforeEach(() => {
    state.calls = {};
  });

  it("lists clients and allowed websites and adds a website", async () => {
    await renderWithRouter(<IntegrationsPage />);
    expect(await screen.findByRole("link", { name: "ERP" })).toHaveAttribute("href", "/integrations/clients/erp");
    expect(screen.getByText("https://portal.example")).toBeInTheDocument();
    await userEvent.type(screen.getByLabelText("Origin"), "https://other.example");
    await userEvent.type(screen.getByLabelText("Description"), "Other");
    await userEvent.click(screen.getByRole("button", { name: "Allow" }));
    expect(call("addOrigin").mutate.mock.calls[0][0]).toEqual({ origin: "https://other.example", description: "Other" });
  });
});
