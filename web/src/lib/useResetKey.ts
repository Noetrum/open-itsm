import { useState } from "react";

/**
 * A key that changes when `value` changes from outside, to restart a component that keeps its own draft of it. Call
 * the returned function with each value the component itself is about to set, so its own changes don't restart it.
 */
export function useResetKey(value: string): [key: number, expect: (own: string) => void] {
  const [state, setState] = useState<{ key: number; shown: string; own?: string }>({ key: 0, shown: value });
  if (value !== state.shown) setState({ key: value === state.own ? state.key : state.key + 1, shown: value });
  return [state.key, (own) => setState((s) => ({ ...s, own }))];
}
