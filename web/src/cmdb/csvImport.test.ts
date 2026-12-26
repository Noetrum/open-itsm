import { describe, expect, it } from "vitest";
import type { Field } from "@/forms/formRules";
import { convertCell, mapColumns, maxImportRows, parseCsv, prepareImport, rowOf } from "./csvImport";

const field = (overrides: Partial<Field> & Pick<Field, "key" | "label" | "type">): Field => ({
  description: null,
  declaredOn: "server",
  isRequired: false,
  requiredWhen: null,
  options: [],
  referenceTypeKey: null,
  maxLength: null,
  isIndexed: false,
  listKey: null,
  choices: [],
  ...overrides,
});

const fields = [
  field({ key: "rack", label: "Rack", type: "Text" }),
  field({ key: "cores", label: "CPU cores", type: "WholeNumber" }),
  field({ key: "virtual", label: "Virtual", type: "Boolean" }),
  field({ key: "tier", label: "Tier", type: "Choice", choices: [{ key: "gold", label: "Gold", isActive: true }] }),
  field({ key: "roles", label: "Roles", type: "MultiChoice", choices: [{ key: "web", label: "Web server", isActive: true }] }),
];

describe("parseCsv", () => {
  it("handles quotes, embedded commas and line breaks, CRLF, a BOM and blank lines", () => {
    expect(parseCsv('\uFEFFname,description\r\n"web, 01","Says ""hi""\nthen more"\r\n\r\ndb-01,\n')).toEqual([
      ["name", "description"],
      ["web, 01", 'Says "hi"\nthen more'],
      ["db-01", ""],
    ]);
    expect(parseCsv("a,b")).toEqual([["a", "b"]]);
    expect(parseCsv("")).toEqual([]);
  });
});

describe("mapping and converting", () => {
  it("matches headers to built-in fields, then extension fields by key or label", () => {
    expect(mapColumns(["Name", "STATUS", "ext.rack", "CPU cores", "colour"], fields).map((c) => (c.kind === "ext" ? c.field.key : c.kind))).toEqual([
      "name",
      "status",
      "rack",
      "cores",
      "ignored",
    ]);
  });

  it("converts cells to the shapes the server checks, mapping choice labels to keys", () => {
    const [rack, cores, virtual, tier, roles] = fields as [Field, Field, Field, Field, Field];
    expect(convertCell(cores, " 8 ")).toEqual({ value: 8 });
    expect(convertCell(cores, "8.5")).toEqual({ error: "CPU cores must be a whole number." });
    expect(convertCell(virtual, "Yes")).toEqual({ value: true });
    expect(convertCell(virtual, "maybe")).toEqual({ error: "Virtual must be yes or no." });
    expect(convertCell(tier, "gold")).toEqual({ value: "gold" });
    expect(convertCell(tier, "GOLD")).toEqual({ value: "gold" });
    expect(convertCell(roles, "Web server; db")).toEqual({ value: ["web", "db"] });
    expect(convertCell(rack, "  ")).toBeNull();
  });
});

describe("prepareImport", () => {
  it("builds rows for the chosen type and reports local problems by row", () => {
    const table = parseCsv("name,status,rack,cores,colour\nweb-01,active,A1,8,blue\ndb-01,Gone,,lots,\n");
    const prepared = prepareImport(table, "server", fields);
    expect("rows" in prepared && prepared.rows[0]).toEqual({ typeKey: "server", name: "web-01", description: null, status: "Active", ownerGroupId: null, ext: { rack: "A1", cores: 8 } });
    expect("rows" in prepared && prepared.ignored).toEqual(["colour"]);
    expect("rows" in prepared && prepared.errors).toEqual({ "rows[1].status": "Status must be Active, Inactive, Retired.", "rows[1].ext.cores": "CPU cores must be a whole number." });
  });

  it("refuses files without items, without a name column, or with too many rows", () => {
    expect(prepareImport([], "server", fields)).toEqual({ error: "The file is empty." });
    expect(prepareImport([["name"]], "server", fields)).toEqual({ error: "The file has a header row but no items." });
    expect(prepareImport([["rack"], ["A1"]], "server", fields)).toEqual({ error: "The file needs a name column." });
    const big = [["name"], ...Array.from({ length: maxImportRows + 1 }, (_, i) => [`n${i}`])];
    expect(prepareImport(big, "server", fields)).toEqual({ error: `The file has ${maxImportRows + 1} items; import at most ${maxImportRows} at a time.` });
  });

  it("splits server error paths into the row and the field", () => {
    expect(rowOf("rows[3].ext.rack")).toEqual({ row: 3, field: "ext.rack" });
    expect(rowOf("rows[0]")).toEqual({ row: 0, field: "" });
    expect(rowOf("rows")).toEqual({ row: null, field: "rows" });
  });
});
