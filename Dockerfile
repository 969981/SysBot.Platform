# syntax=docker/dockerfile:1
# Independent toolchains; no host Docker socket or device access required.
FROM devkitpro/devkita64@sha256:1fc388c3a0d34bd2045a6dadcb1020e069d5f876a187fd705de14b4440c00282 AS firmware
USER root
RUN apt-get update && apt-get install -y --no-install-recommends git python3 ca-certificates && rm -rf /var/lib/apt/lists/*
COPY scripts/docker-entrypoint.sh /usr/local/bin/sysbot-build
RUN chmod 0755 /usr/local/bin/sysbot-build
ENV SYSBOT_TOOLCHAIN=firmware
ENTRYPOINT ["/usr/local/bin/sysbot-build"]
CMD ["help"]

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS sdk
USER root
RUN apt-get update && apt-get install -y --no-install-recommends git python3 ca-certificates && rm -rf /var/lib/apt/lists/*
COPY scripts/docker-entrypoint.sh /usr/local/bin/sysbot-build
RUN chmod 0755 /usr/local/bin/sysbot-build
ENV SYSBOT_TOOLCHAIN=sdk DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
ENTRYPOINT ["/usr/local/bin/sysbot-build"]
CMD ["help"]
