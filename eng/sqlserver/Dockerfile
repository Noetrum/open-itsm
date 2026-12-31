# SQL Server 2022 with Full-Text Search, which Microsoft's own image leaves out. For CI and development only.
FROM mcr.microsoft.com/mssql/server:2022-latest
USER root
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl gnupg ca-certificates \
    && curl -fsSL https://packages.microsoft.com/keys/microsoft.asc | gpg --dearmor -o /usr/share/keyrings/mssql.gpg \
    && echo "deb [arch=amd64 signed-by=/usr/share/keyrings/mssql.gpg] https://packages.microsoft.com/ubuntu/22.04/mssql-server-2022 jammy main" > /etc/apt/sources.list.d/mssql-server.list \
    && apt-get update \
    && apt-get install -y --no-install-recommends mssql-server-fts \
    && rm -rf /var/lib/apt/lists/*
USER mssql
