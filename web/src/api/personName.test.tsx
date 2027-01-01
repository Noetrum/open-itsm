import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { describe, expect, it, vi } from "vitest";
import { canonicalId } from "./canonicalId";
import { api } from "./client";
import { usePersonName } from "./queries";

const id = "0190f0a0-0000-7000-8000-00000000000a";

describe("usePersonName", () => {
  it.each([id, id.toUpperCase(), id.replaceAll("-", ""), `{${id.toUpperCase()}}`])("finds the name however the id is written: %s", async (written) => {
    const get = vi.spyOn(api, "GET").mockResolvedValue({ data: [{ id, displayName: "Priya Patel" }], response: new Response() } as never);
    const client = new QueryClient();
    const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
    const { result } = renderHook(() => usePersonName(written), { wrapper });
    await waitFor(() => expect(result.current).toBe("Priya Patel"));
    expect(get).toHaveBeenLastCalledWith("/api/v1/people/names", { params: { query: { id: [id] } } });
  });

  it("leaves text that isn't an id alone", () => expect(canonicalId("Priya")).toBe("Priya"));
});
