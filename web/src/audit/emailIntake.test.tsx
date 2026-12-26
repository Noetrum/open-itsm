import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { EmailIntakePage } from "@/routes/EmailIntakePage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ outcomes: [] as unknown[] }));

vi.mock("@/api/queries", () => ({
  useIntakeMessages: (outcome: unknown) => {
    state.outcomes.push(outcome);
    return {
      isPending: false,
      isError: false,
      hasNextPage: false,
      data: {
        pages: [
          {
            nextBefore: null,
            items: [
              { id: "m1", mailboxKey: "desk", sender: "pat@contoso.test", personId: "p1", subject: "Printer jammed", outcome: "Created", reason: null, workItemId: "w1", receivedAt: "2026-12-26T12:00:00Z", processedAt: "2026-12-26T12:00:05Z" },
              { id: "m2", mailboxKey: "desk", sender: null, personId: null, subject: "Hello", outcome: "Rejected", reason: "Unknown sender.", workItemId: null, receivedAt: "2026-12-26T11:00:00Z", processedAt: "2026-12-26T11:00:05Z" },
            ],
          },
        ],
      },
    };
  },
}));

describe("EmailIntakePage", () => {
  it("shows what each message became and filters by outcome", async () => {
    await renderWithRouter(<EmailIntakePage />);
    expect(await screen.findByText("Printer jammed")).toBeInTheDocument();
    expect(screen.getByText("Unknown sender.")).toBeInTheDocument();
    expect(screen.getByText("Unknown")).toBeInTheDocument();
    expect(screen.getAllByRole("link", { name: "Open the item" })).toHaveLength(1);

    await userEvent.selectOptions(screen.getByLabelText("Outcome"), "Rejected");
    expect(state.outcomes.at(-1)).toBe("Rejected");
  });
});
