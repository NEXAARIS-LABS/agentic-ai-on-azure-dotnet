# Evaluation

This page is written by the evaluation itself. It shows the last local run, good or bad.

The [golden set](../tests/EvaluationTests/golden-set.json) has 20 questions that the sample documents answer and 5 that they don't. Every question goes through the running app.

## Result

| Measure | Result |
|---|---|
| The search found a passage with the answer | 20 of 20 |
| The answer was correct | 19 of 20 |
| The answer was correct and cited a passage that contains it | 12 of 20 |
| Statements with a citation, in correct answers | 20 of 21 |
| Questions without an answer that were refused | 5 of 5 |
| Time for a whole reply | 7 seconds (median), 15 seconds (longest) |

These are simple text checks. They show whether the expected words appear, not how good the writing is.

## Settings

| Setting | Value |
|---|---|
| Date | 4 December 2026 |
| Chat model | llama3.2:3b |
| Embedding model | nomic-embed-text |
| Search | Meaning and keyword, best 5 chunks |
| Chunk length | 1200 characters, 100 overlap |
| Context limit | About 2000 tokens |
| Computer | X64, 24 logical processors, models run without a GPU |

## What went wrong

- **How long do we keep CCTV recordings?** Right answer, wrong or missing citation: "We keep CCTV recordings from stations for 28 days [2]."
- **How heavy is the Badger?** Right answer, wrong or missing citation: "The Badger cargo bike weighs 38 kg [1]."
- **What should the rear tyre pressure be on a Kestrel?** Right answer, wrong or missing citation: "The rear tyre pressure for a Kestrel should be 60 psi [2]."
- **What should I wear to clean a chain?** Right answer, wrong or missing citation: "You should wear nitrile gloves and safety glasses when cleaning a chain [2]."
- **When do parts arrive if I order them on Monday?** Wrong answer: "Parts are delivered on Thursday if ordered by noon on Tuesday [1].   This was not found in the documents."
- **How much does it cost to hire a Kestrel for a week?** Right answer, wrong or missing citation: "The cost to hire a Kestrel for a week is £150 [5]."
- **Can I take an electric bike on the train?** Right answer, wrong or missing citation: "No, you cannot take an electric bike on the train. Electric and cargo bikes are not allowed on local trains, except between 7 am and 9.30 am on weekdays [2]."
- **What time does Castle Gate close in winter?** Right answer, wrong or missing citation: "Castle Gate closes at 4 pm in winter [2]."
