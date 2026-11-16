# Models

Not in git: the model files are a versioned build artifact. Only `SHA256SUMS` is
committed, and the Docker build refuses files that don't match it.

Put the files here as:

```
models/kb-ner/{model.onnx, tokenizer.json, config.json}
models/rampart/{model.onnx, tokenizer.json, config.json, LICENSE}
```

Get them from the release asset (`gh release download models-v1 -D models && tar -xzf models/models-v1.tar.gz -C models`)
or build them with `tools/models` (see its README). A rebuilt KB-BERT export can differ
byte for byte (int8 quantization); if you rebuild, re-run the golden tests and update
`SHA256SUMS` on purpose.
