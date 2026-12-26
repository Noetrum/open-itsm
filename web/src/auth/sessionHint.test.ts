import { describe, expect, it } from "vitest";
import { hasSessionHint, setSessionHint } from "./sessionHint";

function memoryStorage(): Storage {
  const values = new Map<string, string>();
  return {
    get length() {
      return values.size;
    },
    clear: () => values.clear(),
    getItem: (k) => values.get(k) ?? null,
    key: (i) => [...values.keys()][i] ?? null,
    removeItem: (k) => void values.delete(k),
    setItem: (k, v) => void values.set(k, v),
  };
}

function throwingStorage(): Storage {
  const fail = () => {
    throw new Error("disabled");
  };
  return { length: 0, clear: fail, getItem: fail, key: fail, removeItem: fail, setItem: fail };
}

describe("session hint", () => {
  it("is absent until a sign-in is remembered", () => {
    const storage = memoryStorage();
    expect(hasSessionHint(storage)).toBe(false);
    setSessionHint(true, storage);
    expect(hasSessionHint(storage)).toBe(true);
  });

  it("is cleared on sign-out", () => {
    const storage = memoryStorage();
    setSessionHint(true, storage);
    setSessionHint(false, storage);
    expect(hasSessionHint(storage)).toBe(false);
  });

  it("falls back to trying silent sign-in when storage is unavailable", () => {
    const storage = throwingStorage();
    expect(() => setSessionHint(true, storage)).not.toThrow();
    expect(hasSessionHint(storage)).toBe(true);
  });
});
