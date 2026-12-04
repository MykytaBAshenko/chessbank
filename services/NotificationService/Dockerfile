FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY services/Directory.Build.props ./services/
COPY services/Shared/ChessBank.Shared/ChessBank.Shared.csproj ./services/Shared/ChessBank.Shared/
COPY services/NotificationService/ChessBank.NotificationService/ChessBank.NotificationService.csproj ./services/NotificationService/ChessBank.NotificationService/
RUN dotnet restore ./services/NotificationService/ChessBank.NotificationService/ChessBank.NotificationService.csproj

COPY services/Shared/ChessBank.Shared ./services/Shared/ChessBank.Shared
COPY services/NotificationService/ChessBank.NotificationService ./services/NotificationService/ChessBank.NotificationService
RUN dotnet publish ./services/NotificationService/ChessBank.NotificationService/ChessBank.NotificationService.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=5s --retries=10 CMD curl -fsS http://localhost:8080/health/live || exit 1
USER app
ENTRYPOINT ["dotnet", "ChessBank.NotificationService.dll"]
