import { fireEvent, screen } from "@testing-library/react";
import { expect, it, vi } from "vitest";
import { ApiError } from "@/api/client";
import { renderWithRouter } from "@/test/renderWithRouter";
import { CatalogRequestPage } from "./CatalogRequestPage";

type Sent = { idempotencyKey: string };
const mutate = vi.fn<(sent: Sent, options: { onError: (error: Error) => void }) => void>();

vi.mock("@/api/queries", () => ({ useMe: () => ({ isPending: false, data: { permissions: [] } }) }));
vi.mock("@/api/catalog", () => ({
  useCatalogOffer: () => ({
    isPending: false,
    isError: false,
    data: { key: "badge", name: "Badge", summary: null, description: null, category: null, categoryLabel: null, icon: null, needsApproval: true, requiresJustification: false, questions: [] },
  }),
  useSubmitCatalogRequest: () => ({ mutate, isPending: false, error: null }),
}));

it("retries a lost request under the same key, but a refused one under a new key", async () => {
  renderWithRouter(<CatalogRequestPage itemKey="badge" />);
  const button = await screen.findByRole("button", { name: "Submit request" });
  const submit = (outcome: Error) => {
    fireEvent.click(button);
    const [sent, options] = mutate.mock.calls.at(-1) ?? [];
    options?.onError(outcome);
    return sent?.idempotencyKey;
  };

  const first = submit(new Error("Network down"));
  const second = submit(new ApiError(400, { detail: "No manager is recorded." }));
  const third = submit(new ApiError(400, undefined));
  expect(second).toBe(first);
  expect(third).not.toBe(first);
});
