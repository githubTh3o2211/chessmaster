# Build-Kontext ist die Projektwurzel, siehe docker-compose.yml.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props nuget.config ./
COPY Backend/Directory.Build.props Backend/
COPY Backend/Data/*.csproj Backend/Data/
COPY Backend/Matchmaking/*.csproj Backend/Matchmaking/
COPY Shared/ChessCore/*.csproj Shared/ChessCore/
COPY Shared/Protocol/*.csproj Shared/Protocol/
COPY Shared/GameServer/*.csproj Shared/GameServer/
RUN --mount=type=cache,id=chessmaster-nuget,sharing=locked,target=/root/.nuget/packages dotnet restore Backend/Matchmaking
COPY Shared Shared
COPY Backend Backend
RUN --mount=type=cache,id=chessmaster-nuget,sharing=locked,target=/root/.nuget/packages dotnet publish Backend/Matchmaking -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=5s --start-period=20s --retries=5 CMD ["dotnet", "ChessMaster.Matchmaking.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "ChessMaster.Matchmaking.dll"]
