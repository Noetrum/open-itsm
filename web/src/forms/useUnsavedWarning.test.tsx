import { act, render, screen } from "@testing-library/react";
import { createMemoryHistory, createRootRoute, createRoute, createRouter, Outlet, RouterProvider } from "@tanstack/react-router";
import { expect, it, vi } from "vitest";
import * as confirms from "@/components/ui/confirm";
import { useUnsavedWarning } from "./useUnsavedWarning";

function Editor({ dirty }: { dirty: boolean }) {
  useUnsavedWarning(dirty);
  return <p>editor</p>;
}

async function open(dirty: boolean) {
  const root = createRootRoute({ component: Outlet });
  const edit = createRoute({ getParentRoute: () => root, path: "/", component: () => <Editor dirty={dirty} /> });
  const other = createRoute({ getParentRoute: () => root, path: "/other", component: () => <p>other</p> });
  const router = createRouter({ routeTree: root.addChildren([edit, other]), history: createMemoryHistory({ initialEntries: ["/"] }) });
  render(<RouterProvider router={router as never} />);
  await screen.findByText("editor");
  return (ignoreBlocker = false) => act(async () => void router.navigate({ href: "/other", ignoreBlocker }));
}

it("stays when asked to, and leaves when told to", async () => {
  const ask = vi.spyOn(confirms, "confirmAction").mockResolvedValueOnce(false).mockResolvedValueOnce(true);
  const leave = await open(true);
  await leave();
  expect(screen.getByText("editor")).toBeInTheDocument();
  await leave();
  expect(await screen.findByText("other")).toBeInTheDocument();
  expect(ask).toHaveBeenCalledTimes(2);
});

it("doesn't ask without changes, or after saving", async () => {
  const ask = vi.spyOn(confirms, "confirmAction");
  await (await open(false))();
  expect(await screen.findByText("other")).toBeInTheDocument();
  await (await open(true))(true);
  expect(await screen.findAllByText("other")).toHaveLength(2);
  expect(ask).not.toHaveBeenCalled();
});
