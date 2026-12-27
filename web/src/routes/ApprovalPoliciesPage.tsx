import { Link, useNavigate } from "@tanstack/react-router";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useApprovalPolicies, useApprovalPolicy, useDeleteApprovalPolicy, useGroups, useMe, useSaveApprovalPolicy, useType, type ApprovalPolicy } from "@/api/queries";
import { PolicyForm } from "@/approvals/PolicyForm";
import { describeStage } from "@/approvals/policyModel";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";

const linkButton = "inline-flex h-9 items-center rounded-md bg-primary px-4 text-sm font-medium text-primary-foreground";

/** Groups by key for showing and choosing approvers; null when the caller can't read the directory. */
function useGroupChoices() {
  const me = useMe();
  const canReadPeople = me.data?.permissions.some((p) => p.permission === "people.read") ?? false;
  const groups = useGroups({ enabled: canReadPeople });
  const choices = canReadPeople && groups.data ? groups.data.map((g) => ({ key: g.key, label: g.name })) : null;
  return { canReadPeople, choices, names: new Map((choices ?? []).map((g) => [g.key, g.label])) };
}

/** Active values of the change_type list, from the change type's built-in field. */
function useChangeTypes() {
  const type = useType("change");
  const field = type.data?.coreFields.find((f) => f.path === "changeType");
  return { ...type, choices: (field?.choices ?? []).filter((c) => c.isActive).map((c) => ({ key: c.key, label: c.label })) };
}

export function ApprovalPoliciesPage() {
  const policies = useApprovalPolicies();
  const changeTypes = useChangeTypes();
  const { names } = useGroupChoices();
  const typeLabels = new Map(changeTypes.choices.map((c) => [c.key, c.label]));

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <div>
          <h1 className="text-xl font-semibold">Approval policies <HelpLink topic="approvalPolicies" /></h1>
          <p className="text-sm text-muted-foreground">
            Which change types and catalog requests need approval before work starts, and who gives it. Change types without an active policy, such as standard changes, need none.
          </p>
        </div>
        <Link to="/approval-policies/new" className={linkButton}>
          New policy
        </Link>
      </div>
      {policies.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : policies.isError ? (
        <p role="alert" className="text-destructive">
          {policies.error.message}
        </p>
      ) : policies.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">No approval policies. Every change and request can start without approval.</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Policy</TableHead>
              <TableHead>Covers</TableHead>
              <TableHead>Stages</TableHead>
              <TableHead>Status</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {policies.data.map((policy) => (
              <TableRow key={policy.key}>
                <TableCell>
                  <Link to="/approval-policies/$key" params={{ key: policy.key }} className="font-medium underline-offset-4 hover:underline">
                    {policy.name}
                  </Link>
                  <div className="font-mono text-xs text-muted-foreground">{policy.key}</div>
                </TableCell>
                <TableCell>
                  {policy.coreTypeKey === "service_request" ? "Catalog items that name it" : policy.changeType ? (typeLabels.get(policy.changeType) ?? policy.changeType) : "—"}
                  {/* A policy for a value that isn't (or is no longer) active in the list can't match new changes. */}
                  {policy.coreTypeKey === "change" && policy.isActive && changeTypes.data && (!policy.changeType || !typeLabels.has(policy.changeType)) && (
                    <p className="text-xs text-destructive">Not an active value of the change_type list, so new changes can't match this policy.</p>
                  )}
                </TableCell>
                <TableCell>
                  <ol className="list-decimal pl-4 text-sm">
                    {policy.stages.map((stage) => (
                      <li key={stage.key}>
                        <span className="font-medium">{stage.name}</span>
                        <span className="text-muted-foreground">: {describeStage(stage, names)}</span>
                      </li>
                    ))}
                  </ol>
                </TableCell>
                <TableCell>
                  <Badge tone={policy.isActive ? "success" : "neutral"}>{policy.isActive ? "Active" : "Inactive"}</Badge>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return "Someone else changed this policy. Reload it to see their changes, then save again.";
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}

function Editor({ existing }: { existing?: { policy: ApprovalPolicy; etag: string | undefined } }) {
  const navigate = useNavigate();
  const changeTypes = useChangeTypes();
  const groups = useGroupChoices();
  const save = useSaveApprovalPolicy();
  const remove = useDeleteApprovalPolicy();
  const general = generalError(save.error) ?? generalError(remove.error);

  if (changeTypes.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (changeTypes.isError) {
    return (
      <p role="alert" className="text-destructive">
        {changeTypes.error.message}
      </p>
    );
  }

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <h1 className="text-xl font-semibold">{existing ? existing.policy.name : "New approval policy"}</h1>
        {existing && (
          <Button
            variant="outline"
            disabled={remove.isPending}
            onClick={() => {
              if (!window.confirm(`Delete policy '${existing.policy.key}'?${existing.policy.coreTypeKey === "change" ? " Changes of its type will no longer need approval." : ""}`)) return;
              remove.mutate({ key: existing.policy.key, etag: existing.etag }, { onSuccess: () => void navigate({ to: "/approval-policies" }) });
            }}
          >
            Delete
          </Button>
        )}
      </div>
      <p className="text-sm text-muted-foreground">
        Requests already made keep the stages they started with. Saving any edit means changes approved under the earlier version need approval again before work starts; approved
        catalog requests stay approved.
      </p>
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      <Card>
        <PolicyForm
          initial={existing?.policy}
          changeTypes={changeTypes.choices}
          groups={groups.choices}
          canReadPeople={groups.canReadPeople}
          submitting={save.isPending}
          serverErrors={fieldErrors(save.error)}
          onSubmit={(request) =>
            save.mutate(
              { request, existing: existing && { etag: existing.etag } },
              { onSuccess: (policy) => void navigate({ to: "/approval-policies/$key", params: { key: policy.key } }) },
            )
          }
        />
      </Card>
    </section>
  );
}

export function NewApprovalPolicyPage() {
  return <Editor />;
}

export function ApprovalPolicyPage({ policyKey }: { policyKey: string }) {
  const policy = useApprovalPolicy(policyKey);
  if (policy.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (policy.isError) {
    return (
      <p role="alert" className="text-destructive">
        {policy.error.message}
      </p>
    );
  }
  // Keyed by ETag so a reload after a conflict starts from the saved policy.
  return <Editor key={policy.data.etag ?? policyKey} existing={policy.data} />;
}
