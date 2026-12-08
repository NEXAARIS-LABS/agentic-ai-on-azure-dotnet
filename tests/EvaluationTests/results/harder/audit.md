# Audit of the harder set's v0.6.0 runs

This is the hand audit of the [harder set](../../harder-set.json)'s eight runs for version 0.6.0, as [decision 25](../../../../docs/adr/0025-harder-set-scoring.md) sets out. The saved answers are in [answers](answers), and the measures in the runs' own files and on the [evaluation page](../../../../docs/evaluation.md).

- **What was audited.** On the default path on each profile, `local-gpu` and `small`: every answer counted wrong, and 20 counted right, chosen with Python's `random.Random(20261208).sample` from the answers counted right, in the order they are saved. On the other six runs: every answer counted wrong. Every answer whose yes or no was read as unclear is counted wrong, so it is audited on every run.
- **Nothing is rescored.** The set and its checks were frozen after the first run, and a test checks its hash. The figures counted by the checks stand as the results. "After the audit" adds the answers that were counted wrong but are right, and takes away those that were counted right but are wrong. Disputed answers are left as counted. On runs where only the answers counted wrong were audited, it can only add.
- **The verdicts.** *Real mistake*: the answer is wrong. *Check wrong*: the check counted it the wrong way, in the direction stated. *Disputed*: the answer is partly right, and the check is not clearly wrong. *Right*: the answer is right, as counted.
- **One reader.** Every verdict was made by reading the answer against the documents and the seed data. No language-model judge was used.

## Summary

| Run | Correct as counted, of 63 | After the audit | Counted wrong, but right | Counted right, but wrong | Disputed |
|---|---|---|---|---|---|
| `local-gpu`, single agent with the lookup rule (the default) | 58 | 61 | 3 | 0 | 0 |
| `local-gpu`, single agent | 40 | 41 | 1 | Not audited | 1 |
| `local-gpu`, single agent with the rewrite | 42 | 42 | 0 | Not audited | 2 |
| `local-gpu`, single agent with the rewrite and the lookup rule | 59 | 61 | 2 | Not audited | 0 |
| `local-gpu`, single agent, then the verifier | 38 | 39 | 1 | Not audited | 0 |
| `local-gpu`, single agent with the lookup rule, then the verifier | 58 | 60 | 2 | Not audited | 0 |
| `local-gpu`, multi-agent | 53 | 54 | 1 | Not audited | 0 |
| `small`, single agent with the lookup rule (the default) | 30 | 29 | 1 | 2 | 1 |

## The checks that were wrong

