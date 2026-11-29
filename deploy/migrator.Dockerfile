# The one-shot migration job (ADR 0007 Part 2). Build context: the repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY .editorconfig global.json nuget.config Directory.Build.props Directory.Packages.props ./
COPY src/Keyloop.Scheduler.Migrator/Keyloop.Scheduler.Migrator.csproj src/Keyloop.Scheduler.Migrator/
RUN dotnet restore src/Keyloop.Scheduler.Migrator/Keyloop.Scheduler.Migrator.csproj
COPY src/Keyloop.Scheduler.Migrator/ src/Keyloop.Scheduler.Migrator/
RUN dotnet publish src/Keyloop.Scheduler.Migrator/Keyloop.Scheduler.Migrator.csproj --no-restore -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "Keyloop.Scheduler.Migrator.dll"]
