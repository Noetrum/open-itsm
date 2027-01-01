import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { expect, it, vi } from "vitest";
import { NewWorkItemPage } from "@/routes/NewWorkItemPage";
import { renderWithRouter } from "@/test/renderWithRouter";

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: undefined }),
  useType: () => ({ isPending: false, isError: false, data: { key: "incident", name: "Incident", fields: [], rules: [], coreFields: [] } }),
  useCreateWorkItem: () => ({ isPending: false, error: null, mutate: vi.fn() }),
}));

it("keeps a choice made before anything else", async () => {
  await renderWithRouter(<NewWorkItemPage typeKey="incident" />);
  await userEvent.setup().selectOptions(await screen.findByLabelText(/^Priority/), "1");
  expect(screen.getByLabelText(/^Priority/)).toHaveValue("1");
});
