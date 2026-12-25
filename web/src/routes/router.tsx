import { createRootRoute, createRoute, createRouter, redirect } from "@tanstack/react-router";
import { AutomationRulePage, NewAutomationRulePage } from "./AutomationRulePage";
import { AutomationRulesPage } from "./AutomationRulesPage";
import { NewWorkItemPage } from "./NewWorkItemPage";
import { NotificationsPage } from "./NotificationsPage";
import { RootLayout } from "./RootLayout";
import { WorkItemPage } from "./WorkItemPage";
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

const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const workItemRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/work-items/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/work-items" });
  },
  component: function WorkItemRoute() {
    const { id } = workItemRoute.useParams();
    return <WorkItemPage id={id} />;
  },
});

const notificationsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/notifications", component: NotificationsPage });

const automationRoute = createRoute({ getParentRoute: () => rootRoute, path: "/automation", component: AutomationRulesPage });

const newAutomationRuleRoute = createRoute({ getParentRoute: () => rootRoute, path: "/automation/new", component: NewAutomationRulePage });

const automationRuleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/automation/$key",
  component: function AutomationRuleRoute() {
    const { key } = automationRuleRoute.useParams();
    return <AutomationRulePage ruleKey={key} />;
  },
});

export const router = createRouter({
  routeTree: rootRoute.addChildren([indexRoute, workItemsRoute, newWorkItemRoute, workItemRoute, notificationsRoute, automationRoute, newAutomationRuleRoute, automationRuleRoute]),
});

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router;
  }
}
