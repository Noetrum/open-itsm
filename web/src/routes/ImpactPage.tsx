import { Link } from "@tanstack/react-router";
import { useState, type ReactNode } from "react";
import { useConfigurationItem, useItemImpact, useWorkItem, useWorkItemImpact, type Impact, type ImpactDirection } from "@/api/queries";
import { Card } from "@/components/ui/card";
import { Select } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { ImpactMap } from "@/cmdb/ImpactMap";
import { HelpLink } from "@/help/HelpLink";
import { plural, t } from "@/i18n/i18n";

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
            {t("Impact map")} <HelpLink topic="impactMap" />
          </>
        }
        description={of}
      />
      <Card className="grid gap-3">
        <Select aria-label={t("Show")} className="w-fit" value={direction} onChange={(e) => onDirection(e.target.value as ImpactDirection)}>
          <option value="Affects">{t("What an outage or change would affect")}</option>
          <option value="Needs">{t("What it needs to work")}</option>
        </Select>
        {impact.isError ? (
          <ErrorMessage onRetry={() => void impact.refetch()}>{impact.error?.message}</ErrorMessage>
        ) : !data ? (
          <Loading rows={6} />
        ) : data.items.length === 0 ? (
          <p className="text-sm text-muted-foreground">{t("No configuration items are linked to this ticket.")}</p>
        ) : (
          <>
            <p role="status" className="text-sm text-muted-foreground">
              {others === 0
                ? direction === "Affects"
                  ? t("No other items are recorded as depending on it.")
                  : t("It isn't recorded as depending on other items.")
                : plural(others, "{count} other item.", "{count} other items.")}
              {data.isTruncated && ` ${t("There are more than the map can show.")}`} {t("“Connected to” relationships aren't followed.")}
            </p>
            {others > 0 && <ImpactMap label={t("Impact map")} map={data} />}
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
          ← {name ?? t("Configuration item")}
        </Link>
      }
      of={name ? t("Starting from {name}.", { name }) : ""}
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
          ← {number ?? t("Ticket")}
        </Link>
      }
      of={number ? t("Starting from the configuration items linked to {number}.", { number }) : ""}
      direction={direction}
      onDirection={setDirection}
      impact={impact}
    />
  );
}
