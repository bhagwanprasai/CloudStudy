# One Dockerfile for every component:
#   docker build --build-arg SERVICE=TaskService .   # any backend service
#   docker build --build-arg SERVICE=ApiGateway .    # gateway (serves the web UI from wwwroot)
# The frontend bundle (~200 KB) is baked into every image; only the gateway serves it.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG SERVICE
WORKDIR /src

# Frontend (built once, cached until frontend sources change)
FROM node:22-alpine AS frontend
WORKDIR /frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

# Restore first (cached until a .csproj changes)
FROM build AS restore
ARG SERVICE
COPY Directory.Build.props ./
COPY shared/BuildingBlocks/BuildingBlocks.csproj shared/BuildingBlocks/
COPY services/${SERVICE}/${SERVICE}.csproj services/${SERVICE}/
RUN dotnet restore services/${SERVICE}/${SERVICE}.csproj

FROM restore AS publish
ARG SERVICE
COPY shared/ shared/
COPY services/${SERVICE}/ services/${SERVICE}/
RUN dotnet publish services/${SERVICE}/${SERVICE}.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# libgssapi_krb5: Npgsql probes GSSAPI on startup and logs a scary (but harmless)
# error when it is missing — install it so logs stay clean
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
ARG SERVICE
ENV ASPNETCORE_HTTP_PORTS=8080 \
    SERVICE_DLL=${SERVICE}.dll
WORKDIR /app
COPY --from=publish /app .
COPY --from=frontend /frontend/dist ./wwwroot
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"$SERVICE_DLL\""]
