# Athlete media

The story ring and [Athlete media](https://longevityworldcup.com/stories) use [one catalog](../LongevityWorldCup.Website/wwwroot/assets/athlete-media.json). Each record describes one publication. Give a shared panel one record and list every participant with a profile in `credits`. Use `guests` for other named participants.

The first two items for each athlete are the opening picks. On later visits, new additions appear first until opened. The browser remembers opens locally across profiles. Each story gets a check and turns gray when opened. Collections show viewed and new counts separately. The profile ring turns gray when all stories marked New have been opened. It keeps the full count and the collection stays available. Closing a story returns to the same collection and filter. Use `/stories#athletes` to find an athlete and `/stories#athlete/martin-helstab` for a collection. Share individual stories with the publisher’s URL. Copy story link uses that address. Previously shared `/stories#story/<id>` links forward to the original publication.

The original 23 podcast guests keep their free Pro upgrade. Only the guest slugs in `proUpgradeFor` on the corresponding Immortal Combat interviews qualify. Other participants and ordinary new stories earn no discount. The catalog replaces the old link field and the Podcast badge. Historical Events still point to the interview.

## Update the collection

Adding a story puts it on Athlete media and the credited athletes’ profiles. Athletes’ own shows, articles and guest appearances on other shows stay there. If an outside story covers the World Cup, use the [Social Post Manager](CustomEvent.md) to choose whether and where to share it. Look for a direct connection to the competition, such as an athlete discussing their results or why they entered.

Only new Immortal Combat episodes with an athlete guest (`with`) get automatic announcements. Each episode gets one Event shared across Highlights, feeds, Slack and configured social accounts. All link directly to the publication in `url`. Correcting that URL updates the Event and feeds without sending another announcement. Previously delivered posts retain the link they were sent. Website push and Telegram broadcasts are separate choices in the Social Post Manager.

Announcements are at least 24 hours apart. Each time a slot opens, the first eligible episode still waiting in the default [Athlete media](https://longevityworldcup.com/stories) order goes out. That order reflects the original publication date and the best current Ultimate placement among the credited athletes. Repeat appearances by the same leading athlete get a smaller rank bonus, even after the earlier story goes out.

Undated episodes and unranked guests still qualify. Use the original publication date when known. An episode waits until its publication date and all credited athletes must be active. Corrections and merged links do not trigger a second announcement. The catalog already present when announcements first start stays quiet.

Choose standalone stories. Skip Shorts, teasers and brief highlights cut from interviews, panels or longer videos, including uploads with ordinary YouTube watch links. Check the transcript against the original when in doubt. List the full recording once. A new excerpt does not give an older recording a new publication date. An athlete’s own short video can qualify when it tells a complete, original story.

Run from `LongevityWorldCup.Website` with the repository's Node version.

```sh
node Scripts/athlete-media.mjs --candidates
node Scripts/athlete-media.mjs --refresh
node Scripts/athlete-media.mjs --add ../.artifacts/reviewed.json --refresh
node Scripts/athlete-media.mjs --links
```

1. Check candidate names against the [video index](AgentKnowledgeBase/youtube/nopara73_adam_ficsor_youtube_videos.md), the recording or transcript and the athlete's profile. The index is a dated snapshot. Check newer uploads directly and review descriptions, chapters and introductions for panelists who are missing from titles. Skip uncertain matches. Choose specific works from an athlete's own site or a publisher. Avoid importing entire feeds.
2. Keep each story’s `id` unchanged when correcting a title or URL. The importer assigns a stable ID on first save. If the title cannot generate a unique ID, supply a short, descriptive lowercase ID with hyphens. When consolidating stories, keep previously shared IDs in `formerIds` on the surviving story.
3. For additions, pass a JSON array of reviewed records to `--add`. Copy an example from the catalog. Use roster folder names as credit keys, with `by` for authors, `with` for participants and `about` for subjects. Supply a descriptive title, HTTPS source URL, publisher, format and `watch`, `listen` or `read`. Only include known dates, durations and languages. Use `full` when a standalone feature also has a longer conversation and `alternates` for other links to the same publication. Set `featured` to include the story in the carousel on Athlete media.
4. On a weekly run, add `--week-ending YYYY-MM-DD` to the `--add` command using the preceding Sunday. The importer accepts only new stories dated within those seven days and rejects new upgrade credits. Run the same import twice to check that the second pass changes nothing.
5. Run the script without options to validate offline. It rejects conflicting credits, duplicate links and missing parent recordings. Saving uses a temporary file and an atomic rename after validation. To require working HTTP responses before saving, include `--links` on the same command as `--refresh`. Some publishers block HEAD requests. Check those links individually before removing a story.
6. Review the catalog diff and run `AthleteMediaBrowserTests`. Confirm short and long collections on a phone and a desktop.

## December 2026 review

The review added 66 stories across eight languages, including [the Immortal Combat panel with Markus Mattiasson, Max and Michael Lustgarten](https://www.youtube.com/watch?v=se17uhF1WK8). After consolidating 24 excerpts into their original recordings, the catalog has 162 stories for 49 athletes, including 57 videos, 43 audio episodes and 62 written works. Links to Max’s excerpts now open his interview. The link to Benjamin Garden’s Short opens his first-person video.

All 53 YouTube entries returned a video title and channel from the World Cup’s [YouTube preview service](../LongevityWorldCup.Website/Controllers/YouTubePreviewController.cs). Check playback and publication dates separately. A channel name alone cannot confirm who is speaking in a video.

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
