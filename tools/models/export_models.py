"""Build the two ONNX models pseudo-maker uses. Build time only: the .NET app never runs Python.

    python -I export_models.py OUT_DIR

Writes:
  OUT_DIR/kb-ner/   KBLab/bert-base-swedish-cased-ner exported to ONNX + dynamic int8
  OUT_DIR/rampart/  nationaldesignstudio/rampart q4 ONNX, downloaded as published
  OUT_DIR/SHA256SUMS

Checks that the int8 KB model agrees with PyTorch on sample sentences (≥ 98% of tokens).
Needs: requirements.txt (torch CPU, transformers, onnx, onnxruntime, huggingface_hub).
"""
from __future__ import annotations

import hashlib
import json
import shutil
import sys
import tempfile
from pathlib import Path

KB_ID = "KBLab/bert-base-swedish-cased-ner"
RAMPART_ID = "nationaldesignstudio/rampart"

SAMPLES = [
    "Anna-Karin Lindqvist arbetar på Nordström Bygg AB i Malmö.",
    "Per Åkessons kontor ligger på Drottninggatan 5 i Stockholm.",
    "Mötet med Volvo Personvagnar och Ica Gruppen hölls i Västerås.",
    "Handläggare Johanna Ek kontaktade Försäkringskassan om Mohammed Al-Hassan.",
    "Erik von Platen från Ericsson deltog via Teams den 15 januari.",
]


def export_kb(dest: Path) -> None:
    import onnxruntime as ort
    import torch
    from onnxruntime.quantization import QuantType, quantize_dynamic
    from transformers import AutoModelForTokenClassification, AutoTokenizer

    dest.mkdir(parents=True, exist_ok=True)
    tok = AutoTokenizer.from_pretrained(KB_ID, use_fast=True)
    model = AutoModelForTokenClassification.from_pretrained(KB_ID).eval()
    # The KB tokenizer must stay cased and keep å/ä/ö.
    if tok.backend_tokenizer.normalizer.normalize_str("Åkesson ÄÖ") != "Åkesson ÄÖ":
        sys.exit("KB tokenizer normalizer changes text")
    with tempfile.TemporaryDirectory() as tmp:
        fp32 = Path(tmp) / "model_fp32.onnx"
        enc = tok(SAMPLES[0], return_tensors="pt")
        torch.onnx.export(
            model, (enc["input_ids"], enc["attention_mask"], enc["token_type_ids"]), str(fp32),
            input_names=["input_ids", "attention_mask", "token_type_ids"], output_names=["logits"],
            dynamic_axes={n: {0: "batch", 1: "seq"} for n in ("input_ids", "attention_mask", "token_type_ids", "logits")},
            opset_version=17, dynamo=False,
        )
        quantize_dynamic(str(fp32), str(dest / "model.onnx"), weight_type=QuantType.QInt8)
    tok.backend_tokenizer.save(str(dest / "tokenizer.json"))
    # Same config.json as the Python version (the .NET tagger runs KBLab models one window per call).
    cfg = {"id2label": {str(k): v for k, v in model.config.id2label.items()}, "source": KB_ID}
    (dest / "config.json").write_text(json.dumps(cfg, ensure_ascii=False, indent=2), encoding="utf-8")

    sess = ort.InferenceSession(str(dest / "model.onnx"), providers=["CPUExecutionProvider"])
    same = total = 0
    for s in SAMPLES:
        e = tok(s, return_tensors="pt")
        with torch.no_grad():
            ref = model(**e).logits[0].argmax(-1).numpy()
        out = sess.run(None, {k: e[k].numpy() for k in ("input_ids", "attention_mask", "token_type_ids")})[0][0].argmax(-1)
        same += int((ref == out).sum())
        total += len(ref)
    print(f"kb-ner: token agreement with PyTorch {same / total:.1%}")
    if same / total < 0.98:
        sys.exit("int8 export disagrees with PyTorch on more than 2% of tokens")


def fetch_rampart(dest: Path) -> None:
    from huggingface_hub import hf_hub_download

    dest.mkdir(parents=True, exist_ok=True)
    for remote, local in (("onnx/model_q4.onnx", "model.onnx"), ("tokenizer.json", "tokenizer.json"),
                          ("config.json", "config.json"), ("LICENSE", "LICENSE")):
        shutil.copyfile(hf_hub_download(RAMPART_ID, remote), dest / local)


def main() -> None:
    out = Path(sys.argv[1])
    export_kb(out / "kb-ner")
    fetch_rampart(out / "rampart")
    lines = []
    for f in sorted(p for p in out.rglob("*") if p.is_file() and p.name != "SHA256SUMS"):
        lines.append(f"{hashlib.sha256(f.read_bytes()).hexdigest()}  {f.relative_to(out).as_posix()}")
    (out / "SHA256SUMS").write_text("\n".join(lines) + "\n")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
