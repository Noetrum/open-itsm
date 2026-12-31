const words = ["Most urgent", "High", "Normal", "Low", "Least urgent"];

/** Every priority, most urgent first, saying which end is which. */
export const priorityChoices = words.map((word, i) => ({ value: i + 1, label: `P${i + 1} – ${word}` }));
