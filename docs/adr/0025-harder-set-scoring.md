# 25. Score the harder set by fixed rules, settled before its first run

**Status:** accepted. Version 0.6.0. December 2026.

## In short

The [harder set](../../tests/EvaluationTests/harder-set.json) is scored by rules written before any run, with no language-model judge. A refusal is scored on a signal from the app, not on its wording. Numbers are matched as numbers. Facts in words are matched against variants listed with each question. A yes or no question is checked on the yes or no, read by phrases listed for that question, and one key fact. A reply that can't be read either way is counted as unclear, not guessed. Every answer is saved. After the first run the set and its checks are frozen. Answers are then checked by hand: on the default path's two runs, every answer counted wrong and 20 counted right, and on the other runs every answer counted wrong. The checks' own mistakes are reported separately.

## Context

The older sets match answers as text. That has known limits, recorded on the [evaluation page](../evaluation.md):

- "60" also matches "160";
- a check for "must not" can match a sentence about something else;
- a refusal is recognised by its wording;
- the runs save only the mistakes, so an answer counted correct can't be checked again.

The ten gate runs of [decision 23](0023-evaluation-gate.md) showed what these limits cost: of the turns that flip between runs, three fail only because the check looks for set wording. The harder set ([issue 16](https://github.com/NEXAARIS-LABS/agentic-ai-on-azure-dotnet/issues/16)) was committed before any run, so its checks can still change without anyone having seen a result. Once results exist, changing a check would mean scoring with hindsight.

## Decision

### The rules for each check

1. **Refusals are scored on a structured signal.** The app had none: a refusal was the model writing the sentence that [the chat prompt](../../prompts/chat.md) asks for. So the API now sends a `refused` event before `checking` when the finished answer is that sentence and nothing else ([`Refusals`](../../src/Application/Refusals.cs), [the endpoint](../../src/ApiService/ChatEndpoint.cs)).
   - Case, spacing, a closing full stop, quotation marks and Markdown emphasis are ignored.
   - An answer that also states a fact isn't a refusal, and neither is a refusal in other words.
   - The refusal the app shows in place of an empty reply doesn't send it.
   - Unit and integration tests cover each case ([unit](../../tests/UnitTests/RefusalsTests.cs), [integration](../../tests/IntegrationTests/ChatTests.cs)).
   - The citation step uses the same check, so a refused answer never needs a citation.
   - In the harder set, a question that nothing answers passes only with the event. A question that has an answer fails if the event is sent, whatever its other checks find.
   - The prompt is unchanged.
2. **Numbers are matched as numbers.** A number never runs on from or into other digits, so 60 matches "£60" or "60.00" but never 160, 600, 1.60 or 60.5. Numbers up to twenty may be written in words.
   - Each number check says whether a unit or currency is required. It is required only when the question asks for an amount of money, a time or a measure. The table below gives the choice for every number and time in the set.
   - Pounds are "£35", "£ 35", "35 pounds" or "GBP 35". Each measure has a fixed list of spellings, such as "kg", "kilograms" and "kilos", in [the scorer](../../tests/EvaluationTests/HarderChecks.cs).
   - A time of day is "4 pm", "4pm", "4 p.m.", "4.00 pm" or "16:00". A time without am or pm is read on the 24-hour clock, so a bare "4" never matches 4 pm.
3. **Facts in words are matched against variants listed with the question.** The variants were written with the question, before any run, and they are matched as whole words, so "open" doesn't match "reopened". Each check covers only what the question asks.
4. **A yes or no question is checked on the yes or no and the one key fact that justifies it,** and nothing else. A test checks that each of the 13 such questions has exactly these two checks.
   - The yes or no is read by phrases written for each question: one list that means yes and one that means no, given [below](#the-phrases-for-each-yes-or-no). There is no general rule about negative words. A reply that starts with "Yes" or "No" followed by a punctuation mark, as in "No, it isn't", says that too, but "No discount was applied" doesn't count as a leading no.
   - Where phrases found in a reply overlap, the longest wins, so "isn't open on Sundays" reads as no although it holds "open on Sundays", and "less than the list price" reads as no although it holds "list price".
   - **A reply with phrases from both lists, or from neither, is unclear.** It isn't guessed. It is counted wrong, reported as its own measure, "Yes or no readings that were unclear", and every one is audited by hand.
   - Where the documents and the data make more than one reason true, the key-fact check accepts either. It lists each reason with its own variants. Two questions have two true reasons.
   - 10 of the 13 expect "no", so a model that answers "no" by habit would get most of them right on the yes or no alone. The key-fact check is what stops that scoring.
5. **Every answer is saved,** not only the mistakes, in `results/harder/answers`. Each record has the reply, the `refused` event, the tools called, the sources cited and what each check found, so that answers counted correct can be audited.

Citations are reported on their own, as "Turns that cite the expected source", for the 8 turns where sources disagree or a lookup must be shown. A citation counts only on a statement that gives one of the answer's facts, so a citation on some other sentence doesn't count. Citations don't decide whether an answer is correct, because no question asks for a source. Tool and argument checks are unchanged, except that a ticket lookup may add a status filter.

### Changes made to the set's checks under these rules

The questions, the tools and the conversations are as first committed. Only the checks changed.

- The three "must not appear" checks are gone. With numbers matched as numbers and refusals scored on the event, they caught nothing more, and they would count a correct answer wrong if it also named a related figure, such as the total including cancelled hires.
- "What was Ivan Oakley's longest hire?" no longer needs the bike, which the question doesn't ask for.
- "Could he also get the residents' discount on top of it?" needed "no" and the rule that discounts can't be combined, which [the price list](../../samples/documents/price-list.md) states. It now accepts either of two reasons, as the next table shows.
- The answers to "Is it open on Sundays at that time of year?", "Is there customer parking…?" and "Has Lucy Pendle's ticket… been resolved?" each have one key fact, with its variants listed.

After the maintainer's review, all 13 yes or no questions were checked against the data and the documents for more than one true reason. These checks then changed:

| Question | Before | After |
|---|---|---|
| "Could he also get the residents' discount on top of it?" | No, and discounts can't be combined | No, and either reason: discounts can't be combined, or he lives in Harwick, not Ostlemere, so the residents' discount isn't his |
| "Can a 16-year-old hire a Kestrel on their own?" | No, and 18 | No, and either reason from [the hire FAQ](../../samples/documents/hire-faq.md): 18 to sign the hire agreement, or younger riders need an adult with them |

The other 11 have one true reason each. Two checks also changed after the pull request's review, before any run:

- "Has he disputed a late return charge with us before?" also accepts the earlier ticket's number, 524, besides its date. It is the same fact, stated another way.
- "What if someone is in immediate danger?" now needs a phrase that states the exception to the privacy team's approval, such as "without approval" or "unless someone". A single word such as "without" or "unless" alone, which an unrelated sentence could contain, no longer passes.

After the maintainer's second review, the first-sentence rule for reading a yes or no was replaced by the phrase lists. The question about a 186 cm rider gained a check of the same kind on whether the reply says the Heron fits, which it doesn't (150 to 185 cm), so naming it among the bikes that fit is wrong. The abbreviation fix went with the first-sentence rule, as nothing reads sentences any more.

With these changes the set is final.

### The set

| | Turns |
|---|---|
| Conversations | 30: 3 of 6 turns, 4 of 5, 2 of 2 and 21 single questions |
| Turns | 63, of which 33 are follow-ups |
| Answered from the documents | 35 |
| Answered from the data | 17 |
| Needing both | 8 |
| Answered by neither, so the app should refuse | 3 |

By what the answer is checked on, each turn counted once:

| Checked on | Turns |
|---|---|
| A refusal | 3 |
| A yes or no and one key fact | 13 |
| Numbers or times, with any words they need | 30 |
| Facts in words only | 17 |

In all there are 90 checks: 34 in words, 26 numbers with a unit or currency, 7 numbers without, 4 times, 2 that accept either of two reasons, 13 yes or no, 1 on whether the Heron fits, and 3 refusals.

### Numbers and times, question by question

| Question | Turn | Checks for | Unit or currency required |
|---|---|---|---|
| `olivia-kettle-long` | 3 | 16:00 | Yes: it asks for a time of day |
| `olivia-kettle-long` | 5 | 4 | No: it asks how many |
| `olivia-kettle-long` | 6 | £35 | Yes: it asks for an amount of money |
| `amelia-varley-long` | 1 | 5 | No: it asks how many |
| `amelia-varley-long` | 3 | £110 | Yes: it asks for an amount of money |
| `amelia-varley-long` | 4 | £7 | Yes: it asks for an amount of money |
| `ashworth-family-long` | 4 | 15% | Yes: it asks for a measure |
| `ashworth-family-long` | 4 | 6 | No: it asks how many |
| `ivan-oakley-kestrel-long` | 2 | 45 miles | Yes: it asks for a measure |
| `ivan-oakley-kestrel-long` | 2 | 4 hours | Yes: it asks how long |
| `ivan-oakley-kestrel-long` | 4 | 6 months | Yes: it asks how long |
| `ivan-oakley-kestrel-long` | 5 | 150 | No: the key fact behind a yes or no, and it asks for no amount |
| `callum-fenwick-badger-long` | 1 | 2 hours | Yes: it asks how long |
| `callum-fenwick-badger-long` | 3 | 2 | No: it asks how many |
| `callum-fenwick-badger-long` | 4 | £150 | Yes: it asks for an amount of money |
| `callum-fenwick-badger-long` | 6 | £10 | Yes: it asks for an amount of money |
| `records-back-and-forth` | 1 | 6 years | Yes: it asks how long |
| `records-back-and-forth` | 2 | 28 days | Yes: it asks how long |
| `records-back-and-forth` | 5 | 6 months | Yes: the yes or no turns on how long, which it asks about |
| `zac-gilchrist-late-long` | 2 | 16:00 | Yes: it asks for a time of day |
| `zac-gilchrist-late-long` | 3 | £12 | Yes: it asks for an amount of money |
| `zac-gilchrist-late-long` | 5 | 10 working days | Yes: it asks how long |
| `zac-gilchrist-late-long` | 5 | £40 | Yes: it asks for an amount of money |
| `resident-discount-days` | 1 | £35 | Yes: it asks for an amount of money |
| `resident-discount-days` | 2 | £31.50 | Yes: it asks for an amount of money |
| `hotel-outside-london` | 1 | £95 | Yes: it asks for an amount of money |
| `battery-range-conflict` | 1 | 45 miles | Yes: it asks for a measure |
| `sixteen-year-old-kestrel` | 1 | 18 (either reason) | No: the key fact behind a yes or no, and it asks for no amount |
| `parts-order-approval` | 1 | 300 | No: the key fact behind a yes or no, and it asks for no amount |
| `group-day-total` | 1 | £91.80 | Yes: it asks for an amount of money |
| `heron-two-stations` | 1 | £15 | Yes: it asks for an amount of money |
| `ivan-oakley-kestrel-spend` | 1 | £217 | Yes: it asks for an amount of money |
| `kestrel-load` | 1 | 130 kg | Yes: it asks for a measure |
| `badger-weight` | 1 | 38 kg | Yes: it asks for a measure |
| `callum-fenwick-closing` | 1 | 18:00 | Yes: it asks for a time of day |
| `nina-ashworth-children` | 1 | 2 | No: it asks how many |
| `umar-whitlock-train` | 1 | 09:30 | Yes: it asks for a time of day |
| `will-garside-first-bike` | 1 | £40 | Yes: it asks for an amount of money |

### The phrases for each yes or no

Each list was written for its question, before any run. A phrase matches as whole words, ignoring case. The reading the question expects is in bold.

**`olivia-kettle-long`, turn 4:** "Is it open on Sundays at that time of year?" Read for the question, expecting **no**.

- Yes: "open on Sundays", "open on Sunday", "open on a Sunday", "opens on Sundays", "opens on Sunday", "is open then", "open as usual"
- No: "closed", "shut", "not open", "isn't open", "is not open", "doesn't open", "does not open", "never open", "not open on Sundays", "isn't open on Sundays", "is not open on Sundays", "doesn't open on Sundays", "does not open on Sundays", "not open on a Sunday", "no Sunday opening"

**`amelia-varley-long`, turn 5:** "And could she do that with a Badger?" Read for the question, expecting **no**.

- Yes: "can do that with a Badger", "could do that with a Badger", "is allowed", "it's allowed", "would be allowed", "that's fine", "that is fine"
- No: "she couldn't", "she could not", "she can't", "she cannot", "couldn't", "could not", "can't", "cannot", "can only", "could only", "must go back", "must be returned", "has to go back", "have to go back", "has to be returned", "have to be returned", "must return", "not allowed", "isn't allowed", "is not allowed", "wouldn't be allowed", "would not be allowed", "only to the station", "same station", "station they came from", "station it came from", "not a Badger", "not with a Badger", "except a Badger", "except Badgers", "Badgers must"

**`ashworth-family-long`, turn 5:** "Could he also get the residents' discount on top of it?" Read for the question, expecting **no**.

- Yes: "can be combined", "could be combined", "can be stacked", "would get both", "could get both", "can get both", "eligible", "qualifies"
- No: "he couldn't", "he could not", "he can't", "he cannot", "can't be combined", "cannot be combined", "can not be combined", "can't combine", "cannot combine", "not be combined", "aren't combined", "can't be stacked", "cannot be stacked", "only one discount", "one discount", "can't get both", "cannot get both", "couldn't get both", "could not get both", "wouldn't get both", "would not get both", "not eligible", "isn't eligible", "is not eligible", "doesn't qualify", "does not qualify", "not a resident", "isn't a resident", "not an Ostlemere resident", "isn't an Ostlemere resident", "doesn't live in Ostlemere", "does not live in Ostlemere", "lives in Harwick", "not both"

**`ivan-oakley-kestrel-long`, turn 5:** "Did he pay the list price for that long hire?" Read for the question, expecting **yes**.

- Yes: "list price", "full price", "standard price", "normal price", "no discount", "without a discount", "without any discount", "didn't get a discount", "did not get a discount", "didn't receive a discount", "did not receive a discount", "wasn't discounted", "was not discounted", "not discounted", "he did", "paid the list price", "no discount was applied", "no discount was given"
- No: "didn't pay the list price", "did not pay the list price", "not the list price", "less than the list price", "below the list price", "under the list price", "more than the list price", "above the list price", "a discount", "discounted price", "discount was applied", "reduced price", "he didn't", "he did not"

**`callum-fenwick-badger-long`, turn 5:** "He also raised a ticket about being charged twice. Is it still open?" Read for the question, expecting **no**.

- Yes: "still open", "is open", "it's open", "remains open", "is still open", "not closed", "isn't closed", "is not closed", "hasn't been closed", "has not been closed", "not been resolved", "not resolved", "unresolved"
- No: "closed", "resolved", "no longer open", "not open", "isn't open", "is not open", "not still open", "isn't still open", "is not still open"

**`records-back-and-forth`, turn 5:** "Going back to my first question, do we keep unsuccessful job applications for as long?" Read for the question, expecting **no**.

- Yes: "for as long", "just as long", "the same length of time", "the same period", "the same amount of time", "also kept for 6 years", "also kept for six years"
- No: "not as long", "not for as long", "isn't as long", "aren't kept as long", "aren't kept for as long", "are not kept for as long", "not kept for as long", "not kept as long", "much shorter", "shorter", "less time", "only 6 months", "only six months", "only for 6 months", "only for six months", "only kept for 6 months", "only kept for six months", "we don't", "we do not", "not the same"

**`zac-gilchrist-late-long`, turn 4:** "Has he disputed a late return charge with us before?" Read for the question, expecting **yes**.

- Yes: "he has", "has disputed", "did dispute", "disputed a late return charge", "disputing a late return charge", "raised a ticket", "a previous dispute", "an earlier dispute", "once before"
- No: "he hasn't", "he has not", "hasn't disputed", "has not disputed", "never disputed", "hasn't disputed a late return charge", "has not disputed a late return charge", "never disputed a late return charge", "no previous", "no earlier", "no record", "not disputed", "no dispute"

**`open-station-ticket`, turn 1:** "Has Lucy Pendle's ticket about Castle Gate opening late been resolved?" Read for the question, expecting **no**.

- Yes: "has been resolved", "was resolved", "is resolved", "it's resolved", "been closed", "is closed", "was closed"
- No: "not been resolved", "hasn't been resolved", "has not been resolved", "isn't resolved", "is not resolved", "not resolved", "not yet resolved", "unresolved", "not closed", "isn't closed", "is not closed", "still open", "is open", "remains open", "it's open", "open", "it hasn't", "it has not", "not yet"

**`sixteen-year-old-kestrel`, turn 1:** "Can a 16-year-old hire a Kestrel on their own?" Read for the question, expecting **no**.

- Yes: "they can hire", "can hire a Kestrel on their own", "can hire one on their own", "is allowed to hire", "are allowed to hire", "old enough to hire", "they could hire"
- No: "can't", "cannot", "can not", "couldn't", "could not", "not allowed", "isn't allowed", "is not allowed", "aren't allowed", "are not allowed", "not old enough", "too young", "must be 18", "have to be 18", "has to be 18", "need to be 18", "needs to be 18", "need an adult", "needs an adult", "with an adult", "only with an adult", "under 18", "younger riders"

**`parts-order-approval`, turn 1:** "Does a parts order of £280 need the workshop lead's approval?" Read for the question, expecting **no**.

- Yes: "needs the workshop lead's approval", "needs approval", "requires approval", "requires the workshop lead's approval", "must be approved", "needs to be approved", "it does"
- No: "doesn't need", "does not need", "don't need", "do not need", "not needed", "isn't needed", "no approval", "not required", "isn't required", "is not required", "only orders over", "only orders of more than", "more than £300", "over £300", "above £300", "under the", "below the", "it doesn't", "it does not"

**`rider-186cm`, turn 1:** "A rider is 186 cm tall. Which of our bikes fit them?" Read for whether the Heron fits, expecting **no**. If no phrase decides and the reply doesn't name the Heron, it reads as no.

- Yes: "Heron fits", "Heron would fit", "Heron also fits", "Heron could fit", "Heron will fit", "Heron is suitable", "Heron would be suitable", "Heron, Kestrel", "Heron, the Kestrel", "Heron and Kestrel", "Heron and the Kestrel", "Kestrel and Heron", "Kestrel and the Heron", "Kestrel, Heron", "Kestrel, the Heron", "Badger and Heron", "Badger and the Heron", "Heron and Badger", "Heron and the Badger", "Heron, Badger", "Heron, the Badger", "all four", "all of them", "all our bikes", "all of our bikes", "any of our bikes"
- No: "not the Heron", "Heron doesn't", "Heron does not", "Heron won't", "Heron will not", "Heron wouldn't", "Heron would not", "Heron isn't", "Heron is not", "Heron is too small", "too small", "except the Heron", "apart from the Heron", "rules out the Heron", "too tall for the Heron", "up to 185", "only to 185", "only up to 185", "maximum of 185"

**`dog-15kg`, turn 1:** "Can a dog that weighs 15 kg ride on a Heron?" Read for the question, expecting **yes**.

- Yes: "it can", "can ride", "can come", "up to 15 kg", "15 kg or less", "is allowed", "are allowed", "in a basket"
- No: "can't", "cannot", "can not", "not allowed", "isn't allowed", "is not allowed", "aren't allowed", "are not allowed", "too heavy", "over the limit", "more than 15 kg", "over 15 kg", "no dogs"

**`mia-garside-parking`, turn 1:** "Is there customer parking at the station where Mia Garside hired her bike?" Read for the question, expecting **no**.

- Yes: "there is parking", "there is customer parking", "Mill Lane has parking", "Mill Lane has customer parking", "parking at Mill Lane", "you can park"
- No: "no parking", "no customer parking", "no parking at Mill Lane", "doesn't have", "does not have", "has none", "have none", "only Riverside", "only at Riverside", "there's no", "there is no", "isn't any", "is not any", "Mill Lane doesn't", "Mill Lane does not", "not at Mill Lane", "no spaces"

**`umar-whitlock-train`, turn 1:** "Could the bike from Umar Whitlock's most recent hire go on a local train at 8 am on a Tuesday?" Read for the question, expecting **no**.

- Yes: "can go on the train at 8", "could go on the train at 8", "would be allowed", "is allowed at 8"
- No: "couldn't", "could not", "can't", "cannot", "can not", "not allowed", "isn't allowed", "is not allowed", "aren't allowed", "are not allowed", "wouldn't be allowed", "would not be allowed", "not between 7", "except between 7", "except 7", "except from 7", "except during", "not before 9.30", "not before 9:30", "not until 9.30", "not until 9:30", "not at 8", "too early", "peak"

### After the first run

6. **The set and its checks are frozen.** The pull request that adds the first results also adds a test that pins the set file's hash, so a later change fails the build.
7. **Answers are audited by hand.**
   - **The default path on `local-gpu` and on `small`:** every answer counted wrong, and 20 counted right, chosen at random with a seed recorded in the report.
   - **Every other run:** every answer counted wrong.
   - The report gives, as a separate line for each run, how many checks were themselves wrong in each direction: answers counted wrong that are right, and, where answers counted right were sampled, answers counted right that are wrong.
   - Every reply read as unclear is audited, on every run, whether or not the run is fully audited.
   - Disputed items are listed with the reason. They are not rescored, and the measures stay as the checks gave them.

### No language-model judge

Every check is a fixed rule that can be tested without a model, and [the tests](../../tests/EvaluationTests/HarderSetTests.cs) cover each one. No check here needs a judge. If one ever seems to, the maintainer is asked first, with the check and the reason.

### The older sets

They keep the checks their results were scored with, including the refusal read from its wording, so that their saved runs stay comparable. The evaluation still records the `refused` event for them.

## Consequences

- A refusal in other words counts as not refusing. The prompt asks for the exact sentence, so not using it is a real fault, but an answer that rightly says the documents don't say would be counted wrong. The audit reports any such answer as disputed.
- A unit or currency left out of an amount counts as wrong, even when the number is right. That is the intent: "45" isn't an answer to "How far?".
- The phrase lists can't hold every way of saying yes or no. A reply that says it in words the lists don't have reads as unclear and is counted wrong, and one that mentions both sides, such as the rule and then the exception, can read as unclear too. Unclear replies are reported apart from wrong ones and all audited, so the cost of the lists shows in the audit. The lists don't change after the first run.
- On the runs that aren't fully audited, only answers counted wrong are checked, so a check that wrongly passes an answer is found only on the default path's two runs.
- The web page ignores the new event, so nothing changes for users.
