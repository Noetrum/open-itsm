import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { act, render, renderHook, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { ReactNode } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { api } from "@/api/client";
import { useChooseListColumns, useListColumns } from "@/api/queries";
import { ColumnsMenu } from "./ColumnsMenu";
import { ciColumns } from "./listColumns";

const server = { workItems: ["number", "title"] as string[] | null, configurationItems: ["name", "ext.rack"] as string[] | null, defaults: { workItems: ["number"], configurationItems: null } };
const answer = () => Promise.resolve({ data: structuredClone(server), response: new Response() } as never);

describe("saved columns", () => {
  beforeEach(() => vi.restoreAllMocks());

  it("can't be changed before they're there, and can be asked for again", async () => {
    const refetch = vi.fn();
    const menu = (saved: { data: unknown; error: Error | null }) => (
      <QueryClientProvider client={new QueryClient()}>
        <ColumnsMenu saved={{ ...saved, refetch }} set={ciColumns} columns={["name"]} typeKeys={[]} onChange={vi.fn()} />
      </QueryClientProvider>
    );
    const { rerender } = render(menu({ data: undefined, error: null }));
    await userEvent.click(screen.getByRole("button", { name: "Columns" }));
    expect(screen.getByText("Loading…")).toBeInTheDocument();
    expect(screen.queryByLabelText("Add a column")).not.toBeInTheDocument();

    rerender(menu({ data: undefined, error: new Error("Offline") }));
    await userEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalled();
    rerender(menu({ data: server, error: null }));
    expect(screen.getByLabelText("Add a column")).toBeInTheDocument();
  });

  it("shows a choice at once, keeps the rest, and reads them again after the last of several", async () => {
    const get = vi.spyOn(api, "GET").mockImplementation(answer);
    vi.spyOn(api, "PUT").mockImplementation(((_path: string, { body }: { body: { columns: string[] } }) => {
      server.workItems = body.columns;
      return answer();
    }) as never);
    const client = new QueryClient();
    const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
    const { result } = renderHook(() => ({ saved: useListColumns(), choose: useChooseListColumns(), again: useChooseListColumns() }), { wrapper });
    await waitFor(() => expect(result.current.saved.data).toEqual(server));

    act(() => {
      result.current.choose.mutate({ list: "WorkItems", columns: ["number"] });
      result.current.again.mutate({ list: "WorkItems", columns: ["number", "priority"] });
    });
    await waitFor(() => expect(result.current.saved.data?.workItems).toEqual(["number", "priority"]));
    expect(result.current.saved.data).toMatchObject({ configurationItems: ["name", "ext.rack"], defaults: { workItems: ["number"] } });
    await waitFor(() => expect(result.current.again.isSuccess).toBe(true));
    await waitFor(() => expect(get).toHaveBeenCalledTimes(2));
    expect(result.current.saved.data?.workItems).toEqual(["number", "priority"]);
  });
});
