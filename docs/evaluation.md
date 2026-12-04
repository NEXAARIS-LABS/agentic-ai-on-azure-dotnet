# Evaluation

This page is written by the evaluation itself. It shows the last local run of each release and model, good or bad.

The [golden set](../tests/EvaluationTests/golden-set.json) has 20 questions that the sample documents answer and 5 that they don't. Every question goes through the running app.

## Result

| Measure | v0.3.0 small | v0.3.1 local-gpu | v0.3.1 small |
|---|---|---|---|
| The search found a passage with the answer | 20 of 20 | 20 of 20 | 20 of 20 |
| The answer was correct | 19 of 20 | 20 of 20 | 20 of 20 |
| The answer was correct and cited a passage that contains it | 13 of 20 | 20 of 20 | 20 of 20 |
| As above, and the passage is in the right document | 13 of 20 | 20 of 20 | 20 of 20 |
| Correct answers with a statement that has no citation | 1 of 19 | 1 of 20 | 0 of 20 |
| Questions without an answer that were refused | 5 of 5 | 5 of 5 | 5 of 5 |
| Time for the whole answer | 8 seconds (median), 26 (longest) | 0.9 seconds (median), 117.3 (longest) | 7.7 seconds (median), 14.4 (longest) |
| Time until the citations appear | 8 seconds (median), 26 (longest) | 1.6 seconds (median), 118.1 (longest) | 15.7 seconds (median), 37.8 (longest) |

These are simple text checks. They show whether the expected words appear, not how good the writing is.

The `small` profile runs on any computer, and trades quality for portability. The `local-gpu` profile needs a graphics card with 24 GB of memory. The longest time includes loading the model.

## Settings

| Setting | v0.3.0 small | v0.3.1 local-gpu | v0.3.1 small |
|---|---|---|---|
| Date of the run | 4 December 2026 | 4 December 2026 | 4 December 2026 |
| Chat model | llama3.2:3b | gemma4:26b | llama3.2:3b |
| Embedding model | nomic-embed-text | nomic-embed-text | nomic-embed-text |
| Runs on | Processor only, 24 logical processors | NVIDIA GeForce RTX 5090 Laptop GPU, 24463 MiB | Processor only, 24 logical processors |
| Search | Meaning and keyword, best 5 chunks | Meaning and keyword, best 5 chunks | Meaning and keyword, best 5 chunks |
| Chunk length | 1200 characters, 100 overlap | 1200 characters, 100 overlap | 1200 characters, 100 overlap |
| Context limit | About 2000 tokens | About 2000 tokens | About 2000 tokens |

## What went wrong

### v0.3.0 small

- **How long do we keep CCTV recordings?** Right answer, wrong or missing citation: "We keep CCTV recordings from stations for 28 days [2]."
- **How heavy is the Badger?** Right answer, wrong or missing citation: "The Badger cargo bike weighs 38 kg [1]."
- **What should the rear tyre pressure be on a Kestrel?** Right answer, wrong or missing citation: "The rear tyre pressure for a Kestrel should be 60 psi [2]."
- **What should I wear to clean a chain?** Right answer, wrong or missing citation: "You should wear nitrile gloves and safety glasses when cleaning a chain [2]."
- **When do parts arrive if I order them on Monday?** Wrong answer: "Parts are delivered on Thursday if ordered by noon on Tuesday [1].   This was not found in the documents."
- **Can I take an electric bike on the train?** Right answer, wrong or missing citation: "No, you cannot take an electric bike on the train. Electric and cargo bikes are not allowed on local trains, except between 7 am and 9.30 am on weekdays [2]."
- **What time does Castle Gate close in winter?** Right answer, wrong or missing citation: "Castle Gate closes at 4 pm in winter [2]."
