import { isTruthy } from "./semantics";

/**
 * The data an expression is evaluated against. `previous` is the record before the pending change,
 * used by `changed` and `previous`; omit it when creating a record.
 */
export interface EvaluationContext {
  readonly data: unknown;
  readonly previous?: unknown;
}

export type Operator = (evaluator: JsonLogicEvaluator, args: readonly unknown[], context: EvaluationContext) => unknown;

export class JsonLogicError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "JsonLogicError";
  }
}

/** Evaluates JSON Logic rules (https://jsonlogic.com) plus Noetrum operators. Mirrors the C# `JsonLogicEvaluator`. */
export class JsonLogicEvaluator {
  readonly #operators: ReadonlyMap<string, Operator>;

  constructor(operators: ReadonlyMap<string, Operator>) {
    this.#operators = new Map(operators);
  }

  get operatorNames(): string[] {
    return [...this.#operators.keys()];
  }

  evaluate(rule: unknown, context: EvaluationContext): unknown {
    if (Array.isArray(rule)) return rule.map((item) => this.evaluate(item, context));

    const operation = getOperation(rule);
    // Literals (and objects that aren't a single-key operation) evaluate to themselves.
    if (operation === undefined) return rule === undefined ? null : structuredClone(rule);

    const op = this.#operators.get(operation.name);
    if (op === undefined) throw new JsonLogicError(`Unrecognized operation '${operation.name}'.`);
    return op(this, operation.args, context);
  }

  isTruthy(rule: unknown, context: EvaluationContext): boolean {
    return isTruthy(this.evaluate(rule, context));
  }

  /** Every operator name used in `rule` that this evaluator doesn't know, sorted. */
  findUnknownOperators(rule: unknown): string[] {
    const unknown = new Set<string>();
    const walk = (node: unknown): void => {
      if (Array.isArray(node)) {
        node.forEach(walk);
        return;
      }
      const operation = getOperation(node);
      if (operation === undefined) return;
      if (!this.#operators.has(operation.name)) unknown.add(operation.name);
      operation.args.forEach(walk);
    };
    walk(rule);
    return [...unknown].sort();
  }
}

/** For the scope of an array iteration: the item has no prior state. */
export function forItem(item: unknown): EvaluationContext {
  return { data: item, previous: undefined };
}

function getOperation(rule: unknown): { name: string; args: readonly unknown[] } | undefined {
  if (rule === null || typeof rule !== "object" || Array.isArray(rule)) return undefined;
  const keys = Object.keys(rule);
  if (keys.length !== 1) return undefined;
  const name = keys[0];
  const value = (rule as Record<string, unknown>)[name];
  return { name, args: Array.isArray(value) ? value : [value] };
}
