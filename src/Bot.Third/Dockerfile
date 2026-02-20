FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files first — Docker caches NuGet restore separately from source changes
COPY Bots.sln .
COPY src/Slack.Common/Slack.Common.fsproj src/Slack.Common/
COPY src/Bot.Third/Bot.Third.fsproj src/Bot.Third/
RUN dotnet restore src/Bot.Third/Bot.Third.fsproj

# Copy source and publish framework-dependent release
COPY src/Slack.Common/ src/Slack.Common/
COPY src/Bot.Third/ src/Bot.Third/
RUN dotnet publish src/Bot.Third/Bot.Third.fsproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Bot.Third.dll"]
