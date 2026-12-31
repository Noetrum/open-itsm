import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { expect, it, vi } from "vitest";
import { NewWorkItemPage } from "@/routes/NewWorkItemPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ navigate: vi.fn() }));

vi.mock("@tanstack/react-router", async (original) => ({ ...(await original<typeof import("@tanstack/react-router")>()), useNavigate: () => state.navigate }));
vi.mock("@/forms/MetadataForm", () => ({ MetadataForm: ({ onSubmit }: { onSubmit: (record: object, itil: object) => void }) => <button onClick={() => onSubmit({ title: "x", description: "", priority: 3, ext: {} }, {})}>Create</button> }));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: undefined }),
  useType: () => ({ isPending: false, isError: false, data: { key: "change", name: "Change", fields: [], rules: [], coreFields: [] } }),
  useCreateWorkItem: () => ({ isPending: false, error: null, mutate: (_: unknown, options: { onSuccess: (created: { id: string }) => void }) => options.onSuccess({ id: "c1" }) }),
}));

it.each([
  [false, "/work-items/$id"],
  [true, "/portal/requests/$id"],
])("opens the new item afterwards (portal: %s)", async (portal, to) => {
  state.navigate.mockClear();
  await renderWithRouter(<NewWorkItemPage typeKey="change" portal={portal} />);
  await userEvent.setup().click(await screen.findByRole("button", { name: "Create" }));
  expect(state.navigate).toHaveBeenCalledWith({ to, params: { id: "c1" }, ignoreBlocker: true });
});
