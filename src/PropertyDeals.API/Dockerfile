FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props .editorconfig ./
COPY src/PropertyDeals.Domain/PropertyDeals.Domain.csproj src/PropertyDeals.Domain/
COPY src/PropertyDeals.Application/PropertyDeals.Application.csproj src/PropertyDeals.Application/
COPY src/PropertyDeals.Contracts/PropertyDeals.Contracts.csproj src/PropertyDeals.Contracts/
COPY src/PropertyDeals.Infrastructure/PropertyDeals.Infrastructure.csproj src/PropertyDeals.Infrastructure/
COPY src/PropertyDeals.API/PropertyDeals.API.csproj src/PropertyDeals.API/
RUN dotnet restore src/PropertyDeals.API/PropertyDeals.API.csproj

COPY src/ src/
RUN dotnet publish src/PropertyDeals.API/PropertyDeals.API.csproj -c Release -o /app --no-restore -p:UseAppHost=false

FROM build AS migrations-build
COPY dotnet-tools.json ./
RUN dotnet tool restore
RUN dotnet restore src/PropertyDeals.API/PropertyDeals.API.csproj --runtime linux-musl-x64
RUN ConnectionStrings__PropertyDeals="Host=design-time-only" dotnet ef migrations bundle \
    --project src/PropertyDeals.Infrastructure \
    --startup-project src/PropertyDeals.API \
    --configuration Release \
    --target-runtime linux-musl-x64 \
    --self-contained \
    --output /bundle/efbundle

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-alpine AS migrations
WORKDIR /app
COPY --from=migrations-build /bundle/efbundle .
USER $APP_UID
ENTRYPOINT ["./efbundle"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --start-period=20s --retries=3 \
  CMD wget -qO- http://localhost:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "PropertyDeals.API.dll"]