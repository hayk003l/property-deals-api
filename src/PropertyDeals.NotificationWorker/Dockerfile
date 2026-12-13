FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props .editorconfig ./
COPY src/PropertyDeals.Contracts/PropertyDeals.Contracts.csproj src/PropertyDeals.Contracts/
COPY src/PropertyDeals.NotificationWorker/PropertyDeals.NotificationWorker.csproj src/PropertyDeals.NotificationWorker/
RUN dotnet restore src/PropertyDeals.NotificationWorker/PropertyDeals.NotificationWorker.csproj

COPY src/PropertyDeals.Contracts/ src/PropertyDeals.Contracts/
COPY src/PropertyDeals.NotificationWorker/ src/PropertyDeals.NotificationWorker/
RUN dotnet publish src/PropertyDeals.NotificationWorker/PropertyDeals.NotificationWorker.csproj -c Release -o /app --no-restore -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "PropertyDeals.NotificationWorker.dll"]
