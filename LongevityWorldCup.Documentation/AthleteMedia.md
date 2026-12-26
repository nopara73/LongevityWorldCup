# Athlete media

The story ring and [Athlete media](https://longevityworldcup.com/stories) use [one catalog](../LongevityWorldCup.Website/wwwroot/assets/athlete-media.json). Each record describes one publication. Give a shared panel one record and list every participant with a profile in `credits`. Use `guests` for other named participants.

The first two items for each athlete are the opening picks. On later visits, new additions appear first until opened. The browser remembers opens locally across profiles. Catching up never removes a story. The catalog has no effect on the Podcast badge, Pro discounts, rankings or Events.

## Update the collection

Run from `LongevityWorldCup.Website` with the repository's Node version.

```sh
node Scripts/athlete-media.mjs --candidates
node Scripts/athlete-media.mjs --refresh
node Scripts/athlete-media.mjs --add ../.artifacts/reviewed.json --refresh
node Scripts/athlete-media.mjs --links
```

1. Check candidate names against the [video index](AgentKnowledgeBase/youtube/nopara73_adam_ficsor_youtube_videos.md), the recording or transcript and the athlete's profile. Skip uncertain matches. Choose specific works from an athlete's own site or a publisher. Avoid importing entire feeds.
2. Use `--refresh` to add missing YouTube episodes linked from athlete profiles. Edit their provisional titles in the catalog. Existing selections and titles are preserved.
3. For other additions, pass a JSON array of reviewed records to `--add`. Copy an example from the catalog. Use roster folder names as credit keys, with `by` for authors, `with` for participants and `about` for subjects. Supply a descriptive title, HTTPS source URL, publisher, format and `watch`, `listen` or `read`. Only include known dates, durations and languages. Use `full` for the verified parent of a clip and `alternates` for other links to the same publication. Set `featured` to include the story in the carousel on Athlete media.
4. Run the script without options to validate offline. It rejects conflicting credits, duplicate links and missing parent recordings. Saving uses a temporary file and an atomic rename after validation. To require working HTTP responses before saving, include `--links` on the same command as `--refresh`. Some publishers block HEAD requests. Check those links individually before removing a story.
5. Review the catalog diff and run `AthleteMediaBrowserTests`. Confirm short and long collections on a phone and a desktop.

## Launch coverage

| Collection | Count |
| --- | ---: |
| Athletes represented | 42 |
| Stories | 120 |
| Video | 51 |
| Audio | 12 |
| Written pieces and one historical highlight | 57 |
| Athlete-authored works | 29 by 15 athletes |
| Existing podcast links accounted for | 23 of 23 |
| Immortal Combat conversations | 26 |
| Videos scanned in the channel index | 298 |

The research covered 368 distinct candidates. The selection includes 119 publications and one dated World Cup highlight. Martin Helstáb has 20 stories, Dave Pascoe has 13 and Zdenek Sipek has seven. A panel counts once in the catalog and once on each participant's profile.

Publication dates are available for 31 items and durations for 11. Recent sorts dated records only. Eight additional title matches were left out of the launch selection. The cloud link check confirmed 58 of 121 URLs, including the alternate in the total. It could not confirm 48 YouTube links and 15 other addresses. No check returned 404 or 410.
