import { createRootRoute, createRoute, createRouter, redirect } from "@tanstack/react-router";
import { NewWorkItemPage } from "./NewWorkItemPage";
import { RootLayout } from "./RootLayout";
import { WorkItemsPage } from "./WorkItemsPage";

const rootRoute = createRootRoute({ component: RootLayout });

const indexRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/",
  beforeLoad: () => {
    throw redirect({ to: "/work-items" });
  },
});

const workItemsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/work-items", component: WorkItemsPage });

const typeKeyPattern = /^[a-z][a-z0-9_]{0,63}$/;

const newWorkItemRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/work-items/new",
  validateSearch: (search: Record<string, unknown>): { type: string } => ({
    type: typeof search.type === "string" && typeKeyPattern.test(search.type) ? search.type : "incident",
  }),
  component: function NewWorkItemRoute() {
    const { type } = newWorkItemRoute.useSearch();
    return <NewWorkItemPage typeKey={type} />;
  },
});

export const router = createRouter({ routeTree: rootRoute.addChildren([indexRoute, workItemsRoute, newWorkItemRoute]) });

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router;
  }
}
