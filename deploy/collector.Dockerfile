# Builds the on-prem discovery collector. Build context is the repository root:
#   docker build -f deploy/collector.Dockerfile -t noetrum-collector .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Connectors/Noetrum.Connectors.Collector/Noetrum.Connectors.Collector.csproj -c Release -o /app --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
# For signing in to Windows with Kerberos.
# hadolint ignore=DL3008
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*
COPY --from=build /app .
# The ids of known devices and SSH host keys; mount a volume here. A new volume takes over the directory's owner.
RUN mkdir /state && chown "$APP_UID" /state
ENV Scan__StatePath=/state
VOLUME /state
# The base image's non-root user, as in deploy/Dockerfile.
# hadolint ignore=DL3066
USER $APP_UID
ENTRYPOINT ["dotnet", "Noetrum.Connectors.Collector.dll"]
