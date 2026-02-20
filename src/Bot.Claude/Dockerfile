FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files first — Docker caches NuGet restore separately from source changes
COPY Bots.sln .
COPY src/Slack.Common/Slack.Common.fsproj src/Slack.Common/
COPY src/Bot.Claude/Bot.Claude.fsproj src/Bot.Claude/
RUN dotnet restore src/Bot.Claude/Bot.Claude.fsproj

# Copy source and publish framework-dependent release
COPY src/Slack.Common/ src/Slack.Common/
COPY src/Bot.Claude/ src/Bot.Claude/
RUN dotnet publish src/Bot.Claude/Bot.Claude.fsproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Bot.Claude.dll"]
