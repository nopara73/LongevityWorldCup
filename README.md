# Longevity World Cup
[![Indexed on TensorBlock MCP Index](https://mcp-index.tensorblock.co/v1/servers/github-nopara73-longevityworldcup-0aabed1a/badge.svg)](https://www.tensorblock.co/mcp/servers/github-nopara73-longevityworldcup-0aabed1a)

[![Watch the video](https://img.youtube.com/vi/Kq0VkLF3Z4Q/0.jpg)](https://www.youtube.com/shorts/Kq0VkLF3Z4Q)

Longevity World Cup is an open competition where longevity athletes rank by improving biological age measures. Athletes submit biomarker data, biological aging clocks turn those results into biological age, and the leaderboard ranks athletes by Age Reduction.

For more context, read the [project story](LongevityWorldCup.Documentation/About.md), the [competition rules](LongevityWorldCup.Documentation/Ruleset.md), and the [history of longevity as a sport](LongevityWorldCup.Documentation/LongevitySportHistory.md).

Created by [Ádám Ficsór (nopara73)](https://adamficsor.com/) and built with the community.

## Website

https://www.longevityworldcup.com/

## MCP server

Connect an MCP client to `https://longevityworldcup.com/mcp` using Streamable HTTP. The public server is read-only and requires no sign-in or API key.

Try asking “Which flag teams are one scorer short?” or “Where would a pheno age difference of −8 years rank?” For an entry check, send marker names from one draw. Keep measurements, birth dates and reports out of tool calls.

[Tools and examples](LongevityWorldCup.Plugin/README.md) · [Server manifest](server.json) · [Support](https://longevityworldcup.com/plugin/support)

## Roadmap
- [x] 2024 Sept: Inception
- [x] 2024 Oct: Design
- [x] 2024 Nov-Dec: Code
- [x] 2025 Jan - Sept: Beta Testing
- [x] 2025 Sept 16st: Launch
- [x] 2026 Jan 15st: Season 1 End
- [x] 2026 Feb: Season 2 Start
- [ ] 2027 Jan 15st: Season 2 End

## Build From Source Code

### Get The Requirements

1. Get Git: https://git-scm.com/downloads
2. Get .NET 10 SDK: https://dotnet.microsoft.com/download
3. Disable .NET's telemetry by executing in the terminal `export DOTNET_CLI_TELEMETRY_OPTOUT=1` on Linux and macOS or `setx DOTNET_CLI_TELEMETRY_OPTOUT 1` on Windows.
4. Get Visual Studio with ASP.NET web development installed: https://visualstudio.microsoft.com/

### Clone

```sh
git clone https://github.com/nopara73/LongevityWorldCup.git
```

### Run

Open the `.sln` file with Visual Studio & run the project.

### Update

```sh
git pull
```

## [Deployment](LongevityWorldCup.Documentation/ServerDeployment.md)
