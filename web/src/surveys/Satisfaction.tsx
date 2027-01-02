import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useSurveyResults, type WorkItemReport } from "@/api/queries";
import { Card, CardTitle } from "@/components/ui/card";
import { Select } from "@/components/ui/input";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { plural, t } from "@/i18n/i18n";
import { formatDateTime } from "@/lib/dates";
import { oneDecimal } from "@/reports/reportModel";
import { scoreLabels, scoreText } from "./surveyModel";

const shown = 5;

/** Dissatisfied or worse. */
const lowScore = 2;

/** How requesters rated resolved tickets: the average, answers per score, and the newest comments. */
export function Satisfaction({ satisfaction, coreType, days }: { satisfaction: WorkItemReport["satisfaction"]; coreType: string; days: number }) {
  const max = Math.max(1, ...satisfaction.scores.map((s) => s.count));
  return (
    <div className="grid gap-4 md:grid-cols-2">
      <Card className="grid content-start gap-3">
        <div className="flex items-baseline justify-between gap-2">
          <CardTitle>{t("Satisfaction")}</CardTitle>
          {satisfaction.average !== null && <span className="text-lg font-semibold tabular-nums">{t("{score} of 5", { score: oneDecimal(satisfaction.average) })}</span>}
        </div>
        <p className="text-xs text-muted-foreground">
          {plural(satisfaction.answers, "{count} rating from requesters in the last {days} days.", "{count} ratings from requesters in the last {days} days.", { days })}
        </p>
        {satisfaction.answers > 0 && (
          <ul className="grid gap-2">
            {[...satisfaction.scores].reverse().map((s) => (
              <li key={s.key} className="grid grid-cols-[9rem_1fr_3rem] items-center gap-2 text-sm">
                <span className="truncate">
                  {s.key} {scoreLabels[Number(s.key)]}
                </span>
                <span className="h-2.5 rounded-r bg-muted" aria-hidden="true">
                  <span className="block h-full rounded-r bg-series-1" style={{ width: `${(s.count / max) * 100}%` }} />
                </span>
                <span className="text-right tabular-nums">{s.count}</span>
              </li>
            ))}
          </ul>
        )}
      </Card>
      <LatestRatings coreType={coreType} days={days} />
    </div>
  );
}

function LatestRatings({ coreType, days }: { coreType: string; days: number }) {
  const [onlyLow, setOnlyLow] = useState(false);
  const results = useSurveyResults(coreType, days, onlyLow ? lowScore : undefined);
  return (
    <Card className="grid content-start gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <CardTitle>{t("Latest ratings")}</CardTitle>
        <Select aria-label={t("Which ratings")} className="w-fit" value={onlyLow ? "low" : ""} onChange={(e) => setOnlyLow(e.target.value === "low")}>
          <option value="">{t("All ratings")}</option>
          <option value="low">{t("Only low ones (1 and 2)")}</option>
        </Select>
      </div>
      {results.isPending ? (
        <Loading />
      ) : results.isError ? (
        <ErrorMessage onRetry={() => void results.refetch()}>{results.error.message}</ErrorMessage>
      ) : results.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">{onlyLow ? t("No low ratings on tickets you can open.") : t("No ratings on tickets you can open.")}</p>
      ) : (
        <ul className="grid gap-3">
          {results.data.slice(0, shown).map((r) => (
            <li key={r.workItemId} className="grid gap-0.5 text-sm">
              <div className="flex flex-wrap items-baseline justify-between gap-x-2">
                <Link to="/work-items/$id" params={{ id: r.workItemId }} className="min-w-0 break-words text-primary underline-offset-4 hover:underline">
                  {r.number} {r.title}
                </Link>
                <span>{scoreText(r.score)}</span>
              </div>
              {r.comment && <p className="line-clamp-3 break-words">{r.comment}</p>}
              <p className="text-xs text-muted-foreground">{formatDateTime(r.answeredAt)}</p>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
