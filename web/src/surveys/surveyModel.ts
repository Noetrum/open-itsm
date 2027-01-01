export const scoreLabels: Readonly<Record<number, string>> = {
  1: "Very dissatisfied",
  2: "Dissatisfied",
  3: "Neutral",
  4: "Satisfied",
  5: "Very satisfied",
};

/** "4 of 5, satisfied" */
export function scoreText(score: number): string {
  const label = scoreLabels[score];
  return label ? `${score} of 5, ${label.toLowerCase()}` : `${score} of 5`;
}
