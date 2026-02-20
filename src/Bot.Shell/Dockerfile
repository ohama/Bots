FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files first — Docker caches NuGet restore separately from source changes
COPY Bots.sln .
COPY src/Slack.Common/Slack.Common.fsproj src/Slack.Common/
COPY src/Bot.Shell/Bot.Shell.fsproj src/Bot.Shell/
RUN dotnet restore src/Bot.Shell/Bot.Shell.fsproj

# Copy source and publish framework-dependent release
COPY src/Slack.Common/ src/Slack.Common/
COPY src/Bot.Shell/ src/Bot.Shell/
RUN dotnet publish src/Bot.Shell/Bot.Shell.fsproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Bot.Shell.dll"]