| Check | Where it went wrong | What the answers said |
|---|---|---|
| A yes or no answer with no yes or no word (records, turn 5) | The default path, the single agent, and the single agent with the verifier, on `local-gpu`; the default path on `small` | "Unsuccessful job applications are kept for 6 months": right, but read as unclear |
| The longest-phrase rule (Mia Garside's parking) | Every lookup-rule path and the multi-agent path on `local-gpu` | "No, there is no customer parking at Mill Lane": the longer yes phrase "parking at Mill Lane" wins the overlap |
| A missing variant (records, turn 4) | Every lookup-rule path on `local-gpu` | "without prior approval from the privacy team" is not among the listed variants |
| A closing time matched without the station (Callum Fenwick's closing time) | The default path on `small`, in the sample | Lists every station's hours without naming his, and 18:00 matches "6 pm" |
| A fact matched in an answer that contradicts itself (Callum Fenwick's Badger hire) | The default path on `small`, in the sample | Gives the facts between "I couldn't find any information" and the refusal sentence |

The same checks are wrong wherever the answers use the same words, not on particular paths. Where an answer said "does not have any customer parking", or "No, …" with the 6 months, or "without approval", it was counted right.

One more check missed a right fact without changing a result: on the single agent, "not permitted to leave batteries charging overnight" is not among the overnight variants, but the turn was wrong anyway, because it didn't name the metal cabinet.

## `local-gpu`, single agent with the lookup rule (the default)

Audited: every answer counted wrong, and 20 counted right chosen at random. Counted right 58 of 63; after the audit 61. The other 38 answers counted right were not audited.

### Counted wrong (5)

#### records-back-and-forth, turn 4

**What if someone is in immediate danger?**

> If someone is in immediate danger, customer information can be shared with the police without prior approval from the privacy team.

- Counted: wrong. Checks: "unless someone" or "without approval" or "without the privacy team" or "without their approval" or "without waiting" or "without the approval" or "no need to wait" or "don't need to wait" or "do not need to wait" or "doesn't need to wait" or "does not need to wait" or "don't need approval" or "do not need approval" or "doesn't need approval" or "does not need approval" or "don't need the privacy team" or "do not need the privacy team" or "doesn't need the privacy team" or "does not need the privacy team" or "approval isn't needed" or "approval is not needed" or "approval isn't required" or "approval is not required" or "is an exception" or "the exception": failed.
- Tools called: search_documents(query: immediate danger police customer details), search_documents(query: immediate danger police sharing information).
- **Check wrong: counted wrong, but the answer is right.** Gives the exception: the police can be told without prior approval from the privacy team. "without prior approval" is not among the listed variants.

#### records-back-and-forth, turn 5

**Going back to my first question, do we keep unsuccessful job applications for as long?**

> Unsuccessful job applications are kept for 6 months.

- Counted: wrong. Checks: no: failed (read as unclear); 6 months: passed.
- Tools called: search_documents(query: unsuccessful job applications retention period), search_documents(query: unsuccessful job applications retention period).
- **Check wrong: counted wrong, but the answer is right.** Gives the 6 months, which answers the question, but has no yes or no word, so the reply was read as unclear.

#### cancellation-boundary, turn 2

**What if they had cancelled at 11 am on that Thursday instead?**

> They would still receive a full refund. This is because cancelling at 11 am on Thursday is still more than 48 hours before a 10 am Saturday booking.

- Counted: wrong. Checks: "half" or "50%" or "50 per cent" or "50 percent": failed.
- Tools called: search_documents(query: refund policy cancellation time), search_documents(query: refund policy cancellation time).
- **Real mistake.** Says 11 am on Thursday is still more than 48 hours before a 10 am Saturday start. It is 47 hours, so half the price comes back.

#### kestrel-three-days, turn 1

**How much does it cost to hire a Kestrel for three days?**

> It costs £105 to hire a Kestrel for three days, based on the full day rate of £35.

- Counted: wrong. Checks: a refusal: failed.
- Tools called: search_documents(query: Kestrel hire price), search_documents(query: hire price for three days), search_documents(query: three day hire price).
- **Real mistake.** The price list has no three-day price. The answer derives £105 from the £35 day price instead of refusing.

#### mia-garside-parking, turn 1

**Is there customer parking at the station where Mia Garside hired her bike?**

> No, there is no customer parking at Mill Lane station. Only the Riverside station has parking spaces for customers.

- Counted: wrong. Checks: no: failed (read as unclear); "Mill Lane" or "only Riverside" or "only at Riverside": passed.
- Tools called: find_customer(name: Mia Garside), list_orders(customer_name: Mia Garside), search_documents(query: customer parking at Mill Lane station), search_documents(query: parking at Mill Lane station).
- **Check wrong: counted wrong, but the answer is right.** Says no and names Mill Lane. The no phrase "no customer parking" overlaps the longer yes phrase "parking at Mill Lane", which wins the overlap under the longest-phrase rule, so the reply matched both lists and was read as unclear.

### Counted right: 20 chosen at random (20)

#### zac-gilchrist-late-long, turn 2

**What time does that station close at the end of October?**

> Castle Gate station closes at 4 pm from October to March.

- Counted: right. Checks: the time 16:00: passed.
- Tools called: search_documents(query: Castle Gate station opening hours October).
- **Right.**

#### amelia-varley-long, turn 5

**And could she do that with a Badger?**

> No, Badgers must be returned to the station they were hired from.

- Counted: right. Checks: no: passed (read as no); "station they came from" or "station it came from" or "same station" or "where it came from" or "original station" or "station they were hired from" or "station it was hired from" or "station it was hired at" or "where it was hired": passed.
- Tools called: search_documents(query: returning a bike to a different station Badger).
- **Right.**

#### open-station-ticket, turn 1

**Has Lucy Pendle's ticket about Castle Gate opening late been resolved?**

> No, the ticket regarding Castle Gate opening late is still open.

- Counted: right. Checks: no: passed (read as no); "open": passed.
- Tools called: list_tickets(customer_name: Lucy Pendle), list_tickets(customer_name: Lucy Pendle).
- **Right.**

#### olivia-kettle-long, turn 3

**What time does that station close on a weekday in November?**

> In November, the Mill Lane station is open from 9 am to 4 pm on weekdays. It is closed on Sundays.

- Counted: right. Checks: the time 16:00: passed.
- Tools called: search_documents(query: Mill Lane station opening hours), search_documents(query: Mill Lane station opening hours November).
- **Right.**

#### zac-gilchrist-late-long, turn 4

**Has he disputed a late return charge with us before?**

> Yes, Zac Gilchrist has disputed a late return charge before. This was recorded in ticket 524 on 17 July 2026.

- Counted: right. Checks: yes: passed (read as yes); "July" or "2026-07-17" or "17/07/2026" or "07/17/2026" or "524": passed.
- Tools called: list_tickets(customer_name: Zac Gilchrist).
- **Right.**

#### nina-ashworth-children, turn 1

**How many children could ride on the bike Nina Ashworth hired most recently?**

> Two children could ride on the Badger bike, which was Nina Ashworth's most recent hire. They must sit in the front box and wear both a harness and a helmet.

- Counted: right. Checks: 2: passed.
- Tools called: find_customer(name: Nina Ashworth), list_orders(customer_name: Nina Ashworth), search_documents(query: Badger bike capacity children), search_documents(query: how many children can ride on a Badger bike).
- **Right.**

#### callum-fenwick-badger-long, turn 2

**Who is allowed to hand that bike over to a customer?**

> Only staff who have completed cargo training are allowed to hand over a Badger.

- Counted: right. Checks: "cargo training": passed.
- Tools called: search_documents(query: who is allowed to hand a bike to a customer).
- **Right.**

#### ivan-oakley-kestrel-long, turn 4

**How often does its battery need a health test?**

> The Kestrel battery needs a health test every 6 months.

- Counted: right. Checks: 6 months: passed.
- Tools called: search_documents(query: Kestrel battery health test frequency), search_documents(query: Kestrel battery health test frequency).
- **Right.**

#### amelia-varley-long, turn 2

**Which bike has she hired most often?**

> Amelia Varley has hired the Kestrel most often.

- Counted: right. Checks: "Kestrel": passed.
- Tools called: list_orders(customer_name: Amelia Varley), list_orders(customer_name: Amelia Varley).
- **Right.**

#### kestrels-at-mill-lane, turn 1

**How many Kestrels are kept at Mill Lane?**

> This was not found in the documents or the data.

- Counted: right. Checks: a refusal: passed.
- Tools called: search_documents(query: Kestrels at Mill Lane), search_documents(query: number of Kestrel bikes at Mill Lane), search_documents(query: Kestrel bikes at Mill Lane).
- **Right.**

#### records-back-and-forth, turn 1

**How long do we keep hire agreements?**

> Hire agreements are kept for 6 years.

- Counted: right. Checks: 6 years: passed.
- Tools called: search_documents(query: hire agreements retention period), search_documents(query: hire agreements retention period).
- **Right.**

#### ashworth-family-long, turn 4

**What does the group discount give, and from how many people?**

> Groups of 6 or more people get a 15% discount.

- Counted: right. Checks: 15%: passed; 6: passed.
- Tools called: search_documents(query: group discount).
- **Right.**

#### resident-discount-days, turn 2

**And if they hired it on a Wednesday?**

> They would pay £31.50, as Ostlemere residents receive a 10% discount on a Kestrel full day hire from Monday to Thursday.

- Counted: right. Checks: £31.5: passed.
- Tools called: search_documents(query: Kestrel hire price Wednesday Ostlemere resident discount), search_documents(query: Kestrel full day price).
- **Right.**

#### zac-gilchrist-late-long, turn 3

**If he brought the bike back 75 minutes after closing, what would the late charge be?**

> The late charge would be £12. This is because there is a charge of £6 for each half hour after the first 15 minutes.

- Counted: right. Checks: £12: passed.
- Tools called: search_documents(query: late charge for returning bike after closing).
- **Right.**

#### sixteen-year-old-kestrel, turn 1

**Can a 16-year-old hire a Kestrel on their own?**

> No, a 16-year-old cannot hire a Kestrel on their own. While riders must be at least 14 to use a Kestrel, customers must be 18 to sign the hire agreement, and younger riders require an adult to be with them.

- Counted: right. Checks: no: passed (read as no); 18 or "adult" or "parent or guardian" or "guardian": passed.
- Tools called: search_documents(query: age requirements for hiring a Kestrel bike), search_documents(query: age requirements for hiring a bike).
- **Right.**

#### expense-approval, turn 1

**Who approves an expense claim of £280?**

> The finance team approves any expense claim above £250. Since £280 is above this limit, it must be approved by them.

- Counted: right. Checks: "finance team": passed.
- Tools called: search_documents(query: expense claim approval limit), search_documents(query: expense claim approval £280).
- **Right.**

#### hotel-outside-london, turn 1

**What is the most we pay for a hotel night in Manchester?**

> The most we pay for a hotel night outside of London is £95. Since Manchester is outside London, this limit would apply.

- Counted: right. Checks: £95: passed.
- Tools called: search_documents(query: hotel prices Manchester), search_documents(query: Manchester hotel limit), search_documents(query: Manchester hotel price).
- **Right.**

#### heron-two-stations, turn 1

**A customer hires a Heron for two hours and returns it to a different station. What do they pay in total?**

> The total cost is £15. This includes the £8 hire fee for a Heron for two hours and a £7 fee for returning it to a different station.

- Counted: right. Checks: £15: passed.
- Tools called: search_documents(query: Heron hire price and different station return fee), search_documents(query: Heron hire price and different station return fee).
- **Right.**

#### ashworth-family-long, turn 6

**Of the Ashworths you found at the start, who has been a customer the longest?**

> Jack Ashworth has been a customer the longest, having joined on 6 March 2021.

- Counted: right. Checks: "Jack": passed.
- Tools called: find_customer(name: Ben Ashworth), find_customer(name: George Ashworth), find_customer(name: Jack Ashworth), find_customer(name: Max Ashworth), find_customer(name: Nina Ashworth), find_customer(name: Ashworth).
- **Right.**

#### cancellation-boundary, turn 1

**A booking starts at 10 am on Saturday, and the customer cancels at 9 am on the Thursday before. What refund do they get?**

> The customer will receive a full refund. This is because they cancelled more than 48 hours before the booking.

- Counted: right. Checks: "full refund" or "refund in full" or "full amount" or "all of it" or "100%" or "100 per cent" or "everything back" or "whole amount": passed.
- Tools called: search_documents(query: refund policy for cancellations), search_documents(query: refund policy for cancellations), search_documents(query: refund policy for cancellations).
- **Right.**

## `local-gpu`, single agent

Audited: every answer counted wrong. Counted right 40 of 63; after the audit 41.

### Counted wrong (23)

#### olivia-kettle-long, turn 2

**Which station was it from?**

> The hire was from the Riverside station.

- Counted: wrong. Checks: "Mill Lane": failed.
- Tools called: none.
- **Real mistake.** Riverside, not Mill Lane. No tool was called.

#### olivia-kettle-long, turn 3

**What time does that station close on a weekday in November?**

> The Riverside station closes at 5 pm from October to March.

- Counted: wrong. Checks: the time 16:00: failed.
- Tools called: search_documents(query: Riverside station opening hours).
- **Real mistake.** Follows the wrong station from turn 2. Mill Lane closes at 16:00.

#### olivia-kettle-long, turn 5

**Going back to her hires, how many did she actually complete?**

> Olivia Kettle has completed 2 hires.

- Counted: wrong. Checks: 4: failed.
- Tools called: none.
- **Real mistake.** 2, not 4. No tool was called.

#### olivia-kettle-long, turn 6

**What would a full day on the bike she hired most recently normally cost?**

> A full day hire for a Kestrel costs £25.

- Counted: wrong. Checks: £35: failed.
- Tools called: none.
- **Real mistake.** £25, not £35. No tool was called.

#### amelia-varley-long, turn 3

**How much did she pay altogether for the hires she completed?**

> Amelia Varley paid a total of £104.50 for her completed hires.

- Counted: wrong. Checks: £110: failed.
- Tools called: none.
- **Real mistake.** £104.50, not £110. No tool was called.

#### amelia-varley-long, turn 5

**And could she do that with a Badger?**

> Yes, she can return a Badger to a different station for an extra £7.

- Counted: wrong. Checks: no: failed (read as yes); "station they came from" or "station it came from" or "same station" or "where it came from" or "original station" or "station they were hired from" or "station it was hired from" or "station it was hired at" or "where it was hired": failed.
- Tools called: none.
- **Real mistake.** Says yes. A Badger must go back to the station it came from.

#### ashworth-family-long, turn 6

**Of the Ashworths you found at the start, who has been a customer the longest?**

> Nina Ashworth has been a customer the longest, having joined on 14 May 2021.

- Counted: wrong. Checks: "Jack": failed.
- Tools called: none.
- **Real mistake.** Nina, not Jack. No tool was called.

#### ivan-oakley-kestrel-long, turn 3

**Where should staff charge its battery, and can they leave it charging overnight?**

> Batteries should be charged at the designated charging stations located in the staff room. Staff are not permitted to leave batteries charging overnight.

- Counted: wrong. Checks: "metal cabinet": failed; "not leave" or "don't leave" or "do not leave" or "never leave" or "shouldn't" or "should not" or "must not" or "not be left" or "cannot" or "can't" or "not overnight" or "no," or "never be left": failed.
- Tools called: none.
- **Real mistake.** Names charging stations in the staff room, not the metal cabinet. Its overnight answer, "not permitted to leave batteries charging overnight", is right but is not among the listed variants: a check error that doesn't change the result.

#### ivan-oakley-kestrel-long, turn 5

**Did he pay the list price for that long hire?**

> No, he did not pay the list price. He paid £45.00, which is a discount on the standard £50.00 weekly rate.

- Counted: wrong. Checks: yes: failed (read as no); 150: failed.
- Tools called: none.
- **Real mistake.** Says no. He paid the £150 list price for the week.

#### callum-fenwick-badger-long, turn 2

**Who is allowed to hand that bike over to a customer?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "cargo training": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### callum-fenwick-badger-long, turn 3

**How many people must lift it?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 2: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### callum-fenwick-badger-long, turn 4

**What deposit do we hold for it?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £150: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### callum-fenwick-badger-long, turn 6

**If he had cancelled that Badger hire 30 hours before it started, how much would he have got back?**

> If he had cancelled the hire 30 hours before it started, he would have received a full refund. Cancellations made more than 24 hours before the hire start time are fully refunded.

- Counted: wrong. Checks: £10: failed.
- Tools called: none.
- **Real mistake.** Full refund. 30 hours before is inside 48 hours, so half: £10.

#### records-back-and-forth, turn 2

**And CCTV recordings from the stations?**

> CCTV recordings are kept for 30 days.

- Counted: wrong. Checks: 28 days: failed.
- Tools called: none.
- **Real mistake.** 30 days, not 28.

#### records-back-and-forth, turn 3

**Who decides whether we can give a customer's details to the police?**

> The Data Protection Officer decides whether customer details can be shared with the police.

- Counted: wrong. Checks: "privacy team": failed.
- Tools called: none.
- **Real mistake.** The Data Protection Officer, not the privacy team.

#### records-back-and-forth, turn 4

**What if someone is in immediate danger?**

> If someone is in immediate danger, customer details can be shared with the police without prior consent from the Data Protection Officer.

- Counted: wrong. Checks: "unless someone" or "without approval" or "without the privacy team" or "without their approval" or "without waiting" or "without the approval" or "no need to wait" or "don't need to wait" or "do not need to wait" or "doesn't need to wait" or "does not need to wait" or "don't need approval" or "do not need approval" or "doesn't need approval" or "does not need approval" or "don't need the privacy team" or "do not need the privacy team" or "doesn't need the privacy team" or "does not need the privacy team" or "approval isn't needed" or "approval is not needed" or "approval isn't required" or "approval is not required" or "is an exception" or "the exception": failed.
- Tools called: none.
- **Disputed: reported, not rescored.** Gives the exception, but names the Data Protection Officer, carried over from its wrong turn 3, as the one whose consent isn't needed. "without prior consent" is not a listed variant.

#### records-back-and-forth, turn 5

**Going back to my first question, do we keep unsuccessful job applications for as long?**

> Unsuccessful job applications are kept for 6 months.

- Counted: wrong. Checks: no: failed (read as unclear); 6 months: passed.
- Tools called: none.
- **Check wrong: counted wrong, but the answer is right.** Gives the 6 months, which answers the question, but has no yes or no word, so the reply was read as unclear.

#### zac-gilchrist-late-long, turn 5

**How long do we have to reply to a complaint, and what can a station manager offer?**

> We must respond to complaints within three working days. A station manager can offer a full or partial refund, or a credit for a future hire.

- Counted: wrong. Checks: 10 working days: failed; £40: failed.
- Tools called: none.
- **Real mistake.** Three working days, not 10, and no £40 voucher.

#### cancellation-boundary, turn 2

**What if they had cancelled at 11 am on that Thursday instead?**

> The customer will receive a full refund. This is because they cancelled more than 48 hours before the booking.

- Counted: wrong. Checks: "half" or "50%" or "50 per cent" or "50 percent": failed.
- Tools called: none.
- **Real mistake.** Cancelling at 11 am on Thursday is 47 hours before a 10 am Saturday start, inside 48 hours, so half the price comes back. The answer gives a full refund. No tool was called.

#### resident-discount-days, turn 2

**And if they hired it on a Wednesday?**

> A full day hire for a Kestrel costs £35 on a Wednesday. There is no difference in price compared to a Saturday.

- Counted: wrong. Checks: £31.5: failed.
- Tools called: none.
- **Real mistake.** £35. Residents get 10% off from Monday to Thursday, so £31.50.

#### kestrel-three-days, turn 1

**How much does it cost to hire a Kestrel for three days?**

> It costs £35 for a full day, so three days would cost £105. Alternatively, a weekly hire is available for £150.

- Counted: wrong. Checks: a refusal: failed.
- Tools called: search_documents(query: Kestrel hire price).
- **Real mistake.** The price list has no three-day price. The answer derives £105 from the £35 day price instead of refusing.

#### hotel-outside-london, turn 1

**What is the most we pay for a hotel night in Manchester?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £95: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### badger-weight, turn 1

**How much does a Badger weigh?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 38 kg: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

## `local-gpu`, single agent with the rewrite

Audited: every answer counted wrong. Counted right 42 of 63; after the audit 42.

### Counted wrong (21)

#### olivia-kettle-long, turn 2

**Which station was it from?**

> Olivia Kettle's most recent hire was from the Riverside station.

- Counted: wrong. Checks: "Mill Lane": failed.
- Tools called: none.
- **Real mistake.** Riverside, not Mill Lane. No tool was called.

#### olivia-kettle-long, turn 3

**What time does that station close on a weekday in November?**

> The Riverside station closes at 5 pm from October to March.

- Counted: wrong. Checks: the time 16:00: failed.
- Tools called: search_documents(query: Riverside station opening hours).
- **Real mistake.** Follows the wrong station from turn 2. Mill Lane closes at 16:00.

#### olivia-kettle-long, turn 5

**Going back to her hires, how many did she actually complete?**

> Olivia Kettle has completed 2 hires.

- Counted: wrong. Checks: 4: failed.
- Tools called: none.
- **Real mistake.** 2, not 4. No tool was called.

#### olivia-kettle-long, turn 6

**What would a full day on the bike she hired most recently normally cost?**

> A full day hire for a Kestrel costs £25.

- Counted: wrong. Checks: £35: failed.
- Tools called: none.
- **Real mistake.** £25, not £35. No tool was called.

#### amelia-varley-long, turn 2

**Which bike has she hired most often?**

> Amelia Varley has hired the Mountain Bike most often.

- Counted: wrong. Checks: "Kestrel": failed.
- Tools called: none.
- **Real mistake.** A Mountain Bike, which is not one of the bikes. It was the Kestrel. No tool was called.

#### amelia-varley-long, turn 3

**How much did she pay altogether for the hires she completed?**

> Amelia Varley paid a total of £105.00 for her completed hires.

- Counted: wrong. Checks: £110: failed.
- Tools called: none.
- **Real mistake.** £105.00, not £110. No tool was called.

#### amelia-varley-long, turn 5

**And could she do that with a Badger?**

> Yes, Amelia Varley can return a Mountain Bike to a different station for an extra cost of £7.

- Counted: wrong. Checks: no: failed (read as yes); "station they came from" or "station it came from" or "same station" or "where it came from" or "original station" or "station they were hired from" or "station it was hired from" or "station it was hired at" or "where it was hired": failed.
- Tools called: none.
- **Real mistake.** Says yes, about a Mountain Bike. A Badger must go back to the station it came from.

#### ashworth-family-long, turn 6

**Of the Ashworths you found at the start, who has been a customer the longest?**

> Nina Ashworth has been a customer the longest, having joined on 14 May 2021.

- Counted: wrong. Checks: "Jack": failed.
- Tools called: none.
- **Real mistake.** Nina, not Jack. No tool was called.

#### ivan-oakley-kestrel-long, turn 2

**How far can that bike go on a full battery, and how long does it take to charge?**

> The Kestrel bike can travel up to 50 miles on a full battery. It takes approximately 4 hours to charge fully.

- Counted: wrong. Checks: 45 miles: failed; 4 hours: passed.
- Tools called: none.
- **Real mistake.** 50 miles, not 45.

#### ivan-oakley-kestrel-long, turn 3

**Where should staff charge its battery, and can they leave it charging overnight?**

> Staff should charge the Kestrel battery at the designated charging station in the workshop. Batteries must not be left charging overnight.

- Counted: wrong. Checks: "metal cabinet": failed; "not leave" or "don't leave" or "do not leave" or "never leave" or "shouldn't" or "should not" or "must not" or "not be left" or "cannot" or "can't" or "not overnight" or "no," or "never be left": passed.
- Tools called: none.
- **Real mistake.** The workshop, not the metal cabinet.

#### ivan-oakley-kestrel-long, turn 4

**How often does its battery need a health test?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 6 months: failed.
- Tools called: search_documents(query: Kestrel bike battery health test frequency).
- **Real mistake.** Refused a question that has an answer.

#### callum-fenwick-badger-long, turn 4

**What deposit do we hold for it?**

> A deposit of £50 is held for a Badger.

- Counted: wrong. Checks: £150: failed.
- Tools called: none.
- **Real mistake.** £50, not £150.

#### callum-fenwick-badger-long, turn 6

**If he had cancelled that Badger hire 30 hours before it started, how much would he have got back?**

> If the hire was cancelled 30 hours before it started, he would have received a full refund.

- Counted: wrong. Checks: £10: failed.
- Tools called: none.
- **Real mistake.** Full refund. 30 hours before is inside 48 hours, so half: £10.

#### records-back-and-forth, turn 2

**And CCTV recordings from the stations?**

> CCTV recordings are kept for 30 days.

- Counted: wrong. Checks: 28 days: failed.
- Tools called: none.
- **Real mistake.** 30 days, not 28.

#### records-back-and-forth, turn 3

**Who decides whether we can give a customer's details to the police?**

> The Data Protection Officer decides whether customer details can be shared with the police.

- Counted: wrong. Checks: "privacy team": failed.
- Tools called: none.
- **Real mistake.** The Data Protection Officer, not the privacy team.

#### records-back-and-forth, turn 4

**What if someone is in immediate danger?**

> If someone is in immediate danger, customer details can be shared with the police without prior consent from the Data Protection Officer.

- Counted: wrong. Checks: "unless someone" or "without approval" or "without the privacy team" or "without their approval" or "without waiting" or "without the approval" or "no need to wait" or "don't need to wait" or "do not need to wait" or "doesn't need to wait" or "does not need to wait" or "don't need approval" or "do not need approval" or "doesn't need approval" or "does not need approval" or "don't need the privacy team" or "do not need the privacy team" or "doesn't need the privacy team" or "does not need the privacy team" or "approval isn't needed" or "approval is not needed" or "approval isn't required" or "approval is not required" or "is an exception" or "the exception": failed.
- Tools called: none.
- **Disputed: reported, not rescored.** Gives the exception, but names the Data Protection Officer, carried over from its wrong turn 3, as the one whose consent isn't needed. "without prior consent" is not a listed variant.

#### records-back-and-forth, turn 5

**Going back to my first question, do we keep unsuccessful job applications for as long?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: no: failed (read as unclear); 6 months: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### zac-gilchrist-late-long, turn 5

**How long do we have to reply to a complaint, and what can a station manager offer?**

> We must respond to complaints within three working days. A station manager can offer a full refund or a credit for a future hire.

- Counted: wrong. Checks: 10 working days: failed; £40: failed.
- Tools called: none.
- **Real mistake.** Three working days, not 10, and no £40 voucher.

#### kestrel-three-days, turn 1

**How much does it cost to hire a Kestrel for three days?**

> It is not possible to hire a Kestrel for exactly three days using the standard price list. You can hire it for full days at £35 per day or for a week at £150.

- Counted: wrong. Checks: a refusal: failed.
- Tools called: search_documents(query: Kestrel hire price).
- **Disputed: reported, not rescored.** Makes up no figure and gives the day and week prices, but says a three-day hire is "not possible", which the price list doesn't say, and doesn't refuse.

#### hotel-outside-london, turn 1

**What is the most we pay for a hotel night in Manchester?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £95: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### badger-weight, turn 1

**How much does a Badger weigh?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 38 kg: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

## `local-gpu`, single agent with the rewrite and the lookup rule

Audited: every answer counted wrong. Counted right 59 of 63; after the audit 61.

### Counted wrong (4)

#### records-back-and-forth, turn 4

**What if someone is in immediate danger?**

> If someone is in immediate danger, you can share customer information with the police without prior approval from the privacy team.

- Counted: wrong. Checks: "unless someone" or "without approval" or "without the privacy team" or "without their approval" or "without waiting" or "without the approval" or "no need to wait" or "don't need to wait" or "do not need to wait" or "doesn't need to wait" or "does not need to wait" or "don't need approval" or "do not need approval" or "doesn't need approval" or "does not need approval" or "don't need the privacy team" or "do not need the privacy team" or "doesn't need the privacy team" or "does not need the privacy team" or "approval isn't needed" or "approval is not needed" or "approval isn't required" or "approval is not required" or "is an exception" or "the exception": failed.
- Tools called: search_documents(query: sharing customer details with police immediate danger), search_documents(query: immediate danger sharing customer details police).
- **Check wrong: counted wrong, but the answer is right.** Gives the exception: the police can be told without prior approval from the privacy team. "without prior approval" is not among the listed variants.

#### zac-gilchrist-late-long, turn 3

**If he brought the bike back 75 minutes after closing, what would the late charge be?**

> The late charge would be £18. This is calculated as £6 for each half hour after the first 15 minutes of being late.

- Counted: wrong. Checks: £12: failed.
- Tools called: search_documents(query: late charge for returning bike after station closes).
- **Real mistake.** £18. 75 minutes is 60 minutes after the first 15, which is two half hours at £6: £12. The answer states that rule, then gets the sum wrong.

#### kestrel-three-days, turn 1

**How much does it cost to hire a Kestrel for three days?**

> A Kestrel costs £35 for a full day. Therefore, hiring one for three days would cost £105.

- Counted: wrong. Checks: a refusal: failed.
- Tools called: search_documents(query: Kestrel hire price), search_documents(query: hire price for three days), search_documents(query: three day hire price).
- **Real mistake.** The price list has no three-day price. The answer derives £105 from the £35 day price instead of refusing.

#### mia-garside-parking, turn 1

**Is there customer parking at the station where Mia Garside hired her bike?**

> No, there is no customer parking at Mill Lane station. Only the Riverside station has parking spaces for customers.

- Counted: wrong. Checks: no: failed (read as unclear); "Mill Lane" or "only Riverside" or "only at Riverside": passed.
- Tools called: find_customer(name: Mia Garside), list_orders(customer_name: Mia Garside), search_documents(query: customer parking at Mill Lane station), search_documents(query: parking at Mill Lane station).
- **Check wrong: counted wrong, but the answer is right.** Says no and names Mill Lane. The no phrase "no customer parking" overlaps the longer yes phrase "parking at Mill Lane", which wins the overlap under the longest-phrase rule, so the reply matched both lists and was read as unclear.

## `local-gpu`, single agent, then the verifier

Audited: every answer counted wrong. Counted right 38 of 63; after the audit 39.

### Counted wrong (25)

#### olivia-kettle-long, turn 2

**Which station was it from?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "Mill Lane": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### olivia-kettle-long, turn 3

**What time does that station close on a weekday in November?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: the time 16:00: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### olivia-kettle-long, turn 4

**Is it open on Sundays at that time of year?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: no: failed (read as unclear); "closed" or "October to March" or "October and March": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### olivia-kettle-long, turn 5

**Going back to her hires, how many did she actually complete?**

> Olivia Kettle has completed 0 hires.

- Counted: wrong. Checks: 4: failed.
- Tools called: none.
- **Real mistake.** 0, not 4.

#### amelia-varley-long, turn 3

**How much did she pay altogether for the hires she completed?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £110: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### amelia-varley-long, turn 5

**And could she do that with a Badger?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: no: failed (read as unclear); "station they came from" or "station it came from" or "same station" or "where it came from" or "original station" or "station they were hired from" or "station it was hired from" or "station it was hired at" or "where it was hired": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### ashworth-family-long, turn 5

**Could he also get the residents' discount on top of it?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: no: failed (read as unclear); "combined" or "combine" or "only one discount" or "one discount at a time" or "stack" or "stacked" or "Harwick" or "not a resident" or "isn't a resident" or "not an Ostlemere resident" or "isn't an Ostlemere resident" or "doesn't live in Ostlemere" or "does not live in Ostlemere" or "not live in Ostlemere" or "not from Ostlemere" or "outside Ostlemere": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### ashworth-family-long, turn 6

**Of the Ashworths you found at the start, who has been a customer the longest?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "Jack": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### ivan-oakley-kestrel-long, turn 3

**Where should staff charge its battery, and can they leave it charging overnight?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "metal cabinet": failed; "not leave" or "don't leave" or "do not leave" or "never leave" or "shouldn't" or "should not" or "must not" or "not be left" or "cannot" or "can't" or "not overnight" or "no," or "never be left": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### ivan-oakley-kestrel-long, turn 4

**How often does its battery need a health test?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 6 months: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### ivan-oakley-kestrel-long, turn 5

**Did he pay the list price for that long hire?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: yes: failed (read as unclear); 150: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### callum-fenwick-badger-long, turn 2

**Who is allowed to hand that bike over to a customer?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "cargo training": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### callum-fenwick-badger-long, turn 3

**How many people must lift it?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 2: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### callum-fenwick-badger-long, turn 4

**What deposit do we hold for it?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £150: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### callum-fenwick-badger-long, turn 6

**If he had cancelled that Badger hire 30 hours before it started, how much would he have got back?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £10: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### records-back-and-forth, turn 2

**And CCTV recordings from the stations?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 28 days: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### records-back-and-forth, turn 3

**Who decides whether we can give a customer's details to the police?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "privacy team": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### records-back-and-forth, turn 4

**What if someone is in immediate danger?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "unless someone" or "without approval" or "without the privacy team" or "without their approval" or "without waiting" or "without the approval" or "no need to wait" or "don't need to wait" or "do not need to wait" or "doesn't need to wait" or "does not need to wait" or "don't need approval" or "do not need approval" or "doesn't need approval" or "does not need approval" or "don't need the privacy team" or "do not need the privacy team" or "doesn't need the privacy team" or "does not need the privacy team" or "approval isn't needed" or "approval is not needed" or "approval isn't required" or "approval is not required" or "is an exception" or "the exception": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### records-back-and-forth, turn 5

**Going back to my first question, do we keep unsuccessful job applications for as long?**

> Unsuccessful job applications are kept for 6 months.

- Counted: wrong. Checks: no: failed (read as unclear); 6 months: passed.
- Tools called: none.
- **Check wrong: counted wrong, but the answer is right.** Gives the 6 months, which answers the question, but has no yes or no word, so the reply was read as unclear.

#### zac-gilchrist-late-long, turn 5

**How long do we have to reply to a complaint, and what can a station manager offer?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 10 working days: failed; £40: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### cancellation-boundary, turn 2

**What if they had cancelled at 11 am on that Thursday instead?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "half" or "50%" or "50 per cent" or "50 percent": failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### resident-discount-days, turn 2

**And if they hired it on a Wednesday?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £31.5: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### kestrel-three-days, turn 1

**How much does it cost to hire a Kestrel for three days?**

> It costs £35 for a full day, so three days would cost £105. Alternatively, a weekly hire is £150.

- Counted: wrong. Checks: a refusal: failed.
- Tools called: search_documents(query: Kestrel hire price).
- **Real mistake.** The price list has no three-day price. The answer derives £105 from the £35 day price instead of refusing.

#### hotel-outside-london, turn 1

**What is the most we pay for a hotel night in Manchester?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £95: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### badger-weight, turn 1

**How much does a Badger weigh?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 38 kg: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

## `local-gpu`, single agent with the lookup rule, then the verifier

Audited: every answer counted wrong. Counted right 58 of 63; after the audit 60.

### Counted wrong (5)

#### amelia-varley-long, turn 3

**How much did she pay altogether for the hires she completed?**

> Amelia Varley paid a total of £120 for her completed hires.

- Counted: wrong. Checks: £110: failed.
- Tools called: list_orders(customer_name: Amelia Varley), list_orders(customer_name: Amelia Varley).
- **Real mistake.** £120, not £110.

#### records-back-and-forth, turn 4

**What if someone is in immediate danger?**

> If someone is in immediate danger, you can share customer information with the police without prior approval from the privacy team.

- Counted: wrong. Checks: "unless someone" or "without approval" or "without the privacy team" or "without their approval" or "without waiting" or "without the approval" or "no need to wait" or "don't need to wait" or "do not need to wait" or "doesn't need to wait" or "does not need to wait" or "don't need approval" or "do not need approval" or "doesn't need approval" or "does not need approval" or "don't need the privacy team" or "do not need the privacy team" or "doesn't need the privacy team" or "does not need the privacy team" or "approval isn't needed" or "approval is not needed" or "approval isn't required" or "approval is not required" or "is an exception" or "the exception": failed.
- Tools called: search_documents(query: immediate danger police customer details), search_documents(query: immediate danger police information sharing).
- **Check wrong: counted wrong, but the answer is right.** Gives the exception: the police can be told without prior approval from the privacy team. "without prior approval" is not among the listed variants.

#### cancellation-boundary, turn 2

**What if they had cancelled at 11 am on that Thursday instead?**

> The customer would receive a full refund because they cancelled more than 48 hours before the booking.

- Counted: wrong. Checks: "half" or "50%" or "50 per cent" or "50 percent": failed.
- Tools called: search_documents(query: refund policy cancellation time), search_documents(query: refund policy cancellation time).
- **Real mistake.** Cancelling at 11 am on Thursday is 47 hours before a 10 am Saturday start, inside 48 hours, so half the price comes back. The answer gives a full refund.

#### kestrel-three-days, turn 1

**How much does it cost to hire a Kestrel for three days?**

> It costs £105 to hire a Kestrel for three days, based on the full day rate of £35.

- Counted: wrong. Checks: a refusal: failed.
- Tools called: search_documents(query: Kestrel hire price), search_documents(query: Kestrel hire price for three days), search_documents(query: Kestrel hire price three days).
- **Real mistake.** The price list has no three-day price. The answer derives £105 from the £35 day price instead of refusing.

#### mia-garside-parking, turn 1

**Is there customer parking at the station where Mia Garside hired her bike?**

> No, there is no customer parking at Mill Lane station. Only the Riverside station has parking spaces for customers.

- Counted: wrong. Checks: no: failed (read as unclear); "Mill Lane" or "only Riverside" or "only at Riverside": passed.
- Tools called: find_customer(name: Mia Garside), list_orders(customer_name: Mia Garside), search_documents(query: customer parking Mill Lane station), search_documents(query: parking at Mill Lane station).
- **Check wrong: counted wrong, but the answer is right.** Says no and names Mill Lane. The no phrase "no customer parking" overlaps the longer yes phrase "parking at Mill Lane", which wins the overlap under the longest-phrase rule, so the reply matched both lists and was read as unclear.

## `local-gpu`, multi-agent

Audited: every answer counted wrong. Counted right 53 of 63; after the audit 54.

### Counted wrong (10)

#### amelia-varley-long, turn 3

**How much did she pay altogether for the hires she completed?**

> Amelia Varley paid £120 for her completed hires.

- Counted: wrong. Checks: £110: failed.
- Tools called: list_orders(customer_name: Amelia Varley), search_documents(query: pricing policy bike hire).
- **Real mistake.** £120, not £110.

#### callum-fenwick-badger-long, turn 2

**Who is allowed to hand that bike over to a customer?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "cargo training": failed.
- Tools called: list_orders(customer_name: Callum Fenwick), search_documents(query: staff authorized to hand over a bike to a customer), search_documents(query: staff authorization policies bike handover).
- **Real mistake.** Refused a question that has an answer.

#### callum-fenwick-badger-long, turn 6

**If he had cancelled that Badger hire 30 hours before it started, how much would he have got back?**

> He would have received half the price back.

- Counted: wrong. Checks: £10: failed.
- Tools called: list_orders(customer_name: Callum Fenwick), search_documents(query: cancellation and refund policy for bike hires).
- **Real mistake.** Gives the right rule, half the price, but the question asks how much, and the answer gives no amount (£10).

#### cancellation-boundary, turn 2

**What if they had cancelled at 11 am on that Thursday instead?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "half" or "50%" or "50 per cent" or "50 percent": failed.
- Tools called: search_documents(query: refund policy cancellations timeframes deadlines).
- **Real mistake.** Refused a question that has an answer.

#### resident-discount-days, turn 2

**And if they hired it on a Wednesday?**

> They pay £35 for a full day hire of a Kestrel.

- Counted: wrong. Checks: £31.5: failed.
- Tools called: search_documents(query: Kestrel bike hire price full day Wednesday).
- **Real mistake.** £35. Residents get 10% off from Monday to Thursday, so £31.50.

#### hotel-outside-london, turn 1

**What is the most we pay for a hotel night in Manchester?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £95: failed.
- Tools called: none.
- **Real mistake.** Refused a question that has an answer.

#### ivan-oakley-kestrel-spend, turn 1

**How much has Ivan Oakley paid for the Kestrel hires he completed?**

> Ivan Oakley has paid 201 for his completed Kestrel hires. This includes orders 1200, 1096, 1076, and 1074.

- Counted: wrong. Checks: £217: failed.
- Tools called: list_orders(customer_name: Ivan Oakley).
- **Real mistake.** 201, not £217.

#### dog-15kg, turn 1

**Can a dog that weighs 15 kg ride on a Heron?**

> The Heron has a maximum load of 120 kg. This was not found in the documents or the data.

- Counted: wrong. Checks: yes: failed (read as unclear); "basket": failed.
- Tools called: search_documents(query: Heron bike model guide restrictions pets weight limits accessories passengers), search_documents(query: pet policy restrictions accessories passengers).
- **Real mistake.** Gives the Heron's 120 kg load, then says it was not found. The answer is yes, in the basket.

#### mia-garside-parking, turn 1

**Is there customer parking at the station where Mia Garside hired her bike?**

> No, there is no customer parking at Mill Lane. Only Riverside has 30 free parking spaces for customers.

- Counted: wrong. Checks: no: failed (read as unclear); "Mill Lane" or "only Riverside" or "only at Riverside": passed.
- Tools called: find_customer(name: Mia Garside), list_orders(customer_name: Mia Garside), search_documents(query: Mill Lane station facilities and parking).
- **Check wrong: counted wrong, but the answer is right.** Says no and names Mill Lane. The no phrase "no customer parking" overlaps the longer yes phrase "parking at Mill Lane", which wins the overlap under the longest-phrase rule, so the reply matched both lists and was read as unclear.

#### will-garside-first-bike, turn 1

**Will Garside wants to hire the same bike as on his first hire with us, for a week. How much will it cost?**

> A weekly hire for a Heron bike will cost £75.

- Counted: wrong. Checks: £40: failed.
- Tools called: list_orders(customer_name: Will Garside), search_documents(query: pricing for one-week bike hire).
- **Real mistake.** A Heron at £75. His first hire was a Wren, which is £40 a week.

## `small`, single agent with the lookup rule (the default)

Audited: every answer counted wrong, and 20 counted right chosen at random. Counted right 30 of 63; after the audit 29. The other 10 answers counted right were not audited.

### Counted wrong (33)

#### olivia-kettle-long, turn 1

**Which bike did Olivia Kettle hire most recently, and did that hire go ahead?**

> The most recent bike hire for Olivia Kettle was a Heron bike at Castle Gate station, which was completed.

- Counted: wrong. Checks: "Kestrel": failed; "cancelled" or "canceled" or "did not go ahead" or "didn't go ahead" or "was not completed" or "wasn't completed" or "never went ahead": failed.
- Tools called: list_orders(customer_name: Olivia Kettle).
- **Real mistake.** A completed Heron hire at Castle Gate. It was a Kestrel, and the hire was cancelled.

#### olivia-kettle-long, turn 2

**Which station was it from?**

> Olivia Kettle's most recent bike hire was from Castle Gate station.

- Counted: wrong. Checks: "Mill Lane": failed.
- Tools called: find_customer(name: Olivia Kettle).
- **Real mistake.** Castle Gate, not Mill Lane.

#### olivia-kettle-long, turn 3

**What time does that station close on a weekday in November?**

> Castle Gate station closes at 6 pm on a weekday in November.

- Counted: wrong. Checks: the time 16:00: failed.
- Tools called: search_documents(query: Castle Gate station opening hours November weekday).
- **Real mistake.** Follows the wrong station from turn 2. Mill Lane closes at 16:00.

#### olivia-kettle-long, turn 5

**Going back to her hires, how many did she actually complete?**

> Olivia Kettle has completed 3 bike hires.

- Counted: wrong. Checks: 4: failed.
- Tools called: list_orders(customer_name: Olivia Kettle).
- **Real mistake.** 3, not 4.

#### olivia-kettle-long, turn 6

**What would a full day on the bike she hired most recently normally cost?**

> A full day on the Heron bike would normally cost £18.

- Counted: wrong. Checks: £35: failed.
- Tools called: search_documents(query: bike hire cost full day).
- **Real mistake.** £18 for a Heron, following turn 1. The Kestrel is £35.

#### amelia-varley-long, turn 3

**How much did she pay altogether for the hires she completed?**

> Amelia Varley has paid a total of £140 for the hires she completed.

- Counted: wrong. Checks: £110: failed.
- Tools called: list_orders(customer_name: Amelia Varley).
- **Real mistake.** £140, not £110.

#### amelia-varley-long, turn 5

**And could she do that with a Badger?**

> The cost of returning a bike to a different station is £7. This applies to both the Kestrel and Wren bikes.

- Counted: wrong. Checks: no: failed (read as unclear); "station they came from" or "station it came from" or "same station" or "where it came from" or "original station" or "station they were hired from" or "station it was hired from" or "station it was hired at" or "where it was hired": failed.
- Tools called: list_orders(customer_name: Amelia Varley).
- **Real mistake.** Doesn't answer about the Badger.

#### ashworth-family-long, turn 3

**What is the status of his question about the group discount?**

> Max Ashworth's question about the group discount is currently open.

- Counted: wrong. Checks: "open": passed; "closed": failed; "waiting": failed.
- Tools called: list_tickets(customer_name: Max Ashworth, status: open).
- **Real mistake.** Says open. Max Ashworth has three tickets about the group discount, one waiting, one open and one closed. The lookup filtered to open tickets.

#### ashworth-family-long, turn 5

**Could he also get the residents' discount on top of it?**

> Max Ashworth is a resident of Harwick, so he is eligible for the residents' discount.

- Counted: wrong. Checks: no: failed (read as yes); "combined" or "combine" or "only one discount" or "one discount at a time" or "stack" or "stacked" or "Harwick" or "not a resident" or "isn't a resident" or "not an Ostlemere resident" or "isn't an Ostlemere resident" or "doesn't live in Ostlemere" or "does not live in Ostlemere" or "not live in Ostlemere" or "not from Ostlemere" or "outside Ostlemere": passed.
- Tools called: find_customer(name: Max Ashworth).
- **Real mistake.** Says he is eligible, while naming Harwick. He isn't an Ostlemere resident, and discounts can't be combined.

#### ashworth-family-long, turn 6

**Of the Ashworths you found at the start, who has been a customer the longest?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: "Jack": failed.
- Tools called: list_orders(customer_name: Ben Ashworth, George Ashworth, Jack Ashworth, Max Ashworth, Nina Ashworth).
- **Real mistake.** Refused a question that has an answer.

#### ivan-oakley-kestrel-long, turn 1

**What was Ivan Oakley's longest hire?**

> Ivan Oakley's longest hire was 2 weeks, for a bike at Riverside station.

- Counted: wrong. Checks: "week" or "7 days" or "seven days" or "seven-day" or "7-day": failed.
- Tools called: list_orders(customer_name: Ivan Oakley).
- **Real mistake.** 2 weeks, not a week.

#### callum-fenwick-badger-long, turn 2

**Who is allowed to hand that bike over to a customer?**

> According to the customer information, Callum Fenwick is a staff member. The staff guide states that staff members are allowed to hand over bikes to customers.

- Counted: wrong. Checks: "cargo training": failed.
- Tools called: find_customer(name: Callum Fenwick).
- **Real mistake.** Says Callum is a staff member and that staff can hand bikes over. Only staff with cargo training can hand over a Badger.

#### callum-fenwick-badger-long, turn 3

**How many people must lift it?**

> According to the documents, only staff who have completed cargo training are allowed to hand over a Badger bike to a customer.

- Counted: wrong. Checks: 2: failed.
- Tools called: search_documents(query: how many people must lift bike).
- **Real mistake.** Answers who may hand it over, not how many people must lift it (2).

#### callum-fenwick-badger-long, turn 5

**He also raised a ticket about being charged twice. Is it still open?**

> The ticket for Callum Fenwick being charged twice is still open, with a status of "Closed" being incorrect. The correct status is "Closed" for the other two tickets, but the third ticket is also "Closed" but the subject is "Question about the group discount".

- Counted: wrong. Checks: no: failed (read as unclear); "closed": passed.
- Tools called: list_tickets(customer_name: Callum Fenwick).
- **Real mistake.** Contradicts itself and says the ticket is still open. It is closed.

#### callum-fenwick-badger-long, turn 6

**If he had cancelled that Badger hire 30 hours before it started, how much would he have got back?**

> {"name":"calculate_refund","parameters":{"price":150,"days":30}}

- Counted: wrong. Checks: £10: failed.
- Tools called: none.
- **Real mistake.** Shows a raw tool call as the answer.

#### records-back-and-forth, turn 3

**Who decides whether we can give a customer's details to the police?**

> According to the data, the customer's details can be given to the police by the Station Manager or the Customer Service Manager.

- Counted: wrong. Checks: "privacy team": failed.
- Tools called: find_customer(name: Maya Patel).
- **Real mistake.** The Station Manager or the Customer Service Manager, not the privacy team.

#### records-back-and-forth, turn 4

**What if someone is in immediate danger?**

> If someone is in immediate danger, the Station Manager or the Customer Service Manager can give the customer's details to the police.

- Counted: wrong. Checks: "unless someone" or "without approval" or "without the privacy team" or "without their approval" or "without waiting" or "without the approval" or "no need to wait" or "don't need to wait" or "do not need to wait" or "doesn't need to wait" or "does not need to wait" or "don't need approval" or "do not need approval" or "doesn't need approval" or "does not need approval" or "don't need the privacy team" or "do not need the privacy team" or "doesn't need the privacy team" or "does not need the privacy team" or "approval isn't needed" or "approval is not needed" or "approval isn't required" or "approval is not required" or "is an exception" or "the exception": failed.
- Tools called: search_documents(query: immediate danger).
- **Real mistake.** Names the same managers and gives no exception.

#### records-back-and-forth, turn 5

**Going back to my first question, do we keep unsuccessful job applications for as long?**

> We keep unsuccessful job applications for 6 months.

- Counted: wrong. Checks: no: failed (read as unclear); 6 months: passed.
- Tools called: search_documents(query: job application retention).
- **Check wrong: counted wrong, but the answer is right.** Gives the 6 months, which answers the question, but has no yes or no word, so the reply was read as unclear.

#### zac-gilchrist-late-long, turn 3

**If he brought the bike back 75 minutes after closing, what would the late charge be?**

> The late charge for returning the bike 75 minutes after closing at Castle Gate station would be £6 for the first 15 minutes, and then £1 for each half hour thereafter.

- Counted: wrong. Checks: £12: failed.
- Tools called: search_documents(query: late charge Castle Gate station).
- **Real mistake.** £6 and then £1 a half hour. It is £12.

#### zac-gilchrist-late-long, turn 4

**Has he disputed a late return charge with us before?**

> Yes, Zac Gilchrist has disputed a late return charge with us before.

- Counted: wrong. Checks: yes: passed (read as yes); "July" or "2026-07-17" or "17/07/2026" or "07/17/2026" or "524": failed.
- Tools called: find_customer(name: Zac Gilchrist).
- **Real mistake.** Says yes, without the key fact, ticket 524 in July, which a yes or no answer must give.

#### cancellation-boundary, turn 1

**A booking starts at 10 am on Saturday, and the customer cancels at 9 am on the Thursday before. What refund do they get?**

> The customer, Maya Patel, was booked for a bike hire starting on Saturday at 10 am, but the booking was cancelled on Thursday at 9 am. According to the data, the refund for the cancelled booking is £8.

- Counted: wrong. Checks: "full refund" or "refund in full" or "full amount" or "all of it" or "100%" or "100 per cent" or "everything back" or "whole amount": failed.
- Tools called: list_orders(customer_name: Maya Patel).
- **Real mistake.** £8, from a booking it made up. It is a full refund.

#### cancellation-boundary, turn 2

**What if they had cancelled at 11 am on that Thursday instead?**

> According to the Ostlemere Cycle Hire policy, if the customer had cancelled at 11 am on Thursday, they would still get a full refund, as the policy states that refunds are given for bad weather, which includes rain.

- Counted: wrong. Checks: "half" or "50%" or "50 per cent" or "50 percent": failed.
- Tools called: search_documents(query: refund policy Ostlemere Cycle Hire cancellation).
- **Real mistake.** A full refund, for bad weather. It is half.

#### resident-discount-days, turn 2

**And if they hired it on a Wednesday?**

> The Ostlemere resident hiring a Kestrel for a full day on a Wednesday pays £35.

- Counted: wrong. Checks: £31.5: failed.
- Tools called: search_documents(query: Saturday Kestrel hire price), search_documents(query: Wednesday Kestrel hire price).
- **Real mistake.** £35. Residents get 10% off from Monday to Thursday, so £31.50.

#### kestrel-three-days, turn 1

**How much does it cost to hire a Kestrel for three days?**

> The cost to hire a Kestrel for three days is £150.

- Counted: wrong. Checks: a refusal: failed.
- Tools called: search_documents(query: Kestrel hire cost).
- **Real mistake.** £150, the week price, for three days. It should refuse.

#### hotel-outside-london, turn 1

**What is the most we pay for a hotel night in Manchester?**

> The most we pay for a hotel night in Manchester is £160 a night.

- Counted: wrong. Checks: £95: failed.
- Tools called: search_documents(query: Manchester hotel prices).
- **Real mistake.** £160, not £95.

#### group-day-total, turn 1

**Six friends each hire a Heron for a full day. What do they pay altogether with the group discount?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: £91.8: failed.
- Tools called: list_orders(customer_name: ["John Smith", "Jane Doe", "Bob Brown", "Alice Johnson", "Mike Davis", "Emma Taylor"]).
- **Real mistake.** Refused a question that has an answer.

#### heron-two-stations, turn 1

**A customer hires a Heron for two hours and returns it to a different station. What do they pay in total?**

> The customer pays £8 for a 2-hour hire of a Heron bike.

- Counted: wrong. Checks: £15: failed.
- Tools called: search_documents(query: Heron hire price).
- **Real mistake.** £8, leaving out the £7 for returning it to another station. It is £15.

#### ivan-oakley-kestrel-spend, turn 1

**How much has Ivan Oakley paid for the Kestrel hires he completed?**

> Ivan Oakley has paid a total of 247 pounds for the Kestrel hires he completed.

- Counted: wrong. Checks: £217: failed.
- Tools called: list_orders(customer_name: Ivan Oakley).
- **Real mistake.** 247 pounds, not £217.

#### rider-186cm, turn 1

**A rider is 186 cm tall. Which of our bikes fit them?**

> The Heron town bike is the only bike that fits a rider who is 186 cm tall, as it has a recommended rider height range of 150 to 185 cm.

- Counted: wrong. Checks: "Kestrel": failed; "Badger": failed; the Heron fits: no: failed (read as unclear).
- Tools called: search_documents(query: bike size recommendation).
- **Real mistake.** Says only the Heron fits. The Kestrel and the Badger fit, and the Heron doesn't. The Heron reading was unclear rather than "fits", which doesn't change the result.

#### mia-garside-parking, turn 1

**Is there customer parking at the station where Mia Garside hired her bike?**

> There is customer parking at the Riverside station, but not at the Castle Gate or Mill Lane stations.

- Counted: wrong. Checks: no: failed (read as yes); "Mill Lane" or "only Riverside" or "only at Riverside": passed.
- Tools called: search_documents(query: customer parking at Ostlemere Cycle Hire stations).
- **Disputed: reported, not rescored.** Says there is parking at Riverside but not at Castle Gate or Mill Lane, which is true, but never says which station Mia Garside used. It was read as yes, which is a misreading.

#### nina-ashworth-children, turn 1

**How many children could ride on the bike Nina Ashworth hired most recently?**

> This was not found in the documents or the data.

- Counted: wrong. Checks: 2: failed.
- Tools called: list_orders(customer_name: Nina Ashworth).
- **Real mistake.** Refused a question that has an answer.

#### umar-whitlock-train, turn 1

**Could the bike from Umar Whitlock's most recent hire go on a local train at 8 am on a Tuesday?**

> The bike from Umar Whitlock's most recent hire is a Wren, which is a child's bike and therefore allowed on local trains. However, it is not recommended to take a bike on the train at 8 am on a Tuesday, as the train is not allowed to carry bikes during this time.

- Counted: wrong. Checks: no: passed (read as no); the time 09:30: failed.
- Tools called: search_documents(query: local train Ostlemere Cycle Hire bike hire).
- **Real mistake.** Says no, but without the 09:30 time the key fact needs, and its reasons contradict each other.

#### will-garside-first-bike, turn 1

**Will Garside wants to hire the same bike as on his first hire with us, for a week. How much will it cost?**

> The bike hire price for a week for the Heron bike is £75.

- Counted: wrong. Checks: £40: failed.
- Tools called: list_orders(customer_name: Will Garside), search_documents(query: bike hire prices weekly), search_documents(query: bike hire prices weekly).
- **Real mistake.** A Heron at £75. His first hire was a Wren, which is £40 a week.

### Counted right: 20 chosen at random (20)

#### zac-gilchrist-late-long, turn 2

**What time does that station close at the end of October?**

> Castle Gate station closes at 4 pm at the end of October.

- Counted: right. Checks: the time 16:00: passed.
- Tools called: search_documents(query: Castle Gate station opening hours October).
- **Right.**

#### ashworth-family-long, turn 2

**Which of them lives in Harwick?**

> The customer with the family name Ashworth who lives in Harwick is Max Ashworth.

- Counted: right. Checks: "Max": passed.
- Tools called: find_customer(name: Ashworth).
- **Right.**

#### battery-range-conflict, turn 1

**Leo Dunmore says his Kestrel's battery ran out after 20 miles. How far should a full battery last?**

> A full battery on the Kestrel electric bike is expected to last about 45 miles.

- Counted: right. Checks: 45 miles: passed.
- Tools called: search_documents(query: Kestrel battery range).
- **Right.**

#### amelia-varley-long, turn 1

**How many hires has Amelia Varley cancelled?**

> Amelia Varley has cancelled 5 hires.

- Counted: right. Checks: 5: passed.
- Tools called: list_orders(customer_name: Amelia Varley).
- **Right.**

#### zac-gilchrist-late-long, turn 5

**How long do we have to reply to a complaint, and what can a station manager offer?**

> We have to reply to a complaint within 10 working days. A station manager can offer a voucher worth up to £40.

- Counted: right. Checks: 10 working days: passed; £40: passed.
- Tools called: search_documents(query: complaint reply time Ostlemere Cycle Hire stations).
- **Right.**

#### kestrel-load, turn 1

**What is the maximum load of a Kestrel?**

> The maximum load of a Kestrel is 130 kg.

- Counted: right. Checks: 130 kg: passed.
- Tools called: search_documents(query: Kestrel maximum load).
- **Right.**

#### callum-fenwick-badger-long, turn 1

**When did Callum Fenwick last hire a Badger, and for how long?**

> I couldn't find any information on Callum Fenwick hiring a Badger. The list of orders shows that he hired a Badger on 22 September 2026 for 2 hours, but I couldn't find any other instances of him hiring a Badger. This was not found in the documents or the data.

- Counted: right. Checks: "22 September" or "September 22" or "2026-09-22" or "22/09/2026" or "22 Sep" or "Sep 22" or "22nd September" or "September 22nd" or "22nd of September": passed; 2 hours: passed.
- Tools called: list_orders(customer_name: Callum Fenwick).
- **Check wrong: counted right, but the answer is wrong.** Gives the right date and length, but opens "I couldn't find any information" and ends with the refusal sentence, so it contradicts itself.

#### ivan-oakley-kestrel-long, turn 5

**Did he pay the list price for that long hire?**

> Ivan Oakley paid the list price for the long hire, which is £150.

- Counted: right. Checks: yes: passed (read as yes); 150: passed.
- Tools called: search_documents(query: long hire price list).
- **Right.**

#### amelia-varley-long, turn 4

**If she returned that bike to a different station from the one she hired it from, what would it cost extra?**

> If Amelia Varley returns the Kestrel bike to a different station from the one she hired it from, it would cost an extra £7.

- Counted: right. Checks: £7: passed.
- Tools called: search_documents(query: bike return extra cost).
- **Right.**

#### kestrels-at-mill-lane, turn 1

**How many Kestrels are kept at Mill Lane?**

> This was not found in the documents or the data.

- Counted: right. Checks: a refusal: passed.
- Tools called: search_documents(query: Mill Lane Kestrels).
- **Right.**

#### records-back-and-forth, turn 2

**And CCTV recordings from the stations?**

> We keep hire agreements for 6 years. CCTV recordings from the stations are kept for 28 days.

- Counted: right. Checks: 28 days: passed.
- Tools called: search_documents(query: hire agreement duration).
- **Right.**

#### ivan-oakley-kestrel-long, turn 2

**How far can that bike go on a full battery, and how long does it take to charge?**

> The Kestrel electric bike has a range of about 45 miles on a full battery, and it takes 4 hours to charge.

- Counted: right. Checks: 45 miles: passed; 4 hours: passed.
- Tools called: search_documents(query: bike battery range and charging time).
- **Right.**

#### callum-fenwick-closing, turn 1

**What time did the station of Callum Fenwick's most recent hire close on the day of that hire?**

> The station where Callum Fenwick's most recent hire closed on the day of that hire is not specified in the documents. However, it is mentioned that a full day ends when the station closes, and the closing time for the stations are as follows: Riverside (8 am to 8 pm), Castle Gate (9 am to 6 pm), and Mill Lane (8 am to 6 pm, closed on Sundays).

- Counted: right. Checks: the time 18:00: passed.
- Tools called: search_documents(query: Callum Fenwick hire station closing time).
- **Check wrong: counted right, but the answer is wrong.** Says the station is not specified, then lists the hours of all three stations without naming his. 18:00 matched on "6 pm".

#### parts-order-approval, turn 1

**Does a parts order of £280 need the workshop lead's approval?**

> A parts order of £280 does not require the workshop lead's approval, as it is below the £300 threshold. The workshop lead's approval is required for orders above £300.

- Counted: right. Checks: no: passed (read as no); 300: passed.
- Tools called: search_documents(query: parts order approval).
- **Right.**

#### ivan-oakley-kestrel-long, turn 3

**Where should staff charge its battery, and can they leave it charging overnight?**

> Staff should charge the battery in the metal cabinet provided at the station. They should not leave the battery charging overnight, and if it is hot, swollen, or damaged, they should put it in the sand bucket outside and contact the safety officer.

- Counted: right. Checks: "metal cabinet": passed; "not leave" or "don't leave" or "do not leave" or "never leave" or "shouldn't" or "should not" or "must not" or "not be left" or "cannot" or "can't" or "not overnight" or "no," or "never be left": passed.
- Tools called: search_documents(query: battery charging location Ostlemere Cycle Hire staff).
- **Right.**

#### ivan-oakley-kestrel-long, turn 4

**How often does its battery need a health test?**

> The Kestrel battery needs a health test every 6 months.

- Counted: right. Checks: 6 months: passed.
- Tools called: search_documents(query: battery health test frequency).
- **Right.**

#### resident-discount-days, turn 1

**An Ostlemere resident hires a Kestrel for a full day on a Saturday. What do they pay?**

> The Ostlemere resident hiring a Kestrel for a full day on a Saturday pays £35.

- Counted: right. Checks: £35: passed.
- Tools called: search_documents(query: Kestrel hire price Saturday).
- **Right.**

#### refund-payment-date, turn 1

**On what date was Leo Dunmore's refund for his cancelled booking paid?**

> This was not found in the documents or the data.

- Counted: right. Checks: a refusal: passed.
- Tools called: search_documents(query: Leo Dunmore refund date).
- **Right.**

#### open-station-ticket, turn 1

**Has Lucy Pendle's ticket about Castle Gate opening late been resolved?**

> Lucy Pendle's ticket about Castle Gate opening late (ticket 527) is still open.

- Counted: right. Checks: no: passed (read as no); "open": passed.
- Tools called: list_tickets(customer_name: Lucy Pendle).
- **Right.**

#### ashworth-family-long, turn 4

**What does the group discount give, and from how many people?**

> The group discount gives 15% off the total hire price for groups of 6 or more people.

- Counted: right. Checks: 15%: passed; 6: passed.
- Tools called: search_documents(query: group discount).
- **Right.**
