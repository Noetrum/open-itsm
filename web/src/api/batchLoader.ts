interface Waiting<T> {
  resolve: (value: T | null) => void;
  reject: (reason: unknown) => void;
}

/**
 * Loads things by id, at most `size` per request. Calls made in the same turn, such as those of all the cells a list renders,
 * go together. An id the answer doesn't have resolves to null.
 */
export function createBatchLoader<T>(size: number, load: (ids: readonly string[]) => Promise<ReadonlyMap<string, T | null>>): (id: string) => Promise<T | null> {
  let waiting = new Map<string, Waiting<T>[]>();

  async function send(batch: readonly (readonly [string, Waiting<T>[]])[]) {
    try {
      const found = await load(batch.map(([id]) => id));
      for (const [id, calls] of batch) calls.forEach((c) => c.resolve(found.get(id) ?? null));
    } catch (error) {
      for (const [, calls] of batch) calls.forEach((c) => c.reject(error));
    }
  }

  function sendAll() {
    const all = [...waiting];
    waiting = new Map();
    for (let at = 0; at < all.length; at += size) void send(all.slice(at, at + size));
  }

  return (id) =>
    new Promise((resolve, reject) => {
      if (waiting.size === 0) setTimeout(sendAll);
      waiting.set(id, [...(waiting.get(id) ?? []), { resolve, reject }]);
    });
}
