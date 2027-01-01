import { useState, type FormEvent } from "react";
import { fieldErrors } from "@/api/problems";
import { useAnswerSurvey, useWorkItemSurvey, type WorkItemSurvey as Survey } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { formatDateTime } from "@/lib/dates";
import { scoreLabels, scoreText } from "./surveyModel";
import { t } from "@/i18n/i18n";

const scores = [1, 2, 3, 4, 5];

function SurveyForm({ workItemId, answer, onDone }: { workItemId: string; answer: Survey["answer"]; onDone: () => void }) {
  const send = useAnswerSurvey(workItemId);
  const [score, setScore] = useState(answer?.score);
  const [comment, setComment] = useState(answer?.comment ?? "");
  const errors = fieldErrors(send.error);
  const error = errors.score ?? errors.comment ?? send.error?.message;

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (score === undefined || send.isPending) return;
    send.mutate({ score, comment: comment.trim() === "" ? null : comment }, { onSuccess: onDone });
  };

  return (
    <form onSubmit={submit} className="grid gap-3" aria-label={t("Rate this ticket")}>
      <fieldset className="grid gap-2">
        <legend className="mb-2 text-sm">{t("How satisfied are you with how this was handled?")}</legend>
        <div className="flex gap-1">
          {scores.map((option) => (
            <label
              key={option}
              title={scoreLabels[option]}
              className="grid h-10 flex-1 cursor-pointer place-items-center rounded-md border text-sm tabular-nums hover:bg-muted has-checked:border-primary has-checked:bg-primary has-checked:font-semibold has-checked:text-primary-foreground has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-primary"
            >
              <input type="radio" name="score" value={option} className="sr-only" aria-label={`${option}, ${scoreLabels[option]}`} checked={score === option} onChange={() => setScore(option)} />
              <span aria-hidden="true">{option}</span>
            </label>
          ))}
        </div>
        <div className="flex justify-between text-xs text-muted-foreground" aria-hidden="true">
          <span>{scoreLabels[1]}</span>
          <span>{scoreLabels[5]}</span>
        </div>
      </fieldset>
      <div className="grid gap-1.5">
        <Label htmlFor="survey-comment">{t("Comment (optional)")}</Label>
        <Textarea id="survey-comment" rows={3} maxLength={2000} value={comment} aria-describedby="survey-audience" onChange={(event) => setComment(event.target.value)} />
        <p id="survey-audience" className="text-xs text-muted-foreground">
          {t("The staff who handle this ticket can see your rating and comment.")}
        </p>
      </div>
      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}
      <div className="flex gap-2">
        <Button type="submit" size="sm" disabled={score === undefined || send.isPending}>
          {send.isPending ? t("Sending…") : t("Send")}
        </Button>
        {answer && (
          <Button type="button" size="sm" variant="outline" onClick={onDone}>
            {t("Cancel")}
          </Button>
        )}
      </div>
    </form>
  );
}

/** Asks the requester how a resolved ticket was handled, and shows the answer to them and the staff. Nothing when there's neither. */
export function WorkItemSurvey({ workItemId }: { workItemId: string }) {
  const survey = useWorkItemSurvey(workItemId);
  const [changing, setChanging] = useState(false);
  if (!survey.data || (!survey.data.canAnswer && !survey.data.answer)) return null;
  const { canAnswer, answerUntil, answer } = survey.data;

  return (
    <Card className="grid gap-3">
      <h2 className="font-semibold">{t("Satisfaction")}</h2>
      {canAnswer && (!answer || changing) ? (
        <SurveyForm workItemId={workItemId} answer={answer} onDone={() => setChanging(false)} />
      ) : (
        answer && (
          <>
            <p className="text-sm font-medium">{scoreText(answer.score)}</p>
            {answer.comment && <p className="text-sm break-words whitespace-pre-wrap">{answer.comment}</p>}
            <p className="text-xs text-muted-foreground">
              {canAnswer && answerUntil
                ? t("Rated {when}. You can change it until {until}.", { when: formatDateTime(answer.answeredAt), until: formatDateTime(answerUntil) })
                : t("Rated {when}", { when: formatDateTime(answer.answeredAt) })}
            </p>
            {canAnswer && (
              <Button size="sm" variant="outline" className="w-fit" onClick={() => setChanging(true)}>
                {t("Change")}
              </Button>
            )}
          </>
        )
      )}
    </Card>
  );
}
