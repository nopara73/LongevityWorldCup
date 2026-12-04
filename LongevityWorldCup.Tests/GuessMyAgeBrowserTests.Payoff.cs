using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.GuessMyAgeBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed partial class GuessMyAgePayoffBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string OpenGuessModeScript =
        """
        ({ imageId, slug }) => {
            const modal = document.getElementById('detailsModal');
            const modalContent = modal.querySelector('.modal-content');
            modal.style.display = 'block';
            modalContent.classList.remove('is-loading');
            modalContent.dataset.athleteSlug = slug;
            modalContent.dataset.profileImageId = imageId;
            document.getElementById('gmaSkipAll').style.display = 'none';
            modalContent.classList.add('guess-mode');
        }
        """;

    private async Task<IPage> OpenStageAsync(IBrowserContext context, string slug, int guess)
    {
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/leaderboard", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.getElementById('gmaRange') && typeof updateYourGuess === 'function'");
        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageA, slug });
        await page.WaitForFunctionAsync("() => document.getElementById('gmaRange')?.disabled === false");
        await page.Locator("#gmaRange").EvaluateAsync(
            "(range, value) => { range.value = String(value); range.dispatchEvent(new Event('input', { bubbles: true })); }",
            guess);
        return page;
    }

    private static async Task<IBrowserContext> NewStageContextAsync(
        IBrowser browser, Uri baseAddress, string resultBody, int width = 1440, int height = 900)
    {
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = baseAddress.ToString(),
            Locale = "en-US",
            ViewportSize = new ViewportSize { Width = width, Height = height }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/Guess/athlete-age**", route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = 200,
            ContentType = "application/json",
            Body = resultBody
        }));
        return context;
    }

    private static async Task SubmitAndSettleAsync(IPage page)
    {
        // Stop the reveal/cleanup timers before submitting, not after a response round trip.
        await PauseClockAsync(page);
        await page.Locator("#guessAgeContainer .gma-btn--primary").EvaluateAsync("button => button.click()");
        await page.WaitForFunctionAsync(
            "() => document.getElementById('gmaStatus')?.textContent?.includes('Actual age:') === true");
        await AdvanceRevealUntilAsync(page, "() => !!document.querySelector('#gmaRealBubble.is-settled')");
    }

    [Fact]
    public async Task CrowdWin_ScoresBothLanesAgainstTheAnswerAndFansSparksAwayFromTheFace()
    {
        await using var context = await NewStageContextAsync(
            Browser, App.BaseAddress,
            """{"previousCrowdAge":100,"crowdAge":100,"crowdCount":12,"actualAge":41,"guessAccepted":true}""");
        var page = await OpenStageAsync(context, "payoff-crowd-test", 54);
        await page.EvaluateAsync(
            """
            () => {
                window.__gmaSparks = [];
                new MutationObserver(records => records.forEach(record => record.addedNodes.forEach(node => {
                    if (node.classList?.contains('gma-celebration-spark')) window.__gmaSparks.push(node);
                }))).observe(document.body, { childList: true, subtree: true });
            }
            """);
        await SubmitAndSettleAsync(page);
        Assert.Equal("zoomed", await page.Locator("#gmaFinish").GetAttributeAsync("data-state"));
        Assert.Equal(0, await page.Locator(".gma-pop-banner, .gma-celebration-spark").CountAsync());
        await page.Clock.RunForAsync(FinishBeatMs + 100);
        // Playwright's clock controls rAF but CSS animations still use compositor
        // time. pause() schedules a compositor task; ready must resolve before
        // the mocked rAF samples the pose or it can retain a mask for the old pose.
        await page.EvaluateAsync("""
            async () => {
                const animations = document.getAnimations();
                animations.forEach(animation => animation.pause());
                await Promise.all(animations.map(animation => animation.ready));
            }
            """);
        await page.Clock.RunForAsync(32);

        var payoff = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const finish = document.getElementById('gmaFinish');
                const real = document.getElementById('gmaRealBubble');
                [finish, real].forEach(element => element?.getAnimations({ subtree: true })
                    .forEach(animation => animation.finish()));
                const centerX = element => { const rect = element.getBoundingClientRect(); return rect.left + rect.width / 2; };
                const finishRect = finish?.getBoundingClientRect();
                const needleX = finish ? centerX(finish.querySelector('.gma-finish-needle')) : Number.NaN;
                const lanes = finish ? [...finish.querySelectorAll('.gma-finish-lane')].map(lane => {
                    const chip = lane.querySelector('.gma-finish-chip');
                    const chipRect = chip.getBoundingClientRect();
                    const bar = lane.querySelector('.gma-finish-bar').getBoundingClientRect();
                    const chipX = centerX(chip);
                    return {
                        lane: lane.dataset.lane,
                        chip: chip.textContent.trim(),
                        miss: lane.querySelector('.gma-finish-miss').textContent,
                        closer: lane.hasAttribute('data-closer'),
                        barError: Math.max(Math.abs(bar.left - Math.min(chipX, needleX)), Math.abs(bar.right - Math.max(chipX, needleX))),
                        chipInside: chipRect.left >= finishRect.left - 1 && chipRect.right <= finishRect.right + 1
                    };
                }) : [];
                const layer = document.querySelector('.gma-celebration');
                const layerRect = layer.getBoundingClientRect();
                const clip = getComputedStyle(layer).clipPath;
                const mask = new Path2D(clip.match(/"(.*)"/)[1]);
                const maskContext = document.createElement('canvas').getContext('2d');
                const protectedCenters = ['#modalProfilePic', '.chrono-age-heading', '#gmaRealBubble', '#gmaFinish', '#gmaPayoffRegion', '#closeAthleteDetailsModal']
                    .map(selector => document.querySelector(selector).getBoundingClientRect())
                    .filter(rect => rect.width && rect.height)
                    .every(rect => !maskContext.isPointInPath(mask,
                        rect.left + rect.width / 2 - layerRect.left,
                        rect.top + rect.height / 2 - layerRect.top, 'evenodd'));
                const sparks = window.__gmaSparks.map(spark => ({
                    dx: Number.parseFloat(spark.style.getPropertyValue('--gma-spark-dx')),
                    dy: Number.parseFloat(spark.style.getPropertyValue('--gma-spark-dy')),
                    background: getComputedStyle(spark).backgroundColor,
                    quadrant: spark.dataset.quadrant
                }));
                return {
                    poseFrozen: document.getAnimations().every(animation => !animation.pending && animation.playState !== 'running'),
                    state: finish?.dataset.state ?? '',
                    tone: finish?.dataset.tone ?? '',
                    hidden: finish?.getAttribute('aria-hidden') ?? '',
                    needleError: finish ? Math.abs(needleX - centerX(real)) : -1,
                    guessBubbleOpacity: Number(getComputedStyle(document.getElementById('gmaBubble')).opacity),
                    lanes,
                    protectedCenters,
                    sparkCount: sparks.length,
                    sparksAimedAtFace: sparks.filter(spark => spark.dy < 0 && Math.abs(spark.dx) < Math.abs(spark.dy) * 1.2).length,
                    sparkDiscs: sparks.filter(spark => spark.background !== 'rgba(0, 0, 0, 0)').length,
                    quadrants: new Set(sparks.map(spark => spark.quadrant)).size,
                    bannerMarks: document.querySelectorAll('.gma-pop-banner .gma-pop-banner-mark').length
                };
            }
            """);
        Assert.True(payoff.GetProperty("poseFrozen").GetBoolean(), "The mask and protected geometry must be sampled after the compositor pause completes.");
        Assert.Equal("scored", payoff.GetProperty("state").GetString());
        Assert.Equal("crowd", payoff.GetProperty("tone").GetString());
        Assert.Equal("true", payoff.GetProperty("hidden").GetString());
        Assert.InRange(payoff.GetProperty("needleError").GetDouble(), 0, 2);
        Assert.Equal(0, payoff.GetProperty("guessBubbleOpacity").GetDouble());
        var lanes = payoff.GetProperty("lanes").EnumerateArray()
            .ToDictionary(lane => lane.GetProperty("lane").GetString()!, lane => lane);
        Assert.Equal(new[] { "crowd", "you" }, lanes.Keys.Order().ToArray());
        Assert.Equal("54", lanes["you"].GetProperty("chip").GetString());
        Assert.Equal("13", lanes["you"].GetProperty("miss").GetString());
        Assert.True(lanes["you"].GetProperty("closer").GetBoolean(), "The closer lane is not marked.");
        Assert.Equal("100", lanes["crowd"].GetProperty("chip").GetString());
        Assert.Equal("59", lanes["crowd"].GetProperty("miss").GetString());
        Assert.False(lanes["crowd"].GetProperty("closer").GetBoolean());
        Assert.All(lanes.Values, lane =>
        {
            Assert.InRange(lane.GetProperty("barError").GetDouble(), 0, 2);
            Assert.True(lane.GetProperty("chipInside").GetBoolean(), $"The {lane.GetProperty("lane").GetString()} chip leaves the ruler.");
        });
        Assert.True(payoff.GetProperty("protectedCenters").GetBoolean(), "Sparks can paint over the face, labels, finish or controls.");
        Assert.Equal(48, payoff.GetProperty("sparkCount").GetInt32());
        Assert.Equal(0, payoff.GetProperty("sparksAimedAtFace").GetInt32());
        Assert.Equal(0, payoff.GetProperty("sparkDiscs").GetInt32());
        Assert.True(payoff.GetProperty("quadrants").GetInt32() >= 3);
        Assert.Equal(2, payoff.GetProperty("bannerMarks").GetInt32());

        // Replaying another athlete starts from a clean ruler.
        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageB, slug = "payoff-crowd-next" });
        await page.WaitForFunctionAsync("() => document.getElementById('gmaRange')?.disabled === false");
        Assert.Equal(0, await page.Locator("#gmaFinish, #gmaBubble.gma-bubble-planted").CountAsync());
        Assert.Null(await page.Locator("#guessAgeContainer").GetAttributeAsync("data-gma-finish"));
        Assert.Null(await page.Locator("#guessAgeContainer").GetAttributeAsync("data-gma-reaction"));
    }

    [Theory]
    [InlineData("44", 54, "plain", "13", "3", "crowd")]
    [InlineData("null", 54, "first", "13", null, null)]
    [InlineData("49", 41, "exact", "0", "8", "you")]
    [InlineData("44.5", 47, "plain", "6", "3.5", "crowd")]
    [InlineData("47", 35, "plain", "6", "6", null)]
    public async Task Finish_PinsTheGuessThenScoresEachLaneAgainstTheAnswer(
        string previousCrowdAge, int guess, string tone, string youMiss, string? crowdMiss, string? closer)
    {
        await using var context = await NewStageContextAsync(
            Browser, App.BaseAddress,
            $$"""{"previousCrowdAge":{{previousCrowdAge}},"crowdAge":44,"crowdCount":12,"actualAge":41,"guessAccepted":true}""");
        var page = await OpenStageAsync(context, $"payoff-finish-{tone}-{guess}", guess);
        await PauseClockAsync(page);
        await page.Locator("#guessAgeContainer .gma-btn--primary").EvaluateAsync("button => button.click()");
        await page.WaitForFunctionAsync(
            "() => document.getElementById('gmaStatus')?.textContent?.includes('Actual age:') === true");

        // Before the answer runs, the guess waits on the ruler where it was let go.
        var pinned = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const finish = document.getElementById('gmaFinish');
                const chip = finish?.querySelector('.gma-finish-lane[data-lane="you"] .gma-finish-chip');
                // The pin is planted in place; a left transition would slide it in from the edge.
                const slides = chip?.getAnimations().some(animation => animation.transitionProperty === 'left') ?? false;
                finish?.getAnimations({ subtree: true }).forEach(animation => animation.finish());
                const range = document.getElementById('gmaRange');
                const rect = range.getBoundingClientRect();
                const thumb = Number.parseFloat(getComputedStyle(range).getPropertyValue('--gma-thumb-size'));
                const age = Number(document.getElementById('gmaBubble').dataset.age);
                const expected = rect.left + thumb / 2 + (age - Number(range.min)) / (Number(range.max) - Number(range.min)) * (rect.width - thumb);
                const chipRect = chip?.getBoundingClientRect();
                return {
                    slides,
                    state: finish?.dataset.state ?? '',
                    chip: chip?.textContent.trim() ?? '',
                    chipError: chipRect ? Math.abs(chipRect.left + chipRect.width / 2 - expected) : -1,
                    planted: document.getElementById('gmaBubble').classList.contains('gma-bubble-planted'),
                    reactions: document.querySelectorAll('.gma-reaction').length
                };
            }
            """);
        Assert.Equal("pinned", pinned.GetProperty("state").GetString());
        Assert.False(pinned.GetProperty("slides").GetBoolean(), "The pin slides in from the ruler's edge.");
        Assert.Equal(guess.ToString(System.Globalization.CultureInfo.InvariantCulture), pinned.GetProperty("chip").GetString());
        Assert.InRange(pinned.GetProperty("chipError").GetDouble(), 0, 2);
        Assert.True(pinned.GetProperty("planted").GetBoolean(), "The guess bubble still floats over the pinned guess.");
        // Only the exact guess's eyes may show early; any other reaction would give away the direction.
        Assert.Equal(tone == "exact" ? 1 : 0, pinned.GetProperty("reactions").GetInt32());

        await AdvanceRevealUntilAsync(page, "() => !!document.querySelector('#gmaRealBubble.is-settled')");
        // The exact guess's eyes have already had their moment during the long feint.
        Assert.Equal(tone == "exact" ? 0 : 1, await page.Locator(".gma-reaction").CountAsync());
        Assert.Equal("zoomed", await page.Locator("#gmaFinish").GetAttributeAsync("data-state"));
        await page.Clock.RunForAsync(FinishBeatMs);

        var scored = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const finish = document.getElementById('gmaFinish');
                const lane = kind => finish.querySelector(`.gma-finish-lane[data-lane="${kind}"]`);
                return {
                    state: finish.dataset.state,
                    tone: finish.dataset.tone,
                    lanes: finish.querySelectorAll('.gma-finish-lane').length,
                    youMiss: lane('you').querySelector('.gma-finish-miss').textContent,
                    crowdMiss: lane('crowd')?.querySelector('.gma-finish-miss').textContent ?? null,
                    crowdChip: lane('crowd')?.querySelector('.gma-finish-chip').textContent.trim() ?? null,
                    closer: [...finish.querySelectorAll('.gma-finish-lane[data-closer]')].map(element => element.dataset.lane).join(',') || null
                };
            }
            """);
        Assert.Equal("scored", scored.GetProperty("state").GetString());
        Assert.Equal(tone, scored.GetProperty("tone").GetString());
        Assert.Equal(crowdMiss is null ? 1 : 2, scored.GetProperty("lanes").GetInt32());
        Assert.Equal(youMiss, scored.GetProperty("youMiss").GetString());
        Assert.Equal(crowdMiss, scored.GetProperty("crowdMiss").GetString());
        Assert.Equal(crowdMiss is null ? null : previousCrowdAge, scored.GetProperty("crowdChip").GetString());
        Assert.Equal(closer, scored.GetProperty("closer").GetString());
    }

    [Fact]
    public async Task ExactJackpot_LandsInBeatsAroundTheAnswerAndFadesOutInsteadOfCutting()
    {
        await using var context = await NewStageContextAsync(
            Browser, App.BaseAddress,
            """{"previousCrowdAge":49,"crowdAge":49,"crowdCount":12,"actualAge":41,"guessAccepted":true}""");
        var page = await OpenStageAsync(context, "payoff-exact-test", 41);
        await SubmitAndSettleAsync(page);
        for (var elapsed = 0; elapsed < 3000 && await page.Locator(".gma-exact-jackpot").CountAsync() == 0; elapsed += 50)
            await page.Clock.RunForAsync(50);
        await page.Clock.RunForAsync(400);

        // JS timers are paused, but CSS animations are instantiated by the
        // browser's rendering timeline. Wait for both ribbons before sampling.
        await page.WaitForFunctionAsync("""
            () => {
                const tracks = [...document.querySelectorAll('.gma-exact-jackpot-marquee-track')];
                return tracks.length === 2 && tracks.every(track => track.getAnimations()
                    .some(animation => animation.animationName === 'gma-exact-marquee-run'));
            }
            """);

        var opening = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const overlay = document.querySelector('.gma-exact-jackpot');
                const answer = document.getElementById('gmaRealBubble').getBoundingClientRect();
                const copy = overlay.querySelector('.gma-exact-jackpot-copy');
                const scrim = overlay.querySelector('.gma-exact-jackpot-scrim');
                const decoration = overlay.querySelector('.gma-exact-jackpot-decoration');
                const decorationRect = decoration.getBoundingClientRect();
                const protection = new Path2D(getComputedStyle(decoration).clipPath.match(/"(.*)"/)[1]);
                const protectionContext = document.createElement('canvas').getContext('2d');
                const protectedStage = ['#modalProfilePic', '#gmaRealBubble', '#gmaPayoffRegion']
                    .map(selector => document.querySelector(selector).getBoundingClientRect())
                    .filter(rect => rect.width && rect.height)
                    .every(rect => !protectionContext.isPointInPath(protection,
                        rect.left + rect.width / 2 - decorationRect.left,
                        rect.top + rect.height / 2 - decorationRect.top, 'evenodd'));
                const beat = copy.getAnimations().find(animation => animation.animationName === 'gma-exact-copy-beat');
                const scrimBeat = scrim?.getAnimations().find(animation => animation.animationName === 'gma-exact-scrim-beat');
                const finite = value => Number.isFinite(value) ? value : -1;
                const sampleOpacity = (animation, element, time) => {
                    animation.pause();
                    animation.currentTime = time;
                    return Number(getComputedStyle(element).opacity);
                };
                const duration = beat ? beat.effect.getTiming().duration : 0;
                const marquees = [...overlay.querySelectorAll('.gma-exact-jackpot-marquee')].map(marquee => {
                    const track = marquee.querySelector('.gma-exact-jackpot-marquee-track');
                    const segments = track ? [...track.children].map(child => child.textContent) : [];
                    const run = track?.getAnimations().find(animation => animation.animationName === 'gma-exact-marquee-run');
                    const frames = run?.effect.getKeyframes() ?? [];
                    return {
                        segments: segments.length,
                        same: segments.length === 2 && segments[0] === segments[1],
                        fillsRibbon: track?.firstElementChild.offsetWidth >= marquee.clientWidth,
                        finite: run ? run.effect.getTiming().iterations !== Infinity : false,
                        endsAtHalf: String(frames[frames.length - 1]?.transform || '').includes('-50%')
                    };
                });
                return {
                    originXError: finite(Math.abs(Number.parseFloat(overlay.style.getPropertyValue('--gma-jackpot-x')) - (answer.left + answer.width / 2))),
                    originYError: finite(Math.abs(Number.parseFloat(overlay.style.getPropertyValue('--gma-jackpot-y')) - (answer.top + answer.height / 2))),
                    protectedStage,
                    beating: copy.classList.contains('is-beat'),
                    held: beat ? sampleOpacity(beat, copy, duration * 0.5) : -1,
                    cleared: beat ? sampleOpacity(beat, copy, duration * 0.999) : -1,
                    scrimHeld: scrimBeat ? sampleOpacity(scrimBeat, scrim, duration * 0.4) : -1,
                    scrimCleared: scrimBeat ? sampleOpacity(scrimBeat, scrim, duration * 0.999) : -1,
                    marquees
                };
            }
            """);
        // Measured once at launch while the answer is still bouncing into place.
        Assert.InRange(opening.GetProperty("originXError").GetDouble(), 0, 12);
        Assert.InRange(opening.GetProperty("originYError").GetDouble(), 0, 12);
        Assert.True(opening.GetProperty("protectedStage").GetBoolean(), "Jackpot marks can obscure the athlete or result.");
        Assert.True(opening.GetProperty("beating").GetBoolean(), "The jackpot copy does not land as a beat.");
        Assert.InRange(opening.GetProperty("held").GetDouble(), 0.99, 1);
        Assert.InRange(opening.GetProperty("cleared").GetDouble(), 0, 0.05);
        Assert.InRange(opening.GetProperty("scrimHeld").GetDouble(), 0.99, 1);
        Assert.InRange(opening.GetProperty("scrimCleared").GetDouble(), 0, 0.05);
        Assert.Equal(2, opening.GetProperty("marquees").GetArrayLength());
        foreach (var marquee in opening.GetProperty("marquees").EnumerateArray())
        {
            Assert.Equal(2, marquee.GetProperty("segments").GetInt32());
            Assert.True(marquee.GetProperty("same").GetBoolean());
            Assert.True(marquee.GetProperty("fillsRibbon").GetBoolean(), "A marquee segment is shorter than its ribbon.");
            Assert.True(marquee.GetProperty("finite").GetBoolean(), "A ribbon is missing its finite marquee animation: " + opening.GetRawText());
            Assert.True(marquee.GetProperty("endsAtHalf").GetBoolean());
        }

        // The escalation phase lands its own beat with its own copy.
        await page.EvaluateAsync("""
            () => {
                const copy = document.querySelector('.gma-exact-jackpot-copy');
                const openingBeat = copy.getAnimations().find(animation => animation.animationName === 'gma-exact-copy-beat');
                window.__gmaEscalationBeat = null;
                const capture = event => {
                    if (event.detail.phase !== 'escalation') return;
                    const beat = copy.getAnimations().find(animation => animation.animationName === 'gma-exact-copy-beat');
                    window.__gmaEscalationBeat = copy.classList.contains('is-beat') && Boolean(beat)
                        && beat !== openingBeat && (beat.currentTime === null || beat.currentTime < 1500);
                    window.removeEventListener('gma:exact-phase', capture);
                };
                window.addEventListener('gma:exact-phase', capture);
            }
            """);
        await page.Clock.RunForAsync(4800);
        Assert.Equal("escalation", await page.Locator(".gma-exact-jackpot").GetAttributeAsync("data-phase"));
        Assert.True(await page.EvaluateAsync<bool>("() => window.__gmaEscalationBeat === true"),
            "The escalation phase must start a new copy beat before the driver observes it.");

        // The finale holds, and the takeover dissolves before it is removed.
        // RunFor advances JS timers, while CSS uses the real rendering timeline.
        // Capture and pause the actual outro when it starts; on a busy runner its
        // full 900ms fade can finish before RunFor returns to the assertion.
        await page.EvaluateAsync("""
            () => {
                const overlay = document.querySelector('.gma-exact-jackpot');
                window.__gmaOutro = null;
                overlay.addEventListener('transitionrun', event => {
                    if (event.target !== overlay || event.propertyName !== 'opacity'
                        || overlay.dataset.ending !== 'true') return;
                    const fade = overlay.getAnimations().find(animation => animation.transitionProperty === 'opacity');
                    if (fade) {
                        fade.pause();
                        window.__gmaOutro = fade;
                    }
                });
            }
            """);
        await page.Clock.RunForAsync(9100);
        var ending = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const overlay = document.querySelector('.gma-exact-jackpot');
                const fade = window.__gmaOutro;
                const duration = fade?.effect.getTiming().duration ?? 0;
                const sample = progress => {
                    if (!fade) return -1;
                    fade.currentTime = duration * progress;
                    return Number(getComputedStyle(overlay).opacity);
                };
                return {
                    present: Boolean(overlay),
                    ending: overlay?.dataset.ending ?? '',
                    final: overlay?.querySelector('.gma-exact-jackpot-copy').classList.contains('is-final') ?? false,
                    fading: overlay?.getAnimations().some(animation => animation.transitionProperty === 'opacity') ?? false,
                    duration,
                    startOpacity: sample(0),
                    middleOpacity: sample(0.5),
                    endOpacity: sample(1)
                };
            }
            """);
        Assert.True(ending.GetProperty("present").GetBoolean());
        Assert.Equal("true", ending.GetProperty("ending").GetString());
        Assert.True(ending.GetProperty("final").GetBoolean());
        Assert.True(ending.GetProperty("fading").GetBoolean(), "The jackpot cuts out instead of fading.");
        Assert.Equal(900, ending.GetProperty("duration").GetDouble());
        Assert.InRange(ending.GetProperty("startOpacity").GetDouble(), 0.99, 1);
        Assert.InRange(ending.GetProperty("middleOpacity").GetDouble(), 0.001, 0.99);
        Assert.InRange(ending.GetProperty("endOpacity").GetDouble(), 0, 0.01);
        await page.Clock.RunForAsync(1200);
        Assert.Equal(0, await page.Locator(".gma-exact-jackpot").CountAsync());
    }

    [Fact]
    public async Task HandOff_SettlesTheProfileInBehindTheGlidingPortrait()
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            ViewportSize = new ViewportSize { Width = 1440, Height = 900 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.getElementById('gmaRange') && typeof updateYourGuess === 'function'");
        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageA, slug = "payoff-handoff-test" });
        await page.WaitForFunctionAsync(
            "() => getComputedStyle(document.querySelector('#guessAgeContainer .gma-actions')).opacity === '1'");
        await page.EvaluateAsync(
            """
            () => {
                const modalContent = document.querySelector('#detailsModal .modal-content');
                window.__gmaHandoff = new Promise(resolve => {
                    new MutationObserver((_, observer) => {
                        if (modalContent.classList.contains('guess-mode')) return;
                        observer.disconnect();
                        requestAnimationFrame(() => {
                            const settling = [...document.querySelectorAll('#athlete-profile > *')]
                                .filter(element => element.getAnimations().some(animation => animation.animationName === 'gma-profile-settle'));
                            const delays = settling.map(element => element.getAnimations()
                                .find(animation => animation.animationName === 'gma-profile-settle').effect.getTiming().delay);
                            resolve({
                                handoff: modalContent.classList.contains('gma-handoff'),
                                settling: settling.length,
                                portraitSettles: settling.some(element => element.classList.contains('portrait-wrapper')),
                                staggered: new Set(delays).size,
                                latest: Math.max(0, ...delays)
                            });
                        });
                    }).observe(modalContent, { attributes: true, attributeFilter: ['class'] });
                });
            }
            """);
        await page.Locator("#guessAgeContainer .gma-btn--ghost:not(#gmaSkipAll)").ClickAsync();
        var handoff = await page.EvaluateAsync<JsonElement>("() => window.__gmaHandoff");
        Assert.True(handoff.GetProperty("handoff").GetBoolean(), $"No hand-off reveal: {handoff}");
        Assert.True(handoff.GetProperty("settling").GetInt32() >= 3, $"Too few profile parts settle in: {handoff}");
        Assert.False(handoff.GetProperty("portraitSettles").GetBoolean());
        Assert.True(handoff.GetProperty("staggered").GetInt32() >= 3, $"The profile appears all at once: {handoff}");
        Assert.InRange(handoff.GetProperty("latest").GetDouble(), 100, 400);
        await page.WaitForFunctionAsync(
            "() => !document.querySelector('#detailsModal .modal-content').classList.contains('gma-handoff')",
            null, new PageWaitForFunctionOptions { Timeout = 5000 });
    }
}
