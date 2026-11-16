# syntax=docker/dockerfile:1.7
#
# pseudo-maker (.NET): web UI for Swedish/English PII anonymization of documents.
# The runtime image has only the .NET runtime, the app and the model files: no Python,
# no shell, no package manager. It runs as a non-root user and needs no network.
#
#   models/   must hold the model files matching models/SHA256SUMS (see models/README.md)
#   docker compose up -d --build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY global.json Directory.Build.props PseudoMaker.slnx ./
COPY src ./src
# One architecture only: ONNX Runtime ships native libraries for every platform otherwise (+200 MB).
RUN dotnet publish src/PseudoMaker.Web -c Release -o /app -a $TARGETARCH --no-self-contained -p:UseAppHost=true

# Refuse model files that differ from the versioned checksums.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS models
WORKDIR /models
COPY models/SHA256SUMS ./
COPY models/kb-ner ./kb-ner
COPY models/rampart ./rampart
RUN sha256sum -c SHA256SUMS && rm SHA256SUMS

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app ./
COPY --from=models /models ./models
ENV ASPNETCORE_URLS=http://0.0.0.0:8765 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_gcServer=0 \
    Logging__LogLevel__Default=Warning \
    Logging__LogLevel__Microsoft.Hosting.Lifetime=Information
EXPOSE 8765
USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 CMD ["/app/PseudoMaker.Web", "--healthcheck"]
ENTRYPOINT ["/app/PseudoMaker.Web"]
