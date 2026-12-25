import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { evaluateFormState, prepareRecord, type EngineField, type EngineRule, type JsonRecord } from "./ruleEngine";

// The same cases run by tests/Noetrum.Modules.Metadata.Tests/RuleVectorTests.cs, so what a form
// shows can't drift from what the server enforces.
const directory = join(import.meta.dirname, "..", "..", "..", "spec", "rules");

interface Vector {
  description: string;
  fields: EngineField[];
  rules: EngineRule[];
  record: JsonRecord;
  previous?: JsonRecord;
  expected: {
    record: JsonRecord;
    errors: { path: string; code: string; ruleKey: string | null }[];
    applied: string[];
    form: { required: string[]; readOnly: string[]; hidden: string[]; allowedOptions: Record<string, string[]> };
  };
}

const files = readdirSync(directory)
  .filter((file) => file.endsWith(".json"))
  .sort();

const byPathAndCode = (a: { path: string; code: string; ruleKey: string | null }, b: { path: string; code: string; ruleKey: string | null }) =>
  `${a.path}|${a.code}|${a.ruleKey ?? ""}`.localeCompare(`${b.path}|${b.code}|${b.ruleKey ?? ""}`);

it("finds the shared rule vectors", () => {
  expect(files.length).toBeGreaterThan(0);
});

for (const file of files) {
  const vectors = JSON.parse(readFileSync(join(directory, file), "utf8")) as Vector[];
  describe(file, () => {
    for (const vector of vectors) {
      it(vector.description, () => {
        const previous = vector.previous ?? null;
        const prepared = prepareRecord(vector.fields, vector.rules, vector.record, previous);
        const form = evaluateFormState(vector.fields, vector.rules, prepared.record, previous);

        expect(prepared.record).toEqual(vector.expected.record);
        expect(prepared.errors.map(({ path, code, ruleKey }) => ({ path, code, ruleKey })).sort(byPathAndCode)).toEqual(
          [...vector.expected.errors].sort(byPathAndCode),
        );
        expect(prepared.applied.map((a) => `${a.ruleKey}:${a.path}`)).toEqual(vector.expected.applied);
        expect([...form.required].sort()).toEqual(vector.expected.form.required);
        expect([...form.readOnly].sort()).toEqual(vector.expected.form.readOnly);
        expect([...form.hidden].sort()).toEqual(vector.expected.form.hidden);
        expect(Object.fromEntries(form.allowedOptions)).toEqual(vector.expected.form.allowedOptions);
      });
    }
  });
}
