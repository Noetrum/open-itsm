import { FormActions } from "@/forms/FormActions";
import { FormAlert } from "@/forms/FormAlert";
import { invalidProps } from "@/forms/invalidProps";
import { useState, type FormEvent } from "react";
import type { CatalogOffer, SubmitCatalogRequest } from "@/api/catalog";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/input";
import { FormRow } from "@/forms/FormRow";
import { PersonPicker, type PickedPerson } from "@/workItems/PersonPicker";
import { buildRequest, visibleQuestions, type Drafts } from "./catalogModel";
import { QuestionInput } from "./QuestionInput";
import { t } from "@/i18n/i18n";

interface Props {
  offer: CatalogOffer;
  canReadPeople: boolean;
  submitting: boolean;
  serverErrors: Readonly<Record<string, string>>;
  onSubmit: (request: SubmitCatalogRequest) => void;
}

/** A catalog item's questions, showing each one only when earlier answers call for it. */
export function CatalogRequestForm({ offer, canReadPeople, submitting, serverErrors, onSubmit }: Props) {
  const [drafts, setDrafts] = useState<Drafts>({});
  const [requestedFor, setRequestedFor] = useState<PickedPerson | null>(null);
  const [justification, setJustification] = useState("");
  const [problems, setProblems] = useState<Record<string, string>>({});
  const errors: Readonly<Record<string, string>> = { ...serverErrors, ...problems };
  const shown = visibleQuestions(offer.questions, drafts);
  const placed = new Set(["businessJustification", "requestedForId", ...shown.map((q) => `answers.${q.key}`)]);
  // Whatever has no input to sit next to, such as nobody being able to approve.
  const general = Object.entries(errors).filter(([path]) => !placed.has(path) && !(path === "requestedForId" && !canReadPeople));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    const built = buildRequest(offer, { drafts, requestedFor, justification });
    setProblems("errors" in built ? built.errors : {});
    if ("request" in built) onSubmit(built.request);
  };

  return (
    <form className="grid gap-4" onSubmit={submit} noValidate>
      {canReadPeople && (
        <FormRow id="requested-for" label={t("Who is it for?")} hint={t("Leave empty if it's for you.")} message={errors.requestedForId}>
          <PersonPicker id="requested-for" value={requestedFor} invalid={errors.requestedForId !== undefined} onChange={setRequestedFor} />
        </FormRow>
      )}
      {shown.map((q) => {
        const message = errors[`answers.${q.key}`];
        return (
          <FormRow key={q.key} id={`question-${q.key}`} label={q.label} hint={q.help} required={q.required} message={message}>
            <QuestionInput
              id={`question-${q.key}`}
              question={q}
              value={drafts[q.key]}
              invalid={message !== undefined}
              canReadPeople={canReadPeople}
              onChange={(value) => setDrafts({ ...drafts, [q.key]: value })}
            />
          </FormRow>
        );
      })}
      <FormRow
        id="justification"
        label={offer.requiresJustification ? t("Why do you need it?") : t("Anything to add?")}
        hint={offer.needsApproval ? t("The approver sees this.") : undefined}
        required={offer.requiresJustification}
        message={errors.businessJustification}
      >
        <Textarea id="justification" value={justification} aria-required={offer.requiresJustification || undefined} {...invalidProps("justification", errors.businessJustification)} onChange={(e) => setJustification(e.target.value)} />
      </FormRow>
      {general.length > 0 && (
        <FormAlert>
          {general.map(([path, message]) => (
            <p key={path}>{message}</p>
          ))}
        </FormAlert>
      )}
      <FormActions>
        <Button type="submit" disabled={submitting}>
          {submitting ? t("Sending…") : t("Submit request")}
        </Button>
      </FormActions>
    </form>
  );
}
