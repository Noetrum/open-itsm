import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { createDefaultEvaluator, deepEquals } from "../src";

// The same language-neutral vectors run by tests/Noetrum.Expressions.Tests/SharedVectorTests.cs,
// so client-side form rules and server-side enforcement can't drift apart.
const directory = join(import.meta.dirname, "..", "..", "..", "..", "spec", "expressions");

interface Vector {
  description: string;
  rule: unknown;
  data?: unknown;
  previous?: unknown;
  expected: unknown;
}

const evaluator = createDefaultEvaluator();

const files = readdirSync(directory)
  .filter((file) => file.endsWith(".json"))
  .sort();

it("finds the shared vectors", () => {
  expect(files.length).toBeGreaterThan(0);
});

for (const file of files) {
  const vectors = JSON.parse(readFileSync(join(directory, file), "utf8")) as Vector[];

  describe(file, () => {
    it.each(vectors.map((v) => [v.description, v] as const))("%s", (_, vector) => {
      const actual = evaluator.evaluate(vector.rule, { data: vector.data ?? null, previous: vector.previous });

      expect(deepEquals(vector.expected, actual), `expected ${JSON.stringify(vector.expected)} but got ${JSON.stringify(actual)}`).toBe(true);
    });
  });
}
