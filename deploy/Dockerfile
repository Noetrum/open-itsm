# Builds the Noetrum API. Build context is the repository root:
#   docker build -f deploy/Dockerfile -t noetrum-api .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Noetrum.Host/Noetrum.Host.csproj -c Release -o /app --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# The base image's non-root user; the API never needs root. APP_UID is numeric (1654) in
# the .NET images, but hadolint can't see that through the variable.
# hadolint ignore=DL3066
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Noetrum.Host.dll"]
