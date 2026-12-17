# Longevity World Cup for ChatGPT

The [workflow](skills/world-cup/SKILL.md) starts with the user's question. A list of tests is enough to find missing markers. A numerical panel can produce a competition score and, on request, a place among current athletes. The same numbers can be reused on the website. The plugin works without an LWC account.

## What crosses the boundary

| Request | Received by the LWC tool server | Result |
| --- | --- | --- |
| Can I enter? | Marker IDs from one draw, optional draw year | Amateur and Pro coverage from the application's panel requirements and the season cutoff |
| What is my score? | No measurements. The optional calculator card takes no tool arguments. | The packaged Python script runs in the host, or the card scores one pasted block locally. |
| Where would I rank? | Clock and unrounded signed difference | Hypothetical Ultimate and track placement, current neighbors, the gap to the next competitor and a range for exact ties |
| Can I use these results to apply? | No measurements or file | On request, a private text file for the free calculator. The user handles proof and the official application on LWC. |
| Who is winning? | Public names, slugs, league filters, periods and page offsets | Standings, flag teams, score histories, badges, recorded finishes, guides, highlights and public Challenge standings |

A prepared `LWC/1` file contains just the chosen clock's measurements in website units before scoring caps. The website reads it through **Open file** or **Paste** on [pheno age](https://longevityworldcup.com/pheno-age#import-results) or [bortz age](https://longevityworldcup.com/bortz-age#import-results). The fragment selects an import control. It carries no data. The browser rejects a wrong clock, an incomplete draw, duplicate markers, unknown fields and invalid units before changing anything. It asks before replacing existing results and clears the draw date. The normal website draft, date checks, scoring and review process then apply.

Account linking, writes, discussions and Guess My Age are deferred. The [original implementation and tests](https://github.com/nopara73/LongevityWorldCup/commit/283d5096281a40ec59a006bd6776cccc2c107913) remain in history for a later release. This build has no grant database, OAuth routes, sign-in page, reviewer credentials or mutation tools. The website's existing participation features are independent.

## Build and verify

From `LongevityWorldCup.Website` with the repository's Node.js version, .NET SDK and Python 3 available, run

```sh
npm ci --ignore-scripts
npm run build
npm run test:plugin
dotnet test ../LongevityWorldCup.Tests -c Release --filter FullyQualifiedName~WorldCupPlugin
```

Set `PYTHON` to the Python executable if needed. The package test builds `.artifacts/longevity-world-cup.zip` at the repository root. The build reads both website clocks, packages their coefficients and the shared unit table, and copies the existing light and dark phoenix assets. It includes only the files selected by `Scripts/package-world-cup-plugin.mjs`. For packaging alone after compiling the frontend, use `npm run package:plugin`.

The browser tests use a local MCP Apps host and the real LWC calculators. The [walkthrough](../LongevityWorldCup.Website/wwwroot/assets/world-cup-plugin-preview.mp4) uses example conversation text, synthetic measurements and locally captured tool responses. A deployed ChatGPT run remains a separate verification step.

## Release checklist

1. After an authorized merge, follow [server deployment](../LongevityWorldCup.Documentation/ServerDeployment.md). Verify the deployed revision, `/health`, Streamable HTTP initialization at `https://longevityworldcup.com/mcp`, tool listing, resource reading and a public lookup. Check the proxy preserves streaming responses.
2. Confirm the publisher identity, current listing category and [submission requirements](https://developers.openai.com/plugins/deploy/submission). Set `WorldCupPlugin__DomainChallenge` through server configuration to serve the exact text provided by the dashboard at `/.well-known/openai-apps-challenge`. Without the setting, the route returns 404. Complete verification without committing the challenge.
3. Check the [OpenAI package format](https://developers.openai.com/plugins/build/plugins) and [guidelines](https://developers.openai.com/plugins/plugin-guidelines), especially data handling and external links. Use the ZIP with anonymous access. The OpenAI-specific server extension declares `auth.type` as `none`. A generic Agent Plugins 1.0.0 schema alone rejects that extra server property. Verify the package in the OpenAI dashboard.
4. In ChatGPT, run the five positive and three negative cases in `plugin.json` on desktop and mobile. Also test a synthetic panel, consent, missing markers, same-draw follow-ups, rank ties and a private export through to the website application. Verify an execution-disabled client can use the card and a text-only client receives calculator links. Inspect tool calls for unexpected inputs. No reviewer login is needed.
5. Replace the local walkthrough with the verified ChatGPT demonstration for submission. Check every listing, support, terms, privacy and recording link. Submit for directory review. Publication and discovery require separate verification after approval.
