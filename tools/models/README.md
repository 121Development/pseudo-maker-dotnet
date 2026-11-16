# Building the models

Python is needed here, once, at build time — never in the deployed service.

```
DOCKER_BUILDKIT=1 docker build -f tools/models/Dockerfile -o out/models tools/models
```

This exports KB-BERT to int8 ONNX (checking it against PyTorch), downloads Rampart and writes
`out/models/SHA256SUMS`. Publish the result as a versioned artifact (e.g. a release asset
`models-v1.tar.gz`) and deploy from that, so every build uses the same files.

The int8 export is not guaranteed to be byte-identical between runs or library versions. If you
replace the models, run the golden tests (`dotnet test`), regenerate the golden files from the
Python reference if needed, and update `models/SHA256SUMS` in the same commit.
