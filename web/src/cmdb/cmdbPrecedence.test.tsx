import * as confirms from "@/components/ui/confirm";
import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { CmdbPrecedencePage } from "@/routes/CmdbPrecedencePage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({
  permissions: ["cmdb.read", "cmdb.manage"] as string[],
  precedence: { typeKey: "laptop", declaredOn: "computer" as string | null, sources: ["client:intune", "client:typo"], updatedAt: null },
  etag: undefined as string | undefined,
  save: vi.fn(),
  remove: vi.fn(),
}));

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: ["All"] })) } }),
  useTypes: () => ({ data: [{ key: "laptop", name: "Laptop", family: "ConfigurationItem", isAbstract: false }, { key: "incident", name: "Incident", family: "WorkItem", isAbstract: false }] }),
  useCiSources: () => ({ data: ["intune", "scanner"] }),
  useSourcePrecedence: () => ({ isError: false, data: { precedence: state.precedence, etag: state.etag } }),
  useDeclaredSourcePrecedence: () => ({ isError: false, data: [] }),
  useSetSourcePrecedence: () => ({ mutate: state.save, isPending: false, error: null }),
  useDeleteSourcePrecedence: () => ({ mutate: state.remove, isPending: false, error: null }),
}));

describe("source precedence", () => {
  beforeEach(() => {
    state.permissions = ["cmdb.read", "cmdb.manage"];
    state.precedence = { typeKey: "laptop", declaredOn: "computer", sources: ["client:intune", "client:typo"], updatedAt: null };
    state.etag = undefined;
    state.save.mockReset();
    state.remove.mockReset();
  });

  it("says when no type has an order of its own", async () => {
    await renderWithRouter(<CmdbPrecedencePage />);
    expect(await screen.findByRole("group", { name: "Types with their own order" })).toHaveTextContent("none yet");
  });

  it("orders integrations and people, giving the type an order of its own", async () => {
    await renderWithRouter(<CmdbPrecedencePage />);
    expect(await screen.findByText("Inherited from computer")).toBeInTheDocument();
    // Only the id nothing has synced with is pointed out.
    expect(screen.getAllByText("Hasn't synced any items")).toHaveLength(1);

    await userEvent.click(screen.getByRole("button", { name: "Remove typo" }));
    await userEvent.type(screen.getByLabelText("Integration (client id)"), " scanner ");
    await userEvent.click(screen.getByRole("button", { name: "Add integration" }));
    await userEvent.click(screen.getByRole("button", { name: "Add people" }));
    expect(screen.getByRole("button", { name: "Add people" })).toBeDisabled();
    await userEvent.click(screen.getByRole("button", { name: "Move People up" }));
    await userEvent.click(screen.getByRole("button", { name: "Save order" }));
    expect(state.save).toHaveBeenCalledWith({ etag: undefined, sources: ["client:intune", "people", "client:scanner"] });
  });

  it("replaces and removes its own order with the ETag", async () => {
    state.precedence = { ...state.precedence, declaredOn: "laptop" };
    state.etag = '"7"';
    vi.spyOn(confirms, "confirmAction").mockResolvedValue(true);
    await renderWithRouter(<CmdbPrecedencePage />);
    await userEvent.click(await screen.findByRole("button", { name: "Move typo up" }));
    await userEvent.click(screen.getByRole("button", { name: "Save order" }));
    expect(state.save).toHaveBeenCalledWith({ etag: '"7"', sources: ["client:typo", "client:intune"] });
    await userEvent.click(screen.getByRole("button", { name: "Use inherited order" }));
    expect(state.remove).toHaveBeenCalledWith('"7"');
  });

  it("only shows the order to readers", async () => {
    state.permissions = ["cmdb.read"];
    await renderWithRouter(<CmdbPrecedencePage />);
    expect(await screen.findByText("intune")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Save order" })).not.toBeInTheDocument();
  });
});
