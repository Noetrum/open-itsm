# Builds the Teams and Slack connector. Build context is the repository root:
#   docker build -f deploy/chat-connector.Dockerfile -t noetrum-chat-connector .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Connectors/Noetrum.Connectors.Chat/Noetrum.Connectors.Chat.csproj -c Release -o /app --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# How far each channel has got; mount a volume here. A new volume takes over the directory's owner.
RUN mkdir /state && chown "$APP_UID" /state
ENV Chat__StatePath=/state/channels.json
VOLUME /state
# The base image's non-root user, as in deploy/Dockerfile.
# hadolint ignore=DL3066
USER $APP_UID
ENTRYPOINT ["dotnet", "Noetrum.Connectors.Chat.dll"]
