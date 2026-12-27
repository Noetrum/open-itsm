import { Link } from "@tanstack/react-router";
import { useFulfilment, type Fulfilment, type FulfilmentStepStatus } from "@/api/catalog";
import { CatalogAnswers } from "@/catalog/CatalogAnswers";
import { Badge, type BadgeTone } from "@/components/ui/badge";
import { Card } from "@/components/ui/card";

const states: Record<FulfilmentStepStatus, { label: string; tone: BadgeTone }> = {
  Waiting: { label: "Not started", tone: "neutral" },
  Open: { label: "In progress", tone: "info" },
  Done: { label: "Done", tone: "success" },
  Cancelled: { label: "Cancelled", tone: "neutral" },
};

const linkStyle = "font-mono text-primary underline-offset-4 hover:underline";

function Steps({ steps, currentId, portal }: { steps: Fulfilment["steps"]; currentId: string; portal: boolean }) {
  return (
    <ol className="grid gap-2">
      {steps.map((step) => {
        // Values may be added later; show them as they are.
        const state = states[step.status] ?? { label: step.status, tone: "neutral" as const };
        const details = [step.assignmentGroup?.name, step.task?.assignee?.displayName].filter(Boolean).join(" · ");
        return (
          <li key={step.position} aria-current={step.task?.id === currentId ? "step" : undefined} className="flex flex-wrap items-center gap-2 rounded-md px-2 py-1 text-sm aria-[current=step]:bg-accent">
            <span className="w-5 text-right text-muted-foreground tabular-nums">{step.position}.</span>
            <span className="font-medium">{step.title}</span>
            <Badge tone={state.tone}>{state.label}</Badge>
            {!portal && step.task && step.task.id !== currentId && (
              <Link to="/work-items/$id" params={{ id: step.task.id }} className={linkStyle}>
                {step.task.number}
              </Link>
            )}
            {!portal && details && <span className="text-muted-foreground">{details}</span>}
            {!portal && step.problem && (
              <p className="basis-full pl-7 text-destructive">Its task couldn&apos;t be created: {step.problem} Correct that, then save the request to try again.</p>
            )}
          </li>
        );
      })}
    </ol>
  );
}

/**
 * How far a catalog request is. On the request: its tasks. On one of the tasks: also what was asked for, which the
 * people doing it need even when they can't open the request. Shows nothing for other work items.
 */
export function WorkItemFulfilment({ workItemId, portal = false }: { workItemId: string; portal?: boolean }) {
  const fulfilment = useFulfilment(workItemId);
  if (fulfilment.isError) {
    return (
      <p role="alert" className="text-sm text-destructive">
        The tasks couldn&apos;t be loaded: {fulfilment.error.message}
      </p>
    );
  }

  const request = fulfilment.data?.request;
  if (!fulfilment.data || !request) return null;
  const { steps } = fulfilment.data;
  const done = steps.filter((s) => s.status === "Done").length;
  const isTask = request.id !== workItemId;

  return (
    <>
      {isTask && (
        <Card className="grid gap-3">
          <h2 className="flex flex-wrap items-center gap-2 font-semibold">
            <span>Part of</span>
            {request.canRead ? (
              <Link to={portal ? "/portal/requests/$id" : "/work-items/$id"} params={{ id: request.id }} className={linkStyle}>
                {request.number}
              </Link>
            ) : (
              <span className="font-mono">{request.number}</span>
            )}
            <span>{request.title}</span>
          </h2>
          <p className="text-sm text-muted-foreground">
            Requested by {request.requester.displayName}
            {request.requestedFor && request.requestedFor.id !== request.requester.id && ` for ${request.requestedFor.displayName}`}
          </p>
          {request.businessJustification && <p className="whitespace-pre-wrap text-sm">{request.businessJustification}</p>}
          <CatalogAnswers request={request.catalogRequest} />
        </Card>
      )}
      <Card className="grid gap-3">
        <h2 className="flex flex-wrap items-center gap-2 font-semibold">
          Tasks
          <span className="text-sm font-normal text-muted-foreground">
            {done} of {steps.length} done
          </span>
        </h2>
        <Steps steps={steps} currentId={workItemId} portal={portal} />
      </Card>
    </>
  );
}
