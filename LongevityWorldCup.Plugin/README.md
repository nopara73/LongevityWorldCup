# Longevity World Cup for ChatGPT

The [workflow](skills/world-cup/SKILL.md) starts with the user's question. A list of tests is enough to find missing markers. A numerical panel can produce a competition score and, on request, a place among current athletes. The same numbers can be reused on the website. The plugin works without an LWC account.

## What crosses the boundary

| Request | Received by the LWC tool server | Result |
| --- | --- | --- |
| Which markers does each track use? | `get_guide` with `{"topic":"markers"}` | Both lists and counts, without an eligibility card. Compare hypothetical examples locally. |
| Can I enter? | Marker IDs from one draw, optional draw year | Amateur and Pro coverage from the application's panel requirements and the season cutoff |
| What is my score? | No measurements. The optional calculator card takes no tool arguments. | The packaged Python script runs in the host, or the card scores one pasted block locally. |
| Where would I rank? | Clock and unrounded signed difference | Hypothetical Ultimate, track and clock league placements, current neighbors, the gap to the next competitor and a range for exact ties |
| Can I use these results to apply? | No measurements or file | On request, a private text file for the free calculator. The user handles proof and the official application on LWC. |
| Help me censor my proof | No arguments | `get_proof_redaction_guide` shows the [shared review rules](skills/world-cup/references/proof-privacy.json) and links to the [on-device editor](https://longevityworldcup.com/plugin/censor). Mark and review each page manually. Save flattened PNGs without sending a report to chat. |
| Who is winning? | Public names, slugs, league filters, periods and page offsets | Standings, head-to-head comparisons, flag teams, score histories, badges, recorded finishes, guides, highlights and public Challenge standings |

A prepared `LWC/1` file contains just the chosen clock's measurements in website units before scoring caps. The website reads it through **Open file** or **Paste** on [pheno age](https://longevityworldcup.com/pheno-age#import-results) or [bortz age](https://longevityworldcup.com/bortz-age#import-results). The fragment selects an import control. It carries no data. The browser rejects a wrong clock, an incomplete draw, duplicate markers, unknown fields and invalid units before changing anything. It asks before replacing existing results and clears the draw date. The normal website draft, date checks, scoring and review process then apply.

Account linking, writes, discussions and Guess My Age are deferred. The [original implementation and tests](https://github.com/nopara73/LongevityWorldCup/commit/283d5096281a40ec59a006bd6776cccc2c107913) remain in history for a later release. This build has no grant database, OAuth routes, sign-in page, reviewer credentials or mutation tools. The website's existing participation features are independent.

## Looking up athletes

Use a full public name or slug in `compare_athletes`, `get_standings` (`around`), `get_rank_changes` and `list_events`. For `get_season`, use the slug or name in the recorded results. For partial names and aliases, `find_athletes` accepts words in any order and ignores accents. Exact matches appear first. If a name matches multiple profiles, choose a returned slug.

For example, call `compare_athletes` with `{"athlete":"Michael Lustgarten","opponent":"Siim Land"}`. Each athlete's `rankedTestDate` identifies the draw behind each clock's `bestDifference`. The lowest clock age and the most recent draw can both be different. For each shared league, `headToHead` identifies who is ahead and by how many places. `yearsToTie` is the gap between unrounded scores. It is zero for equal scores and null when track order decides the result or a score is unavailable. Tiebreakers still determine rank.

## Rank targets and previews

Call `get_rank_target` with `{"place":10,"view":"pheno","filters":"Women,USA"}` to see the current tenth-place score among women representing the United States in the pheno age league. Add `athlete` to see a competitor's place and the gap to that cutoff. The tool uses the same field as `get_standings`, including the optional calendar year for improvement leagues.

- `placesToGain` is zero for an athlete already inside the target. An unfilled place has no cutoff.
- `yearsToTie` measures the gap to the unrounded score. Zero means the scores tie and league tiebreakers decide the order. When the Pro track takes precedence over Amateur, changing the Amateur score alone cannot reach the target.
- Use `preview_rank` for a hypothetical signed difference. Its `clockLeague` result includes the possible rank range and the closest athlete ahead in that clock's league. The pheno age league includes both tracks. The Amateur rank counts only Amateurs.

## Comparing flag teams

Call `compare_flags` with `{"flag":"Hungary","opponent":"USA"}` for all six competitions. Add `"view":"pheno"` for just the pheno age league. Both `compare_flags` and `get_flag_team` accept the same division, track and generation filters as team standings. For an improvement view, an optional `year` restricts eligible tests to that calendar year.

- `get_flag_team` distinguishes the full roster from athletes eligible on the scoring clock and the top three who contribute to the team total. Member ranks are Ultimate ranks.
- `get_standings` with `{"byFlag":true,"teamStatus":"oneShort"}` finds flags with two scorers. Other choices are `ranked`, `incomplete` and `twoShort`. The `qualification` counts cover the whole selected field before status filtering or pagination. Only teams with at least one scorer appear.
- `compare_flags` uses the unrounded team totals. A tie shares a rank. In Ultimate a complete bortz team leads a complete pheno team regardless of their totals. A clock advantage has no gap in years. Incomplete teams have neither a rank nor a comparable total, even if the individual team lookup shows a partial sum.

## Public API coverage

The 23 read-only tools use LWC's application services in process. [Public API v1](https://longevityworldcup.com/swagger) has seven operations. The plugin covers the following questions while keeping measurements, proof, birth dates and contact information out of MCP.

| API operation | ChatGPT workflow |
| --- | --- |
| `GET /api/data/flags` | `list_flags` returns entry choices in API order. Search by name or alias, or request only represented teams. `get_flag_team` shows each competition's three scorers and whether the team qualifies. |
| `GET /api/data/divisions` | `list_divisions` returns the selectable divisions, track counts and league links. |
| `GET /api/data/athletes` | `list_athletes` browses the field, with activity and score sorts that preserve Ultimate ranks. `find_athletes` resolves aliases. `compare_athletes` shows one or two histories, improvements and achievements. `list_badges` and `get_badge_holders` distinguish individual holders from the number of awards. |
| `GET /api/events` | `list_events` reads published history by UTC year, type or athlete. Only individual timelines include accepted tests. `get_highlights` summarizes shared developments. |
| `POST /api/data/pheno-age` | Local scoring. Ask for details to see the ratio and five model contributions. |
| `POST /api/data/bortz-age` | Local scoring. Details include the ratio, acceleration before the age floor and the two derived counts. |
| `POST /api/data/hypothetical-rank` | `preview_rank` uses the website ordering with a clock and difference. Exact ties return a range because the caller supplies no birth date. |

The remaining tools cover entry and league questions. `check_entry` works from marker names. `open_calculator` runs both clocks in the card when Python is unavailable. `list_leagues`, `get_standings` and `get_field_summary` use the website's cohort and ranking rules. `get_rank_changes` compares today's Ultimate ranks with saved placements, excluding unknowns from the movers list. `get_season`, `get_challenge` and `get_guide` provide recorded finishes, Challenge standings and rules.

Use the local script's `--details` option only for the requested breakdown. It returns the calculation API field names. No scoring tool accepts laboratory values. The public roster deliberately omits raw athlete documents and private fields. Archives are available separately and carry no rank. Pages with an offset return up to ten rows.

## Build and verify

From `LongevityWorldCup.Website` with the repository's Node.js version, .NET SDK and Python 3 available, run

```sh
npm ci --ignore-scripts
npm run build
npm run test:plugin
dotnet test ../LongevityWorldCup.Tests -c Release --filter FullyQualifiedName~WorldCupPlugin
```

Set `PYTHON` to the Python executable if needed. The package test builds `.artifacts/longevity-world-cup.zip` at the repository root. The build reads both website clocks, packages their coefficients and the shared unit table, and copies the existing light and dark phoenix assets. It includes only the files selected by `Scripts/package-world-cup-plugin.mjs`. For packaging alone after compiling the frontend, use `npm run package:plugin`.

The [parity tests](../LongevityWorldCup.Tests/WorldCupPluginParityTests.cs) check the OpenAPI operations, compare plugin answers with public API results, and test privacy boundaries. The browser tests use a local MCP Apps host and the real LWC calculators. The [review walkthrough](../LongevityWorldCup.Website/wwwroot/assets/world-cup-plugin-preview.mp4) shows the five positive cases with LWC cards rendered from production responses. The three negative cases use excerpts from the tested desktop conversation.

## Release checklist

1. After an authorized merge, follow [server deployment](../LongevityWorldCup.Documentation/ServerDeployment.md). Verify the deployed revision, `/health`, Streamable HTTP initialization at `https://longevityworldcup.com/mcp`, tool listing, resource reading and a public lookup. Check the proxy preserves streaming responses.
2. Confirm the publisher identity, current listing category and [submission requirements](https://developers.openai.com/plugins/deploy/submission). Set `WorldCupPlugin__DomainChallenge` through server configuration to serve the exact text provided by the dashboard at `/.well-known/openai-apps-challenge`. Without the setting, the route returns 404. Complete verification without committing the challenge.
3. Check the [OpenAI package format](https://developers.openai.com/plugins/deploy/submission) and [guidelines](https://developers.openai.com/plugins/plugin-guidelines), especially data handling and external links. The ZIP uses the Codex manifest at `.codex-plugin/plugin.json`. It points to `.mcp.json`, which declares anonymous access for the dashboard. A root `plugin.json` would select the portable parser, which can reject this authentication field on desktop. Verify that the same ZIP loads the skill and discovers all server tools in both the dashboard and a fresh desktop installation.
4. In ChatGPT, run the five positive and three negative cases in the [manifest](.codex-plugin/plugin.json) on desktop and mobile. Try “Calculate my biological age. Where would I stand in the leaderboard?” with a synthetic draw and again in an empty chat. Expect scores and requested ranks immediately, or one request for the missing inputs. Supply those inputs and check that scoring and ranking proceed without another prompt. A score alone must make no rank call. Also test rank ties and a requested private export through to the website application. Verify an execution-disabled client can use the card and a text-only client receives calculator links. Inspect tool calls for unexpected inputs. No reviewer login is needed.
5. Verify that the recording covers the imported cases and that the listing, support, terms, privacy and recording links work without a login. Submit for directory review. After approval, publish the approved version and check its public directory page.
6. Set `WorldCupPlugin__ListingUrl` to that public HTTPS listing on `chatgpt.com` and restart the website. Leave it empty while the listing is private. Check the footer and menu links on desktop and mobile. Both use LWC’s existing phoenix and identify ChatGPT in text, following [OpenAI’s plugin brand guidelines](https://openai.com/brand/). The API docs and MCP copy controls work independently of publication.
