import { midSentence, t } from "@/i18n/i18n";

export const scoreLabels: Readonly<Record<number, string>> = {
  1: t("Very dissatisfied"),
  2: t("Dissatisfied"),
  3: t("Neutral"),
  4: t("Satisfied"),
  5: t("Very satisfied"),
};

/** "4 of 5, satisfied" */
export function scoreText(score: number): string {
  const label = scoreLabels[score];
  return label ? t("{score} of 5, {label}", { score, label: midSentence(label) }) : t("{score} of 5", { score });
}
