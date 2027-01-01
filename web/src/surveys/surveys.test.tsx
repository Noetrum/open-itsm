import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { WorkItemSurvey as Survey } from "@/api/queries";
import { WorkItemSurvey } from "./WorkItemSurvey";

const { send, state } = vi.hoisted(() => ({ send: vi.fn(), state: { survey: undefined as unknown, error: null as null | Error } }));

vi.mock("@/api/queries", () => ({
  useWorkItemSurvey: () => ({ data: state.survey }),
  useAnswerSurvey: () => ({ mutate: send, isPending: false, error: state.error }),
}));

const show = (survey: Survey) => {
  state.survey = survey;
  return render(<WorkItemSurvey workItemId="i-1" />);
};

const given = { score: 4, comment: "Quick", answeredAt: "2026-12-30T10:00:00Z" };

describe("WorkItemSurvey", () => {
  beforeEach(() => {
    send.mockReset();
    state.error = null;
  });

  it("shows nothing when there's nothing to ask or show", () => {
    expect(show({ canAnswer: false, answerUntil: null, answer: null }).container).toBeEmptyDOMElement();
  });

  it("sends a score with an optional comment, and needs the score", async () => {
    show({ canAnswer: true, answerUntil: "2027-01-10T10:00:00Z", answer: null });
    expect(screen.getByRole("button", { name: "Send" })).toBeDisabled();
    await userEvent.click(screen.getByRole("radio", { name: "2, Dissatisfied" }));
    await userEvent.click(screen.getByRole("button", { name: "Send" }));
    expect(send.mock.lastCall?.[0]).toEqual({ score: 2, comment: null });
    await userEvent.type(screen.getByLabelText("Comment (optional)"), "Slow");
    await userEvent.click(screen.getByRole("button", { name: "Send" }));
    expect(send.mock.lastCall?.[0]).toEqual({ score: 2, comment: "Slow" });
  });

  it("lets the requester change an answer while they can, and says why it was refused", async () => {
    show({ canAnswer: true, answerUntil: "2027-01-10T10:00:00Z", answer: given });
    expect(screen.getByText("4 of 5, satisfied")).toBeInTheDocument();
    state.error = new Error("This work item can't be rated now.");
    await userEvent.click(screen.getByRole("button", { name: "Change" }));
    expect(screen.getByRole("radio", { name: "4, Satisfied" })).toBeChecked();
    expect(screen.getByLabelText("Comment (optional)")).toHaveValue("Quick");
    expect(screen.getByRole("alert")).toHaveTextContent("This work item can't be rated now.");
    await userEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(screen.getByText("Quick")).toBeInTheDocument();
  });

  it("only shows the answer to others", () => {
    show({ canAnswer: false, answerUntil: null, answer: given });
    expect(screen.getByText("Quick")).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });
});
