import type { Schemas } from "@/api/client";

export type AutomationAction = Schemas["AutomationActionDto"];
export type ActionKind = Schemas["ActionKind"];
export type NotifyRecipient = Schemas["NotifyRecipient"];
export type WebhookTarget = Schemas["WebhookTarget"];

export const actionKinds: readonly { kind: ActionKind; label: string }[] = [
  { kind: "SetFields", label: "Set fields" },
  { kind: "Assign", label: "Assign" },
  { kind: "SetStatus", label: "Set status" },
  { kind: "CreateWorkItem", label: "Create work item" },
  { kind: "AddNote", label: "Add note" },
  { kind: "Notify", label: "Notify" },
  { kind: "CallWebhook", label: "Call webhook" },
];

export const notifyRecipients: readonly { value: NotifyRecipient; label: string }[] = [
  { value: "Requester", label: "Requester" },
  { value: "Assignee", label: "Assignee" },
  { value: "AssignmentGroup", label: "Assignment group members" },
];

/** An action as the editor holds it: every input as text, so half-typed values survive re-renders. */
export interface ActionDraft {
  kind: ActionKind;
  assignments: string;
  /** The field in `assignments` still waiting for a value; empty when none is. */
  waiting: string;
  assignmentGroupId: string;
  assigneeId: string;
  status: string;
  typeKey: string;
  title: string;
  description: string;
  priority: string;
  ext: string;
  body: string;
  visibility: string;
  recipients: NotifyRecipient[];
  message: string;
  webhookId: string;
}

export function emptyDraft(kind: ActionKind): ActionDraft {
  return {
    kind,
    assignments: "",
    waiting: "",
    assignmentGroupId: "",
    assigneeId: "",
    status: "",
    typeKey: "",
    title: "",
    description: "",
    priority: "",
    ext: "",
    body: "",
    visibility: "",
    recipients: [],
    message: "",
    webhookId: "",
  };
}

/**
 * Text for a value that may be a literal or a JSON Logic expression. Expressions show as JSON; a
 * literal that itself starts with "{" is shown JSON-quoted so it reads back as text, not as an expression.
 */
export function formatValueOrExpression(value: unknown): string {
  if (value === null || value === undefined) return "";
  if (typeof value === "string") return value.trimStart().startsWith("{") || value.trimStart().startsWith('"') ? JSON.stringify(value) : value;
  return JSON.stringify(value);
}

/** The inverse of {@link formatValueOrExpression}: JSON objects and quoted strings are parsed; anything else is literal text. */
export function parseValueOrExpression(text: string): { value: unknown } | { error: string } {
  const trimmed = text.trim();
  if (trimmed === "") return { value: null };
  if (trimmed.startsWith("{") || trimmed.startsWith('"')) {
    try {
      const value: unknown = JSON.parse(trimmed);
      if (typeof value === "string" || (typeof value === "object" && value !== null && !Array.isArray(value))) return { value };
    } catch {
      // Reported below.
    }
    return { error: "Starts like JSON but isn't a valid expression or quoted text." };
  }
  return { value: text };
}

function parseObject(text: string, what: string): { value: Record<string, unknown> | null } | { error: string } {
  if (text.trim() === "") return { value: null };
  try {
    const value: unknown = JSON.parse(text);
    if (typeof value === "object" && value !== null && !Array.isArray(value)) return { value: value as Record<string, unknown> };
  } catch {
    // Reported below.
  }
  return { error: `${what} must be a JSON object.` };
}

/** A "Set fields" action's assignments, from JSON text. */
export const parseAssignments = (text: string) => parseObject(text, "Assignments");

export function toDraft(action: AutomationAction): ActionDraft {
  return {
    kind: action.kind,
    assignments: action.assignments ? JSON.stringify(action.assignments, null, 2) : "",
    waiting: "",
    assignmentGroupId: action.assignmentGroupId ?? "",
    assigneeId: action.assigneeId ?? "",
    status: action.status ?? "",
    typeKey: action.typeKey ?? "",
    title: formatValueOrExpression(action.title),
    description: formatValueOrExpression(action.description),
    priority: action.priority?.toString() ?? "",
    ext: action.ext ? JSON.stringify(action.ext, null, 2) : "",
    body: formatValueOrExpression(action.body),
    visibility: action.visibility ?? "",
    recipients: [...(action.recipients ?? [])],
    message: formatValueOrExpression(action.message),
    webhookId: action.webhookId ?? "",
  };
}

const orNull = (text: string) => (text.trim() === "" ? null : text.trim());

/** The action to send, with only the properties its kind accepts; or the first problem the editor can see. */
export function fromDraft(draft: ActionDraft): { action: AutomationAction } | { error: string } {
  switch (draft.kind) {
    case "SetFields": {
      if (draft.waiting !== "") return { error: `${draft.waiting} needs a value. Fill it in or remove the field.` };
      const assignments = parseAssignments(draft.assignments);
      if ("error" in assignments) return assignments;
      return { action: { kind: "SetFields", assignments: assignments.value } };
    }
    case "Assign":
      return { action: { kind: "Assign", assignmentGroupId: orNull(draft.assignmentGroupId), assigneeId: orNull(draft.assigneeId) } };
    case "SetStatus":
      return { action: { kind: "SetStatus", status: orNull(draft.status) } };
    case "CreateWorkItem": {
      const title = parseValueOrExpression(draft.title);
      if ("error" in title) return { error: `Title: ${title.error}` };
      const description = parseValueOrExpression(draft.description);
      if ("error" in description) return { error: `Description: ${description.error}` };
      const ext = parseObject(draft.ext, "Extension fields");
      if ("error" in ext) return ext;
      const priority = draft.priority.trim() === "" ? null : Number(draft.priority);
      if (priority !== null && !Number.isInteger(priority)) return { error: "Priority must be a whole number." };
      return { action: { kind: "CreateWorkItem", typeKey: orNull(draft.typeKey), title: title.value, description: description.value, priority, ext: ext.value } };
    }
    case "AddNote": {
      const body = parseValueOrExpression(draft.body);
      if ("error" in body) return { error: `Note: ${body.error}` };
      return { action: { kind: "AddNote", body: body.value, visibility: orNull(draft.visibility) } };
    }
    case "Notify": {
      const message = parseValueOrExpression(draft.message);
      if ("error" in message) return { error: `Message: ${message.error}` };
      return { action: { kind: "Notify", recipients: draft.recipients, message: message.value } };
    }
    case "CallWebhook":
      return { action: { kind: "CallWebhook", webhookId: orNull(draft.webhookId) } };
    default:
      return { error: `Unknown action kind '${String(draft.kind)}'.` };
  }
}
