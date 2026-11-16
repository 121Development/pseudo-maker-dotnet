# Builds the model files in a throw-away container; nothing from here reaches the app image.
#   DOCKER_BUILDKIT=1 docker build -f tools/models/Dockerfile -o out/models tools/models
FROM python:3.12-slim AS build
WORKDIR /work
COPY requirements.txt export_models.py ./
RUN pip install --no-cache-dir -r requirements.txt && python -I export_models.py /models

FROM scratch
COPY --from=build /models /
