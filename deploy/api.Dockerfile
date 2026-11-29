# The API image. It holds no migration scripts and no DbUp (ADR 0007 Part 2).
# Build context: the repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY .editorconfig global.json nuget.config Directory.Build.props Directory.Packages.props ./
COPY src/Keyloop.Scheduler.Api/Keyloop.Scheduler.Api.csproj src/Keyloop.Scheduler.Api/
COPY src/Keyloop.Scheduler.Application/Keyloop.Scheduler.Application.csproj src/Keyloop.Scheduler.Application/
COPY src/Keyloop.Scheduler.Domain/Keyloop.Scheduler.Domain.csproj src/Keyloop.Scheduler.Domain/
COPY src/Keyloop.Scheduler.Persistence/Keyloop.Scheduler.Persistence.csproj src/Keyloop.Scheduler.Persistence/
RUN dotnet restore src/Keyloop.Scheduler.Api/Keyloop.Scheduler.Api.csproj
COPY src/ src/
RUN dotnet publish src/Keyloop.Scheduler.Api/Keyloop.Scheduler.Api.csproj --no-restore -c Release -o /app

# The default ASP.NET Core image (Ubuntu 24.04 for .NET 10). Opening hours need the IANA time-zone
# data in /usr/share/zoneinfo (data-model section 9), so a change of base image has to keep it.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Keyloop.Scheduler.Api.dll"]
