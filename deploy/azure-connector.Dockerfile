# Builds the Microsoft Azure connector. Build context is the repository root:
#   docker build -f deploy/azure-connector.Dockerfile -t noetrum-azure-connector .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Connectors/Noetrum.Connectors.Azure/Noetrum.Connectors.Azure.csproj -c Release -o /app --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# The base image's non-root user, as in deploy/Dockerfile.
# hadolint ignore=DL3066
USER $APP_UID
ENTRYPOINT ["dotnet", "Noetrum.Connectors.Azure.dll"]
