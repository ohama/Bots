# Compile Guide

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
- macOS / Linux (Windows는 미지원 — PosixSignalRegistration 사용)

SDK 설치 확인:

```bash
dotnet --version
# 10.0.xxx 이상이어야 함
```

## 솔루션 빌드

전체 솔루션(라이브러리 + 봇 3개) 한 번에 빌드:

```bash
make build
# 또는 직접:
dotnet build Bots.sln
```

빌드 산출물은 각 프로젝트의 `bin/Debug/net10.0/` 에 생성된다.

## 개별 프로젝트 빌드

특정 봇만 빌드할 때:

```bash
dotnet build src/Bot.Shell/
dotnet build src/Bot.Echo/
dotnet build src/Bot.Claude/
```

## Release 빌드

```bash
dotnet build Bots.sln -c Release
```

## Publish (배포용 바이너리)

프레임워크 의존 배포 (runtime 필요):

```bash
dotnet publish src/Bot.Shell/ -c Release -o publish/Bot.Shell
dotnet publish src/Bot.Echo/ -c Release -o publish/Bot.Echo
dotnet publish src/Bot.Claude/ -c Release -o publish/Bot.Claude
```

실행:

```bash
dotnet publish/Bot.Shell/Bot.Shell.dll
```

## 빌드 정리

```bash
make clean
# 또는 직접:
dotnet clean Bots.sln
```

`bin/`, `obj/` 디렉토리가 모두 삭제된다.

## 프로젝트 구조

```
Bots.sln
src/
  Slack.Common/          ← 공유 라이브러리 (Types, Config, Api, SocketEngine)
    Slack.Common.fsproj
  Bot.Shell/              ← Run 봇 (Slack.Common 참조)
    Bot.Shell.fsproj
  Bot.Echo/             ← Echo 봇 (Slack.Common 참조)
    Bot.Echo.fsproj
  Bot.Claude/            ← Claude 봇 (Slack.Common 참조)
    Bot.Claude.fsproj
```

`Slack.Common`은 라이브러리 프로젝트로, 세 봇이 `<ProjectReference>`로 참조한다. 봇 프로젝트 빌드 시 자동으로 함께 빌드된다.

## 트러블슈팅

### `dotnet build` 실패 — SDK 버전

```
error : The current .NET SDK does not support targeting .NET 10.0
```

.NET 10 SDK가 설치되지 않았다. `dotnet --list-sdks`로 확인 후 설치.

### NuGet restore 실패

인터넷 연결 확인. 첫 빌드 시 NuGet 패키지를 다운로드한다:

```bash
dotnet restore Bots.sln
```
