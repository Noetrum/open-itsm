import { fireEvent, render, screen, within } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { CatalogItem, CatalogOffer } from "@/api/catalog";
import { renderWithRouter } from "@/test/renderWithRouter";
import { CatalogAnswers } from "./CatalogAnswers";
import { CatalogCards } from "./CatalogCards";
import { CatalogRequestForm } from "./CatalogRequestForm";
import { ItemForm } from "./ItemForm";

vi.mock("@/api/queries", () => ({ usePeopleSearch: () => ({ data: [], isPending: false, isError: false }) }));

const laptop: CatalogOffer = {
  key: "new_laptop",
  name: "New laptop",
  summary: "For new starters",
  description: null,
  category: "hardware",
  categoryLabel: "Hardware",
  icon: "laptop",
  needsApproval: true,
  requiresJustification: true,
  questions: [
    { key: "model", label: "Which model?", type: "Choice", required: true, help: null, options: [{ value: "Standard", label: "Standard" }, { value: "Performance", label: "Performance" }], showWhen: null },
    { key: "why", label: "Why performance?", type: "Text", required: true, help: null, options: [], showWhen: { question: "model", anyOf: ["Performance"] } },
    { key: "buddy", label: "Who helps?", type: "Person", required: false, help: null, options: [], showWhen: null },
  ],
};

describe("CatalogCards", () => {
  it("links each item to its form and filters as people type", async () => {
    renderWithRouter(<CatalogCards offers={[laptop, { ...laptop, key: "desk", name: "Move desk", summary: null, category: "workplace", categoryLabel: "Workplace", needsApproval: false }]} />);
    expect(await screen.findByRole("link", { name: "New laptop" })).toHaveAttribute("href", "/portal/catalog/new_laptop");
    expect(screen.getAllByText("Needs approval")).toHaveLength(1);
    fireEvent.change(screen.getByLabelText("Search the catalog"), { target: { value: "desk" } });
    expect(screen.queryByRole("link", { name: "New laptop" })).toBeNull();
    fireEvent.change(screen.getByLabelText("Search the catalog"), { target: { value: "zzz" } });
    expect(screen.getByText("Nothing in the catalog matches.")).toBeInTheDocument();
  });
});

describe("CatalogRequestForm", () => {
  const onSubmit = vi.fn();
  beforeEach(() => onSubmit.mockReset());

  it("shows dependent questions, says what's missing, then sends the answers", () => {
    render(<CatalogRequestForm offer={laptop} canReadPeople={false} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    // Without directory access people are typed, and requests are only for oneself.
    expect(screen.queryByText("Who is it for?")).toBeNull();
    expect(screen.queryByLabelText(/Why performance/)).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Submit request" }));
    expect(screen.getByText("Which model? is required.")).toBeInTheDocument();
    expect(screen.getByText("Say why you need this.")).toBeInTheDocument();
    expect(onSubmit).not.toHaveBeenCalled();

    fireEvent.change(screen.getByLabelText(/Which model/), { target: { value: "Performance" } });
    fireEvent.change(screen.getByLabelText(/Why performance/), { target: { value: "Video" } });
    fireEvent.change(screen.getByLabelText(/Who helps/), { target: { value: "Sam" } });
    fireEvent.change(screen.getByLabelText(/Why do you need it/), { target: { value: "New role" } });
    fireEvent.click(screen.getByRole("button", { name: "Submit request" }));
    expect(onSubmit).toHaveBeenCalledWith({ answers: { model: "Performance", why: "Video", buddy: "Sam" }, requestedForId: null, businessJustification: "New role" });
  });

  it("shows server errors next to their question, and others such as no approver on their own", () => {
    render(
      <CatalogRequestForm
        offer={laptop}
        canReadPeople
        submitting={false}
        serverErrors={{ "answers.model": "Which model? must be one of the options.", approval: "None is recorded for them. Ask an administrator to set their manager." }}
        onSubmit={onSubmit}
      />,
    );
    expect(screen.getByText("Who is it for?")).toBeInTheDocument();
    expect(screen.getByLabelText(/Which model/)).toHaveAccessibleDescription(/one of the options/);
    expect(screen.getByRole("alert")).toHaveTextContent("Ask an administrator to set their manager.");
  });
});

describe("CatalogAnswers", () => {
  it("shows answers as text", () => {
    render(<CatalogAnswers request={{ itemKey: "x", itemName: "X", answers: [{ key: "a", label: "Note", type: "Text", value: "<b>x</b>", text: "<b>x</b>" }] }} />);
    expect(screen.getByText("<b>x</b>")).toBeInTheDocument();
  });
});

describe("ItemForm", () => {
  const onSubmit = vi.fn();
  beforeEach(() => onSubmit.mockReset());
  const props = {
    categories: [{ key: "hardware", label: "Hardware" }],
    types: [{ key: "service_request", label: "Service Request" }],
    groups: [{ key: "g-1", label: "Service Desk" }],
    policies: [{ key: "manager_approval", label: "Manager approval" }],
    lists: [{ key: "sites", label: "Sites" }],
    submitting: false,
    serverErrors: {},
    onSubmit,
  };

  it("builds an item with a question that depends on another", () => {
    render(<ItemForm {...props} canManageApprovals={false} />);
    fireEvent.change(screen.getByLabelText(/^Name/), { target: { value: "New laptop" } });
    fireEvent.change(screen.getByPlaceholderText("new_laptop"), { target: { value: "new_laptop" } });
    fireEvent.change(screen.getByLabelText("Approval"), { target: { value: "manager_approval" } });
    const add = screen.getByRole("button", { name: "Add question" });
    fireEvent.click(add);
    fireEvent.click(add);
    const [first, second] = screen.getAllByRole("listitem").map((li) => within(li));
    if (!first || !second) throw new Error("Expected two questions");
    fireEvent.change(first.getByLabelText("Question"), { target: { value: "Temporary?" } });
    fireEvent.change(first.getByLabelText("Answer"), { target: { value: "YesNo" } });
    expect(first.getByLabelText("Key")).toHaveValue("temporary");
    fireEvent.change(second.getByLabelText("Question"), { target: { value: "Until" } });
    fireEvent.change(second.getByLabelText("Answer"), { target: { value: "Date" } });
    fireEvent.change(second.getByLabelText("Show it"), { target: { value: "0" } });
    fireEvent.click(second.getByLabelText("Yes"));
    fireEvent.click(screen.getByRole("button", { name: "Create item" }));

    expect(onSubmit).toHaveBeenCalledWith(
      "new_laptop",
      expect.objectContaining({
        name: "New laptop",
        approvalPolicyKey: "manager_approval",
        questions: [
          expect.objectContaining({ key: "temporary", type: "YesNo", showWhen: null }),
          expect.objectContaining({ key: "until", type: "Date", showWhen: { question: "temporary", anyOf: ["true"] } }),
        ],
      }),
    );
  });

  it("locks an existing approval policy for people who can't manage approvals", () => {
    const item: CatalogItem = {
      ...laptop,
      typeKey: "service_request",
      assignmentGroup: null,
      priority: 3,
      approvalPolicyKey: "manager_approval",
      questions: [], tasks: [],
      order: 0,
      isActive: true,
      updatedAt: "",
    };
    const { rerender } = render(<ItemForm {...props} initial={item} canManageApprovals={false} />);
    expect(screen.getByLabelText("Approval")).toBeDisabled();
    rerender(<ItemForm {...props} initial={item} canManageApprovals />);
    expect(screen.getByLabelText("Approval")).toBeEnabled();
  });
});
