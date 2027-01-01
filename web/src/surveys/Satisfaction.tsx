import { Link } from "@tanstack/react-router";
import { useSurveyResults, type WorkItemReport } from "@/api/queries";
import { Card } from "@/components/ui/card";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { formatDateTime } from "@/lib/dates";
import { scoreLabels, scoreText } from "./surveyModel";

const shown = 5;

/** How requesters rated resolved tickets: the average, answers per score, and the newest comments. */
export function Satisfaction({ satisfaction, coreType, days }: { satisfaction: WorkItemReport["satisfaction"]; coreType: string; days: number }) {
  const max = Math.max(1, ...satisfaction.scores.map((s) => s.count));
  return (
    <div className="grid gap-4 md:grid-cols-2">
      <Card className="grid content-start gap-3">
        <div className="flex items-baseline justify-between gap-2">
          <h2 className="font-semibold">Satisfaction</h2>
          {satisfaction.average !== null && <span className="text-lg font-semibold tabular-nums">{satisfaction.average.toFixed(1)} of 5</span>}
        </div>
        <p className="text-xs text-muted-foreground">
          {satisfaction.answers === 1 ? "1 rating" : `${satisfaction.answers} ratings`} from requesters in the last {days} days.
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
  const results = useSurveyResults(coreType, days);
  return (
    <Card className="grid content-start gap-3">
      <h2 className="font-semibold">Latest ratings</h2>
      {results.isPending ? (
        <Loading />
      ) : results.isError ? (
        <ErrorMessage onRetry={() => void results.refetch()}>{results.error.message}</ErrorMessage>
      ) : results.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">No ratings on tickets you can open.</p>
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
