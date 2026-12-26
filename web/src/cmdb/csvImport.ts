import type { CiStatus } from "@/api/queries";
import type { Field } from "@/forms/formRules";

export const maxImportRows = 500;

/**
 * Parses CSV text (RFC 4180: comma-separated, double quotes around fields that contain commas, quotes or line
 * breaks, "" for a quote inside them). Blank lines are skipped. A byte-order mark at the start is ignored.
 */
export function parseCsv(text: string): string[][] {
  const rows: string[][] = [];
  let row: string[] = [];
  let field = "";
  let quoted = false;
  const input = text.startsWith("\uFEFF") ? text.slice(1) : text;

  const endField = () => {
    row.push(field);
    field = "";
  };
  const endRow = () => {
    endField();
    if (row.some((cell) => cell !== "")) rows.push(row);
    row = [];
  };

  for (let i = 0; i < input.length; i++) {
    const c = input[i];
    if (quoted) {
      if (c === '"' && input[i + 1] === '"') {
        field += '"';
        i++;
      } else if (c === '"') {
        quoted = false;
      } else {
        field += c;
      }
    } else if (c === '"' && field === "") {
      quoted = true;
    } else if (c === ",") {
      endField();
    } else if (c === "\n" || c === "\r") {
      if (c === "\r" && input[i + 1] === "\n") i++;
      endRow();
    } else {
      field += c;
    }
  }
  if (field !== "" || row.length > 0) endRow();
  return rows;
}

export type ColumnTarget = { kind: "name" | "description" | "status" } | { kind: "ext"; field: Field } | { kind: "ignored" };

const statuses: readonly CiStatus[] = ["Active", "Inactive", "Retired"];

/** What each header means: a built-in field, an extension field (by key or label, ignoring case), or nothing. */
export function mapColumns(header: readonly string[], fields: readonly Field[]): ColumnTarget[] {
  return header.map((raw) => {
    const name = raw.trim().toLowerCase();
    if (name === "name" || name === "description" || name === "status") return { kind: name };
    const key = name.startsWith("ext.") ? name.slice(4) : name;
    const field = fields.find((f) => f.key.toLowerCase() === key || f.label.toLowerCase() === key);
    return field ? { kind: "ext", field } : { kind: "ignored" };
  });
}

/** A cell's value for an extension field, in the JSON shape the server validates, or an error. Empty cells are unset. */
export function convertCell(field: Field, cell: string): { value: unknown } | { error: string } | null {
  const text = cell.trim();
  if (text === "") return null;
  const choiceKey = (part: string) => {
    const match = field.choices.find((c) => c.key.toLowerCase() === part.toLowerCase() || c.label.toLowerCase() === part.toLowerCase());
    return match?.key ?? part;
  };
  switch (field.type) {
    case "WholeNumber":
      return /^-?\d+$/.test(text) ? { value: Number(text) } : { error: `${field.label} must be a whole number.` };
    case "Number": {
      const n = Number(text);
      return text !== "" && Number.isFinite(n) ? { value: n } : { error: `${field.label} must be a number.` };
    }
    case "Boolean": {
      const lower = text.toLowerCase();
      if (["true", "yes", "y", "1"].includes(lower)) return { value: true };
      if (["false", "no", "n", "0"].includes(lower)) return { value: false };
      return { error: `${field.label} must be yes or no.` };
    }
    case "Choice":
      return { value: choiceKey(text) };
    case "MultiChoice":
      return {
        value: text
          .split(";")
          .map((p) => p.trim())
          .filter((p) => p !== "")
          .map(choiceKey),
      };
    default:
      // Text, dates and ids go as typed; the server checks their format.
      return { value: text };
  }
}

export interface ImportRow {
  typeKey: string;
  name: string;
  description: string | null;
  status: CiStatus | null;
  ownerGroupId: null;
  ext: Record<string, unknown>;
}

export interface PreparedImport {
  rows: ImportRow[];
  /** Header names that match no field and aren't imported. */
  ignored: string[];
  /** Problems found before sending, keyed like the server's (`rows[2].ext.rack`). */
  errors: Record<string, string>;
}

/** Turns parsed CSV (header first) into import rows for one type, checking what can be checked locally. */
export function prepareImport(table: readonly (readonly string[])[], typeKey: string, fields: readonly Field[]): PreparedImport | { error: string } {
  const [header, ...body] = table;
  if (!header) return { error: "The file is empty." };
  if (body.length === 0) return { error: "The file has a header row but no items." };
  if (body.length > maxImportRows) return { error: `The file has ${body.length} items; import at most ${maxImportRows} at a time.` };
  const columns = mapColumns(header, fields);
  if (!columns.some((c) => c.kind === "name")) return { error: "The file needs a name column." };

  const errors: Record<string, string> = {};
  const rows = body.map((cells, i) => {
    const row: ImportRow = { typeKey, name: "", description: null, status: null, ownerGroupId: null, ext: {} };
    columns.forEach((column, c) => {
      const cell = cells[c] ?? "";
      switch (column.kind) {
        case "name":
          row.name = cell.trim();
          break;
        case "description":
          row.description = cell.trim() === "" ? null : cell.trim();
          break;
        case "status": {
          const status = statuses.find((s) => s.toLowerCase() === cell.trim().toLowerCase());
          if (status) row.status = status;
          else if (cell.trim() !== "") errors[`rows[${i}].status`] = `Status must be ${statuses.join(", ")}.`;
          break;
        }
        case "ext": {
          const converted = convertCell(column.field, cell);
          if (converted && "error" in converted) errors[`rows[${i}].ext.${column.field.key}`] = converted.error;
          else if (converted) row.ext[column.field.key] = converted.value;
          break;
        }
        default:
          break;
      }
    });
    return row;
  });

  const ignored = header.filter((_, c) => columns[c]?.kind === "ignored");
  return { rows, ignored, errors };
}

/** "rows[3].ext.rack" → { row: 3, field: "ext.rack" }; paths that aren't about a row have row null. */
export function rowOf(path: string): { row: number | null; field: string } {
  const match = /^rows\[(\d+)\]\.?(.*)$/.exec(path);
  return match ? { row: Number(match[1]), field: match[2] ?? "" } : { row: null, field: path };
}
