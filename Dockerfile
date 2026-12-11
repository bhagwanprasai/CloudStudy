# One Dockerfile for every service:  docker build --build-arg SERVICE=TaskService .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG SERVICE
WORKDIR /src

# Restore first (cached until a .csproj changes)
COPY Directory.Build.props ./
COPY shared/BuildingBlocks/BuildingBlocks.csproj shared/BuildingBlocks/
COPY services/${SERVICE}/${SERVICE}.csproj services/${SERVICE}/
RUN dotnet restore services/${SERVICE}/${SERVICE}.csproj

COPY shared/ shared/
COPY services/${SERVICE}/ services/${SERVICE}/
RUN dotnet publish services/${SERVICE}/${SERVICE}.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG SERVICE
ENV ASPNETCORE_HTTP_PORTS=8080 \
    SERVICE_DLL=${SERVICE}.dll
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"$SERVICE_DLL\""]
