import { Link } from "@tanstack/react-router";
import { useState, type ReactNode } from "react";
import { useConfigurationItem, useItemImpact, useWorkItem, useWorkItemImpact, type Impact, type ImpactDirection } from "@/api/queries";
import { Card } from "@/components/ui/card";
import { Select } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { ImpactMap } from "@/cmdb/ImpactMap";
import { HelpLink } from "@/help/HelpLink";

const back = "text-sm text-muted-foreground underline-offset-4 hover:underline";

interface ImpactViewProps {
  back: ReactNode;
  /** What the map starts from. */
  of: string;
  direction: ImpactDirection;
  onDirection: (direction: ImpactDirection) => void;
  impact: { isPending: boolean; isError: boolean; error: Error | null; data: Impact | undefined; refetch: () => unknown };
}

function ImpactView({ back: backLink, of, direction, onDirection, impact }: ImpactViewProps) {
  const { data } = impact;
  const others = data?.items.filter((i) => i.step > 0).length ?? 0;
  return (
    <section className="grid gap-4">
      <PageHeader
        back={backLink}
        title={
          <>
            Impact map <HelpLink topic="impactMap" />
          </>
        }
        description={of}
      />
      <Card className="grid gap-3">
        <Select aria-label="Show" className="w-fit" value={direction} onChange={(e) => onDirection(e.target.value as ImpactDirection)}>
          <option value="Affects">What an outage or change would affect</option>
          <option value="Needs">What it needs to work</option>
        </Select>
        {impact.isError ? (
          <ErrorMessage onRetry={() => void impact.refetch()}>{impact.error?.message}</ErrorMessage>
        ) : !data ? (
          <Loading rows={6} />
        ) : data.items.length === 0 ? (
          <p className="text-sm text-muted-foreground">No configuration items are linked to this ticket.</p>
        ) : (
          <>
            <p role="status" className="text-sm text-muted-foreground">
              {others === 0
                ? direction === "Affects"
                  ? "No other items are recorded as depending on it."
                  : "It isn't recorded as depending on other items."
                : `${others} other ${others === 1 ? "item" : "items"}.`}
              {data.isTruncated && " There are more than the map can show."} “Connected to” relationships aren&apos;t followed.
            </p>
            {others > 0 && <ImpactMap label="Impact map" map={data} />}
          </>
        )}
      </Card>
    </section>
  );
}

export function CiImpactPage({ id }: { id: string }) {
  const [direction, setDirection] = useState<ImpactDirection>("Affects");
  const item = useConfigurationItem(id);
  const impact = useItemImpact(id, direction);
  const name = item.data?.item.name;
  return (
    <ImpactView
      back={
        <Link to="/cmdb/$id" params={{ id }} className={back}>
          ← {name ?? "Configuration item"}
        </Link>
      }
      of={name ? `Starting from ${name}.` : ""}
      direction={direction}
      onDirection={setDirection}
      impact={impact}
    />
  );
}

export function WorkItemImpactPage({ id }: { id: string }) {
  const [direction, setDirection] = useState<ImpactDirection>("Affects");
  const workItem = useWorkItem(id);
  const impact = useWorkItemImpact(id, direction);
  const number = workItem.data?.item.number;
  return (
    <ImpactView
      back={
        <Link to="/work-items/$id" params={{ id }} className={back}>
          ← {number ?? "Ticket"}
        </Link>
      }
      of={number ? `Starting from the configuration items linked to ${number}.` : ""}
      direction={direction}
      onDirection={setDirection}
      impact={impact}
    />
  );
}
