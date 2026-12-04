# 12. Choose where local models run, and which ones

**Status:** accepted, December 2026

## Context

The app started Ollama in a container without access to the graphics card, so the model ran on the processor. That works on any computer, but it is slow, and only small models are practical. Some people already have Ollama installed, and some have a graphics card that can run a much better model.

## Decision

Two settings in the [AppHost settings](../../src/AppHost/appsettings.json), each with a default that works on any computer.

**Where the model runs** (`Ollama:Mode`):

| Mode | Meaning |
|---|---|
| `Cpu` (default) | Ollama in a container, on the processor |
| `Gpu` | The same container, with an NVIDIA graphics card |
| `Existing` | An Ollama that is already running, at `Ollama:Endpoint` |

**Which models it uses** (`Ollama:Profile`):

| Profile | Chat model | Suits |
|---|---|---|
| `small` (default) | `llama3.2:3b` | Any computer. It trades quality for portability. |
| `local-gpu` | `gemma4:26b` | An NVIDIA card with 24 GB of memory. The app uses about 20 GB, including the embedding model. |

### How the model was chosen

Every candidate answered 20 questions about tools, and 25 about documents. None of them are in the golden set, and the passages were shuffled so that guessing didn't help. All ran on the same RTX 5090 Laptop card (24 GB), one at a time, with a context of 8,192 tokens.

| Model | Chose the right tool | Correct answer | Every statement quote-verified | Refused when there was no answer |
|---|---|---|---|---|
| `gemma4:26b` (chosen) | 19 of 20 | 20 of 20 | 20 of 20 | 5 of 5 |
| `qwen3.6:27b` | 16 of 20 | 20 of 20 | 20 of 20 | 5 of 5 |
| `gpt-oss:20b`, low reasoning | 18 of 20 | 20 of 20 | 16 of 20 | 5 of 5 |
| `llama3.2:3b` | 18 of 20 | 19 of 20 | 16 of 20 | 4 of 5 |

These are small tests, so a difference of one or two means little. The tools were made up for the test. Stage 3 will measure the real ones.

Reasoning is turned off for local models. With it on, `gemma4:26b` was about three times slower, and chose the right tool 17 times instead of 19.

## Consequences

- A fresh clone works as before, and downloads the same models.
- The [evaluation](../evaluation.md) runs on each profile and publishes both. The 80% quality bar applies to `local-gpu`, and the `small` results are published as they are.
- The first question waits for the model to load, which can take two minutes for `local-gpu`. Ollama unloads a model after five minutes without use.
- `Existing` mode doesn't download models, so the Ollama needs both models of the profile.
