import { describe, expect, it } from "vitest";
import { emptyDraft, formatValueOrExpression, fromDraft, parseValueOrExpression, toDraft, type AutomationAction } from "./actionModel";

describe("value or expression", () => {
  it.each<[unknown, string]>([
    ["Review", "Review"],
    [{ cat: ["Review: ", { var: "number" }] }, '{"cat":["Review: ",{"var":"number"}]}'],
    ["{not an expression}", '"{not an expression}"'],
    ['"quoted"', '"\\"quoted\\""'],
    [null, ""],
  ])("round-trips %j", (value, text) => {
    expect(formatValueOrExpression(value)).toBe(text);
    expect(parseValueOrExpression(text)).toEqual({ value });
  });

  it("reports broken JSON instead of treating it as text", () => {
    expect(parseValueOrExpression('{"cat": [')).toHaveProperty("error");
    expect(parseValueOrExpression("[1, 2]")).toEqual({ value: "[1, 2]" });
  });
});

describe("drafts", () => {
  it.each<AutomationAction>([
    { kind: "SetFields", assignments: { priority: 1, title: { cat: ["[URGENT] ", { var: "title" }] } } },
    { kind: "Assign", assignmentGroupId: "0197f3f0-0000-7000-8000-000000000001", assigneeId: null },
    { kind: "SetStatus", status: "in_progress" },
    { kind: "CreateWorkItem", typeKey: "task", title: { cat: ["Review: ", { var: "number" }] }, description: "Follow up", priority: 3, ext: { team: "ops" } },
    { kind: "AddNote", body: { cat: ["Escalated: ", { var: "title" }] }, visibility: "Internal" },
    { kind: "Notify", recipients: ["Requester", "AssignmentGroup"], message: "We're on it" },
    { kind: "CallWebhook", webhookId: "0197f3f0-0000-7000-8000-0000000000a1" },
  ])("round-trips $kind with only its own properties", (action) => {
    expect(fromDraft(toDraft(action))).toEqual({ action });
  });

  it("drops inputs that belong to another kind", () => {
    const draft = { ...emptyDraft("SetStatus"), status: "resolved", assignments: '{"priority": 1}', typeKey: "task" };
    expect(fromDraft(draft)).toEqual({ action: { kind: "SetStatus", status: "resolved" } });
  });

  it.each([
    [{ ...emptyDraft("SetFields"), assignments: "[1]" }, "Assignments must be a JSON object."],
    [{ ...emptyDraft("CreateWorkItem"), priority: "1.5" }, "Priority must be a whole number."],
    [{ ...emptyDraft("CreateWorkItem"), title: '{"cat"' }, "Title:"],
    [{ ...emptyDraft("CreateWorkItem"), ext: "nope" }, "Extension fields must be a JSON object."],
    [{ ...emptyDraft("AddNote"), body: '{"cat"' }, "Note:"],
    [{ ...emptyDraft("Notify"), message: '{"var"' }, "Message:"],
  ])("explains what's wrong", (draft, message) => {
    const result = fromDraft(draft);
    expect("error" in result && result.error).toContain(message);
  });
});
