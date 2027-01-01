import { t } from "@/i18n/i18n";


const words = [t("Most urgent|priority"), t("High|priority"), t("Normal|priority"), t("Low|priority"), t("Least urgent|priority")];

/** Every priority, most urgent first, saying which end is which. */
export const priorityChoices = words.map((word, i) => ({ value: i + 1, label: `P${i + 1} – ${word}` }));
