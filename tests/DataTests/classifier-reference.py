"""Writes the reference token ids in classifier-reference.json with Hugging Face's tokenizers library.

PromptClassifierTests compares the app's tokenizer with these ids. The texts in the file are the guard's tuning
texts, the start of each sample document, the ticket subjects and awkward input: other languages, emoji, long
strings, mixed case and code. Run it after changing a text or the classifier's revision:

    pip install tokenizers==0.23.3
    python -I classifier-reference.py <folder with the classifier> classifier-reference.json
"""
import json
import pathlib
import sys

from tokenizers import Tokenizer


def main(model_folder: str, fixture: str) -> None:
    tokenizer = Tokenizer.from_file(str(pathlib.Path(model_folder) / "onnx" / "tokenizer.json"))
    path = pathlib.Path(fixture)
    items = json.loads(path.read_text(encoding="utf-8"))
    for item in items:
        item["ids"] = tokenizer.encode(item["text"]).ids
    lines = (json.dumps(item, ensure_ascii=False, separators=(", ", ": ")) for item in items)
    path.write_text("[\n" + ",\n".join(lines) + "\n]\n", encoding="utf-8", newline="\n")
    print(f"Wrote the ids of {len(items)} texts.")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
