# Builds Noetrum: the API plus the web app, served from the same origin. Build context is the repository root:
#   docker build -f deploy/Dockerfile -t noetrum .
FROM node:24-bookworm-slim AS web
WORKDIR /web
# Corepack installs the pnpm version pinned by "packageManager" in web/package.json.
ENV COREPACK_ENABLE_DOWNLOAD_PROMPT=0
RUN corepack enable
COPY web/package.json web/pnpm-lock.yaml web/pnpm-workspace.yaml ./
COPY web/packages/expressions/package.json packages/expressions/
RUN pnpm install --frozen-lockfile
COPY web/ ./
RUN pnpm build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Noetrum.Host/Noetrum.Host.csproj -c Release -o /app --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# Served by the API (WebApp:RootPath); see src/Noetrum.Host/WebAppHosting.cs.
COPY --from=web /web/dist ./wwwroot
# The base image's non-root user; the API never needs root. APP_UID is numeric (1654) in
# the .NET images, but hadolint can't see that through the variable.
# hadolint ignore=DL3066
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Noetrum.Host.dll"]
