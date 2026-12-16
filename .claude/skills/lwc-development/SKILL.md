---
name: lwc-development
description: Build, debug, review and test the Longevity World Cup ASP.NET Core backend and frontend.
---

# Longevity World Cup development

Use the SDK in `global.json` and Node version in `.node-version`. Normal .NET builds restore dependencies and compile the frontend. For standalone frontend checks on a fresh checkout, run `npm --prefix LongevityWorldCup.Website ci` first.

Choose the relevant command from the repository root.

```sh
dotnet build LongevityWorldCup.sln
dotnet test LongevityWorldCup.Tests/LongevityWorldCup.Tests.csproj --filter "FullyQualifiedName~RelevantTestClass"
npm --prefix LongevityWorldCup.Website run check
npm --prefix LongevityWorldCup.Website run build
```

Preview with `.claude/launch.json`, which disables scheduled jobs, startup badge refresh and payment reconciliation in Development. Use the existing Playwright fixtures for UI tests.
