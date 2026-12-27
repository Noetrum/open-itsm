import { describe, expect, it } from "vitest";
import type { CatalogItem } from "@/api/catalog";
import { buildItem, describePath, keyFromLabel, moveRow, newQuestion, newTask, removeQuestion, toInput, type ItemInput, type QuestionRow } from "./itemModel";

const row = (id: number, extra: Partial<QuestionRow> = {}): QuestionRow => ({ ...newQuestion([]), id, label: `Question ${id}`, ...extra });
const input = (questions: QuestionRow[], extra: Partial<ItemInput> = {}): ItemInput => ({ ...toInput(), key: "laptop", name: "Laptop", questions, ...extra });

const item: CatalogItem = {
  key: "laptop",
  name: "Laptop",
  summary: null,
  description: null,
  category: "hardware",
  icon: "laptop",
  typeKey: "service_request",
  assignmentGroup: { id: "g-1", key: "desk", name: "Desk" },
  priority: 2,
  approvalPolicyKey: "manager_approval",
  requiresJustification: true,
  questions: [
    { key: "model", label: "Model", type: "Choice", required: true, help: null, options: ["Standard", "Performance"], listKey: null, showWhen: null },
    { key: "why", label: "Why?", type: "Text", required: true, help: "Be brief", options: null, listKey: null, showWhen: { question: "model", anyOf: ["Performance"] } },
  ],
  tasks: [{ title: "Order it", description: null, assignmentGroupId: null }, { title: "Hand it over", description: "Together", assignmentGroupId: "g-2" }],
  order: 5,
  isActive: true,
  updatedAt: "",
};

describe("buildItem", () => {
  it("saves an unchanged item as it was", () => {
    const { name, summary, description, category, icon, typeKey, priority, approvalPolicyKey, requiresJustification, questions, tasks, order, isActive } = item;
    expect(buildItem(toInput(item))).toEqual({
      key: "laptop",
      item: { name, summary, description, category, icon, typeKey, priority, approvalPolicyKey, requiresJustification, questions, tasks, order, isActive, assignmentGroupId: "g-1" },
    });
  });

  it("follows a renamed question and drops answers that are no longer options", () => {
    const start = toInput(item);
    const [model, why] = start.questions as [QuestionRow, QuestionRow];
    const built = buildItem({ ...start, questions: [{ ...model, key: "laptop_model", options: "Performance\nTablet" }, { ...why, anyOf: ["Performance", "Standard"] }] });
    expect("item" in built && built.item.questions?.[1]?.showWhen).toEqual({ question: "laptop_model", anyOf: ["Performance"] });
  });

  it.each([
    [input([], { key: "Bad" }), /key/],
    [input([], { name: " " }), /name/],
    [input([], { tasks: [{ ...newTask([]), title: "Order it" }, newTask([])] }), /Task 2: say what/],
    [input([row(0, { label: "" })]), /Question 1: write/],
    [input([row(0, { label: "Same" }), row(1, { label: "same!" })]), /Question 2: another question/],
    [input([row(0, { type: "Choice" })]), /at least one option/],
    [input([row(0, { type: "Choice", options: "a\na" })]), /may appear once/],
    [input([row(0, { dependsOn: 1, anyOf: ["true"] }), row(1, { type: "YesNo" })]), /question above it/],
    [input([row(0), row(1, { dependsOn: 0, anyOf: ["x"] })]), /yes or no or choice/],
    [input([row(0, { type: "YesNo" }), row(1, { dependsOn: 0 })]), /choose which answers/],
  ] as [ItemInput, RegExp][])("refuses what the server would (%#)", (bad, message) => {
    const built = buildItem(bad);
    expect("error" in built && built.error).toMatch(message);
  });
});

describe("question rows", () => {
  it("makes keys from labels", () => {
    expect(keyFromLabel("Which model?")).toBe("which_model");
    expect(keyFromLabel("2nd Café desk")).toBe("nd_cafe_desk");
    expect(keyFromLabel("???")).toBe("");
  });

  it("moves within bounds and clears dependencies on a removed question", () => {
    const rows = [row(0, { type: "YesNo" }), row(1, { dependsOn: 0, anyOf: ["true"] })];
    expect(moveRow(rows, 1, -1).map((r) => r.id)).toEqual([1, 0]);
    expect(moveRow(rows, 0, -1).map((r) => r.id)).toEqual([0, 1]);
    expect(removeQuestion(rows, 0)).toEqual([row(1)]);
    expect(newQuestion(rows).id).toBe(2);
  });
});

it("names questions in server errors as people count them", () => {
  expect(describePath("questions[2]")).toBe("Question 3: ");
  expect(describePath("name")).toBe("");
});
