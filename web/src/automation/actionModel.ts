import type { Schemas } from "@/api/client";
import { t } from "@/i18n/i18n";

export type AutomationAction = Schemas["AutomationActionDto"];
export type ActionKind = Schemas["ActionKind"];
export type NotifyRecipient = Schemas["NotifyRecipient"];
export type WebhookTarget = Schemas["WebhookTarget"];

export const actionKinds: readonly { kind: ActionKind; label: string }[] = [
  { kind: "SetFields", label: t("Set fields") },
  { kind: "Assign", label: t("Assign") },
  { kind: "SetStatus", label: t("Set status") },
  { kind: "CreateWorkItem", label: t("Create work item") },
  { kind: "AddNote", label: t("Add note") },
  { kind: "Notify", label: t("Notify") },
  { kind: "CallWebhook", label: t("Call webhook") },
];

export const notifyRecipients: readonly { value: NotifyRecipient; label: string }[] = [
  { value: "Requester", label: t("Requester") },
  { value: "Assignee", label: t("Assignee") },
  { value: "AssignmentGroup", label: t("Assignment group members") },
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
    return { error: t("Starts like JSON but isn't a valid expression or quoted text.") };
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
  return { error: t("{what} must be a JSON object.", { what }) };
}

/** A "Set fields" action's assignments, from JSON text. */
export const parseAssignments = (text: string) => parseObject(text, t("Assignments"));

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
      if (draft.waiting !== "") return { error: t("{field} needs a value. Fill it in or remove the field.", { field: draft.waiting }) };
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
      if ("error" in title) return { error: t("Title: {error}", { error: title.error }) };
      const description = parseValueOrExpression(draft.description);
      if ("error" in description) return { error: t("Description: {error}", { error: description.error }) };
      const ext = parseObject(draft.ext, t("Extension fields"));
      if ("error" in ext) return ext;
      const priority = draft.priority.trim() === "" ? null : Number(draft.priority);
      if (priority !== null && !Number.isInteger(priority)) return { error: t("Priority must be a whole number.") };
      return { action: { kind: "CreateWorkItem", typeKey: orNull(draft.typeKey), title: title.value, description: description.value, priority, ext: ext.value } };
    }
    case "AddNote": {
      const body = parseValueOrExpression(draft.body);
      if ("error" in body) return { error: t("Note: {error}", { error: body.error }) };
      return { action: { kind: "AddNote", body: body.value, visibility: orNull(draft.visibility) } };
    }
    case "Notify": {
      const message = parseValueOrExpression(draft.message);
      if ("error" in message) return { error: t("Message: {error}", { error: message.error }) };
      return { action: { kind: "Notify", recipients: draft.recipients, message: message.value } };
    }
    case "CallWebhook":
      return { action: { kind: "CallWebhook", webhookId: orNull(draft.webhookId) } };
    default:
      return { error: t("Unknown action kind '{kind}'.", { kind: String(draft.kind) }) };
  }
}
