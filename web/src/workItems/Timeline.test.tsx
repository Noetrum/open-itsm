import { render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { TimelineEntry } from "@/api/queries";
import type { Field } from "@/forms/formRules";
import { Timeline } from "./Timeline";
import { displayValue, fieldLabel } from "./timelineText";

const agent = { kind: "Person", personId: "0190f0a0-0000-7000-8000-0000000000aa", displayName: "Nina Agent", automationRule: null } as const;

const field = (key: string, label: string, type = "Text", choices: { key: string; label: string }[] = []) => ({ key, label, type, choices }) as unknown as Field;

const entries: TimelineEntry[] = [
  {
    id: "3",
    kind: "Note",
    occurredAt: "2026-12-01T12:00:00Z",
    actor: agent,
    changes: [],
    note: {
      id: "3",
      workItemId: "w",
      body: "<script>alert(1)</script>\nsecond line",
      visibility: "Internal",
      author: agent,
      createdAt: "2026-12-01T12:00:00Z",
    },
  },
  {
    id: "2",
    kind: "Changed",
    occurredAt: "2026-12-01T11:00:00Z",
    actor: agent,
    changes: [
      { field: "status", old: "new", new: "in_progress", oldDisplay: "New", newDisplay: "In progress", ruleKey: null },
      { field: "ext.severity", old: null, new: "sev1", oldDisplay: null, newDisplay: null, ruleKey: "default_severity" },
    ],
    note: null,
  },
  { id: "1", kind: "Created", occurredAt: "2026-12-01T10:00:00Z", actor: agent, changes: [], note: null },
];

vi.mock("@/api/queries", () => ({ usePerson: () => ({ data: { displayName: "Priya Patel" } }) }));

describe("Timeline", () => {
  it("shows notes as text and changes with labels and resolved names", () => {
    render(<Timeline entries={entries} fields={[field("severity", "Severity")]} />);

    const items = within(screen.getByRole("list", { name: "Timeline" })).getAllByRole("listitem");
    expect(items[0]).toHaveTextContent("added an internal note");
    expect(screen.getByText(/<script>alert\(1\)<\/script>/)).toBeInTheDocument();
    expect(document.querySelector("script")).toBeNull();

    expect(screen.getByText("In progress")).toBeInTheDocument();
    expect(screen.getByText("Severity")).toBeInTheDocument();
    expect(screen.getByText("(rule default_severity)")).toBeInTheDocument();
    expect(screen.getByText("created this")).toBeInTheDocument();
  });

  it("tucks away what a new item started with, leaving out what was empty or is said elsewhere", () => {
    const change = (field: string, value: unknown, newDisplay: string | null = null) => ({ field, old: null, new: value, oldDisplay: null, newDisplay, ruleKey: null });
    const created: TimelineEntry = {
      ...entries[2],
      changes: [change("status", "new", "New"), change("assigneeId", null), change("createdAt", "2026-12-01T10:00:00Z"), change("typeKey", "incident"), change("ext.seen_at", "2026-12-01T10:00:00+00:00")],
    };
    render(<Timeline entries={[created]} fields={[field("seen_at", "Seen at", "DateTime")]} />);
    expect(screen.getByText("Starting values").closest("details")).not.toHaveAttribute("open");
    expect(screen.getAllByRole("term").map((t) => t.textContent)).toEqual(["Status:", "Seen at:"]);
    expect(screen.queryByText(/2026-12-01T/)).not.toBeInTheDocument();
  });

  it("shows admin fields the way the page does: choices by label and people by name", () => {
    const change = (key: string, old: unknown, value: unknown) => ({ field: `ext.${key}`, old, new: value, oldDisplay: null, newDisplay: null, ruleKey: null });
    const entry: TimelineEntry = { ...entries[1], changes: [change("env", null, "prod"), change("owner", "0190f0a0-0000-7000-8000-0000000000bb", null)] };
    render(<Timeline entries={[entry]} fields={[field("env", "Environment", "Choice", [{ key: "prod", label: "Production" }]), field("owner", "Owner", "Person")]} />);
    const lines = screen.getAllByRole("listitem").map((l) => l.textContent);
    expect(lines).toContain("Environment: — → Production");
    expect(lines).toContain("Owner: Priya Patel → —");
  });

  it("skips entry kinds it doesn't know", () => {
    const future = { ...entries[2], id: "9", kind: "Linked" } as unknown as TimelineEntry;
    render(<Timeline entries={[future, entries[2]]} fields={[]} />);
    expect(screen.getAllByText("created this")).toHaveLength(1);
    expect(screen.queryByText("changed")).toBeNull();
  });

  it("says so when empty", () => {
    render(<Timeline entries={[]} fields={[]} />);
    expect(screen.getByText("Nothing has happened yet.")).toBeInTheDocument();
  });
});

describe("timeline text", () => {
  it("labels core and admin fields", () => {
    expect(fieldLabel("assigneeId", {})).toBe("Assignee");
    expect(fieldLabel("ext.severity", { severity: "Severity" })).toBe("Severity");
    expect(fieldLabel("ext.unknown", {})).toBe("unknown");
    expect(fieldLabel("somethingNew", {})).toBe("somethingNew");
  });

  it("prefers server display text and shows empty values as a dash", () => {
    expect(displayValue("0190", "Nina Agent")).toBe("Nina Agent");
    expect(displayValue(null, null)).toBe("—");
    expect(displayValue("", null)).toBe("—");
    expect(displayValue(3, null)).toBe("3");
    expect(displayValue(false, null)).toBe("No");
    expect(displayValue("2026-12-01", null)).toBe("2026-12-01");
    expect(displayValue("2026-12-01T10:00:00Z", null)).not.toContain("T10");
    expect(displayValue(["a"], null)).toBe("a");
  });
});
