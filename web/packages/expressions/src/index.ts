import { JsonLogicEvaluator, type Operator } from "./evaluator";
import { changeTrackingOperators } from "./operators/changeTracking";
import { standardOperators } from "./operators/standard";

export { resolvePath } from "./dataPath";
export { JsonLogicError, JsonLogicEvaluator, type EvaluationContext, type Operator } from "./evaluator";
export { changeTrackingOperators } from "./operators/changeTracking";
export { standardOperators } from "./operators/standard";
export * from "./semantics";

/** Standard JSON Logic operators plus `changed` and `previous`, matching `JsonLogicEvaluator.CreateDefault()` in C#. */
export function createDefaultEvaluator(): JsonLogicEvaluator {
  return new JsonLogicEvaluator(new Map<string, Operator>([...standardOperators, ...changeTrackingOperators]));
}
