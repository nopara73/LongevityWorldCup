using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.GuessMyAgeBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class GuessMyAgePayoffBrowserTests
{
    [Theory]
    [InlineData(41, 41, "😱", null)]
    [InlineData(56, 56, "👀", null)]
    [InlineData(52, null, "😳", "First accepted guess!")]
    [InlineData(70, 20, "😂", "You beat the crowd!")]
    [InlineData(54, 41, null, "Bullseye!")]
    public async Task Reveal_KeepsTheSameGuessNeutralUntilTheAnswerLands(
        int actual, int? previousCrowdAge, string? face, string? reward)
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            JsonSerializer.Serialize(new { previousCrowdAge, crowdAge = actual, crowdCount = 12, actualAge = actual, guessAccepted = true }),
            390, 844);
        var page = await OpenStageAsync(context, "no-spoiler", 54);
        await PauseClockAsync(page);
        await page.Locator(".gma-btn--primary").EvaluateAsync("button => button.click()");
        await AdvanceRevealUntilAsync(page, "() => !!document.querySelector('#gmaRealBubble.is-travelling')");
        await page.Clock.RunForAsync(700);
        var moving = page.Locator("#gmaRealBubble.is-travelling");
        Assert.Equal(1, await moving.CountAsync());
        const string thumbFace = "bubble => getComputedStyle(bubble, '::before').content";
        Assert.Equal("\"🤔\"", await moving.EvaluateAsync<string>(thumbFace));
        // Every result for 54 starts with the same downward sweep, even a bullseye.
        Assert.InRange(int.Parse(await moving.InnerTextAsync()), 19, 53);
        Assert.Equal(0, await page.Locator(".gma-miss-icon, .gma-miss-scene, .gma-reaction, .gma-pop-banner, [data-gma-reaction]").CountAsync());
        Assert.Equal("Your guess: 54.", await page.Locator("#gmaStatus").TextContentAsync());
        await page.Clock.RunForAsync(2100);
        Assert.Equal(1, await moving.CountAsync());
        Assert.Equal(0, await page.Locator(".gma-miss-icon, .gma-miss-scene, .gma-reaction, .gma-pop-banner, [data-gma-reaction]").CountAsync());
        Assert.Equal("Your guess: 54.", await page.Locator("#gmaStatus").TextContentAsync());

        await AdvanceRevealUntilAsync(page, "() => !!document.querySelector('#gmaRealBubble.is-settled')");
        Assert.Equal("none", await page.Locator("#gmaRealBubble").EvaluateAsync<string>(thumbFace));
        Assert.Equal(actual.ToString(), await page.Locator("#gmaRealBubble").TextContentAsync());
        Assert.Contains($"Actual age: {actual}. Your guess: 54.", await page.Locator("#gmaStatus").TextContentAsync());
        if (reward != null)
            await Assertions.Expect(page.Locator(".gma-pop-banner-copy")).ToHaveTextAsync(reward);
        if (face == null)
        {
            Assert.Equal(0, await page.Locator(".gma-miss-icon, .gma-miss-scene").CountAsync());
            return;
        }
        await Assertions.Expect(page.Locator(".gma-miss-icon")).ToHaveTextAsync(face);
        if (reward != null)
        {
            Assert.Equal(0, await page.Locator(".gma-miss-scene").CountAsync());
            await page.Clock.RunForAsync(2800);
            Assert.Equal(0, await page.Locator(".gma-pop-banner").CountAsync());
        }
        await Assertions.Expect(page.Locator(".gma-miss-scene")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(30, 130)]
    [InlineData(125, 25)]
    public async Task NarrowCard_FitsEveryPieceOfALargeMiss(int guess, int actual)
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            JsonSerializer.Serialize(new { previousCrowdAge = actual, crowdAge = actual, crowdCount = 12, actualAge = actual, guessAccepted = true }), 320, 844);
        var page = await OpenStageAsync(context, "narrow-miss", guess);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        // Inspect each rendered year, including rotation. A count on the canvas alone
        // would not catch a truncated row or a pile spilling outside the card.
        await page.EvaluateAsync("""
            () => {
                document.querySelector('.gma-card').style.setProperty('max-width', '200px', 'important');
                window.missPieces = [];
                const draw = CanvasRenderingContext2D.prototype.drawImage;
                CanvasRenderingContext2D.prototype.drawImage = function (image, ...args) {
                    draw.call(this, image, ...args);
                    if (!this.canvas.classList.contains('gma-miss-scene')) return;
                    const [sx, , sw, , x, y, w, h] = args;
                    const tile = sx / sw;
                    if (![4, 5, 6, 11, 12].includes(tile)) return;
                    const transform = this.getTransform();
                    const corners = [x, x + w].flatMap(a => [y, y + h].map(b => transform.transformPoint({ x: a, y: b })));
                    window.missPieces.push({ pill: tile < 7, inside: w > 0 && h > 0 && corners.every(p =>
                        p.x >= 0 && p.x <= this.canvas.width && p.y >= 0 && p.y <= this.canvas.height) });
                };
            }
            """);

        await SubmitAndSettleAsync(page);

        var scene = page.Locator(".gma-miss-scene");
        await Assertions.Expect(scene).ToBeVisibleAsync();
        Assert.True(await scene.EvaluateAsync<bool>("""
            (scene, older) => {
                const card = document.querySelector('.gma-card').getBoundingClientRect();
                const rect = scene.getBoundingClientRect();
                return card.width <= 200 && rect.width > 0 && rect.height > 0
                    && rect.left >= card.left && rect.right <= card.right && rect.bottom <= card.bottom
                    && window.missPieces.length === 100 && window.missPieces.every(p => p.inside && p.pill === older);
            }
            """, guess > actual));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(60)]
    [InlineData(44)]
    public async Task StackedAges_KeepTheMissAndRewardInsideTheDialog(int? previousCrowdAge)
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            JsonSerializer.Serialize(new { previousCrowdAge, crowdAge = 44, crowdCount = 12, actualAge = 44, guessAccepted = true }), 320, 844);
        var page = await OpenStageAsync(context, "stacked-miss", 42);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '200%'");
        await SubmitAndSettleAsync(page);
        var payoff = page.Locator(previousCrowdAge == 44 ? ".gma-miss-scene" : ".gma-pop-banner");
        await Assertions.Expect(payoff).ToBeVisibleAsync();
        await Assertions.Expect(payoff).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.True(await payoff.EvaluateAsync<bool>("""
            element => {
                const modal = document.querySelector('#detailsModal .modal-content');
                const rect = element.getBoundingClientRect();
                return rect.top >= document.getElementById('gmaRange').getBoundingClientRect().bottom
                    && [modal, element].every(e => e.scrollHeight <= e.clientHeight + 1 && e.scrollWidth <= e.clientWidth + 1);
            }
            """));
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData("tap")]
    public async Task SkipDuringTravel_LandsOnceAndClearsTheMissOnReplay(string input)
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            """{"previousCrowdAge":12,"crowdAge":12,"crowdCount":12,"actualAge":12,"guessAccepted":true}""");
        var page = await OpenStageAsync(context, "skip-miss", 129);
        await Assertions.Expect(page.Locator(".gma-miss-icon, .gma-miss-scene, .gma-onlookers")).ToHaveCountAsync(0);
        await PauseClockAsync(page);
        await page.Locator(".gma-btn--primary").EvaluateAsync("button => button.click()");
        await AdvanceRevealUntilAsync(page, "() => !!document.querySelector('#gmaRealBubble.is-travelling')");
        await page.Clock.RunForAsync(500);
        if (input == "tap")
            await page.Locator(".gma-card").DispatchEventAsync("pointerdown");
        else
            await page.Keyboard.PressAsync(input);

        await Assertions.Expect(page.Locator("#gmaRealBubble.is-settled")).ToHaveTextAsync("12");
        await Assertions.Expect(page.Locator("#gmaBubble output")).ToHaveTextAsync("129");
        await Assertions.Expect(page.Locator("#closeAthleteDetailsModal")).ToBeFocusedAsync();
        var scene = page.Locator(".gma-miss-scene");
        await Assertions.Expect(scene).ToBeVisibleAsync();
        var pose = await scene.EvaluateAsync<string>("c => c.toDataURL()");
        await page.Clock.RunForAsync(850);
        Assert.Equal(pose, await scene.EvaluateAsync<string>("c => c.toDataURL()"));
        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageB, slug = "after-skip" });
        await page.Clock.RunForAsync(2000);
        await Assertions.Expect(page.Locator(".gma-miss-icon, .gma-miss-scene, #gmaRealBubble")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("#gmaRange")).ToBeEnabledAsync();
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(390, true)]
    public async Task Reveal_ShowsTheFullAgeBeyondTheSliderMaximum(int width, bool reducedMotion)
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            """{"previousCrowdAge":49,"crowdAge":49,"crowdCount":12,"actualAge":433,"guessAccepted":true}""", width, 844);
        var page = await OpenStageAsync(context, "beyond-the-slider", 54);
        if (reducedMotion)
            await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });

        await SubmitAndSettleAsync(page);

        Assert.Equal("433", await page.Locator("#gmaRealBubble").InnerTextAsync());
        Assert.Equal("130", await page.Locator("#gmaRange").InputValueAsync());
    }

    [Theory]
    [InlineData(1, 54)]
    [InlineData(130, 54)]
    public async Task PayoffGeometry_UsesLocalCoordinatesWhileTheCardScales(int actual, int guess)
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            JsonSerializer.Serialize(new { previousCrowdAge = (int?)null, crowdAge = guess, crowdCount = 1, actualAge = actual, guessAccepted = true }));
        var page = await OpenStageAsync(context, "payoff-scaled-geometry", guess);
        await SubmitAndSettleAsync(page);
        await page.EvaluateAsync("""
            () => {
                const card = document.getElementById('guessAgeContainer');
                card.style.animation = 'none';
                card.style.transform = 'scale(1.2)';
                document.getElementById('gmaGap').getAnimations().forEach(a => a.finish());
                document.getElementById('gmaRealBubble').getAnimations().forEach(a => a.finish());
                syncGmaGeometry();
            }
            """);
        var errors = await page.EvaluateAsync<double[]>("""
            () => {
                const range = document.getElementById('gmaRange');
                const rect = range.getBoundingClientRect();
                const scale = rect.width / range.offsetWidth;
                const thumb = parseFloat(getComputedStyle(range).getPropertyValue('--gma-thumb-size'));
                const expected = age => rect.left + scale * (thumb / 2
                    + (age - Number(range.min)) / (Number(range.max) - Number(range.min)) * (range.offsetWidth - thumb));
                const guess = document.getElementById('gmaBubble');
                const real = document.getElementById('gmaRealBubble');
                const gap = document.getElementById('gmaGap').getBoundingClientRect();
                const x = element => { const r = element.getBoundingClientRect(); return r.left + r.width / 2; };
                const gx = expected(Number(guess.dataset.age));
                const ax = expected(Number(real.dataset.age));
                return [Math.abs(x(guess) - gx), Math.abs(x(real) - ax),
                    Math.abs(gap.left - Math.min(gx, ax)), Math.abs(gap.right - Math.max(gx, ax))];
            }
            """);
        Assert.All(errors, error => Assert.InRange(error, 0, 2));
    }

    [Theory]
    [InlineData("close")]
    [InlineData("loading")]
    [InlineData("replay")]
    [InlineData("reduce")]
    [InlineData("complete")]
    public async Task HandoffCancellation_RestoresEveryInlineStyleAndDoesNotRestart(string interruption)
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            """{"previousCrowdAge":49,"crowdAge":49,"crowdCount":12,"actualAge":41,"guessAccepted":true}""");
        var page = await OpenStageAsync(context, "payoff-handoff-cancel", 33);
        await PauseClockAsync(page);
        await page.EvaluateAsync("""
            () => {
                document.querySelector('#detailsModal .modal-content').classList.remove('guess-mode');
            }
            """);
        await page.EvaluateAsync("""
            () => {
                window.__handoffPriorStyles = [...document.querySelectorAll('#detailsModal .modal-content *')]
                    .map(element => [element, element.style.getPropertyValue('--gma-handoff-index')]);
                revealGmaProfileAfterHandoff();
            }
            """);
        Assert.True(await page.Locator(".modal-content").EvaluateAsync<bool>("e => e.classList.contains('gma-handoff')"));
        if (interruption == "reduce")
            await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });
        else
            await page.EvaluateAsync("""
                interruption => {
                    const content = document.querySelector('#detailsModal .modal-content');
                    if (interruption === 'close') document.getElementById('detailsModal').style.display = 'none';
                    if (interruption === 'loading') content.classList.add('is-loading');
                    if (interruption === 'replay') {
                        content.dataset.athleteSlug = 'payoff-next-athlete';
                        content.dataset.profileImageId = 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb';
                        content.classList.add('guess-mode');
                    }
                }
                """, interruption);
        await page.Clock.RunForAsync(interruption == "complete" ? 1300 : 64);
        await page.WaitForFunctionAsync("() => !document.querySelector('.modal-content').classList.contains('gma-handoff')");
        Assert.Equal(0, await page.EvaluateAsync<int>("""
            () => window.__handoffPriorStyles.filter(([element, before]) =>
                element.style.getPropertyValue('--gma-handoff-index') !== before).length
            """));
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.NoPreference });
        await page.Clock.RunForAsync(2000);
        Assert.Equal(0, await page.Locator("[data-gma-handoff-part]").CountAsync());
        Assert.False(await page.EvaluateAsync<bool>("""
            () => document.getAnimations().some(a => a.animationName === 'gma-profile-settle')
            """));
    }

    [Fact]
    public async Task JackpotOrigin_FollowsTheAnswerDuringLayoutChanges()
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            """{"previousCrowdAge":49,"crowdAge":49,"crowdCount":12,"actualAge":41,"guessAccepted":true}""");
        var page = await OpenStageAsync(context, "payoff-origin-layout", 41);
        await SubmitAndSettleAsync(page);
        for (var elapsed = 0; elapsed < 3000 && await page.Locator(".gma-exact-jackpot").CountAsync() == 0; elapsed += 50)
            await page.Clock.RunForAsync(50);
        await page.Clock.RunForAsync(1000);
        await page.EvaluateAsync("""
            () => {
                document.getElementById('guessAgeContainer').getAnimations({ subtree: true }).forEach(a => a.pause());
                document.getElementById('guessAgeContainer').style.translate = '0 65px';
            }
            """);
        await page.Clock.RunForAsync(64);
        var errors = await page.EvaluateAsync<double[]>("""
            () => {
                const overlay = document.querySelector('.gma-exact-jackpot');
                const answer = document.getElementById('gmaRealBubble').getBoundingClientRect();
                const stage = overlay.getBoundingClientRect();
                return [Math.abs(stage.left + parseFloat(overlay.style.getPropertyValue('--gma-jackpot-x')) - answer.left - answer.width / 2),
                    Math.abs(stage.top + parseFloat(overlay.style.getPropertyValue('--gma-jackpot-y')) - answer.top - answer.height / 2)];
            }
            """);
        Assert.All(errors, error => Assert.InRange(error, 0, 2));
    }

    [Theory]
    [InlineData(41)]
    [InlineData(54)]
    public async Task LiveReducedMotion_EndsDecorationsUntilTheNextAthlete(int guess)
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            """{"previousCrowdAge":100,"crowdAge":100,"crowdCount":12,"actualAge":41,"guessAccepted":true}""");
        var page = await OpenStageAsync(context, "payoff-live-reduced", guess);
        await SubmitAndSettleAsync(page);
        await page.Clock.RunForAsync(64);
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });
        await Assertions.Expect(page.Locator("#detailsModal .modal-content"))
            .ToHaveClassAsync(new Regex("(^|\\s)gma-motion-stopped(\\s|$)"));
        await page.Clock.RunForAsync(64);
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.NoPreference });
        await page.Clock.RunForAsync(64);
        Assert.Equal(0, await page.Locator(".gma-reaction, .gma-celebration-spark, .gma-exact-jackpot").CountAsync());
        Assert.False(await page.EvaluateAsync<bool>("""
            () => document.getAnimations().some(a => a.playState === 'running'
                && a.effect.target?.closest?.('#guessAgeContainer'))
            """));
        Assert.Equal("1", await page.Locator(".gma-pop-banner").EvaluateAsync<string>("e => getComputedStyle(e).opacity"));
        await page.Clock.RunForAsync(17000);
        Assert.False(await page.Locator(".modal-content").EvaluateAsync<bool>("e => e.classList.contains('gma-motion-stopped')"));

        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageB, slug = "payoff-next-normal" });
        Assert.False(await page.Locator(".modal-content").EvaluateAsync<bool>("e => e.classList.contains('gma-motion-stopped')"));
        Assert.Equal(0, await page.Locator(".gma-pop-banner").CountAsync());
        Assert.False(await page.Locator("#gmaRange").IsDisabledAsync());
    }

    [Fact]
    public async Task LoadingDuringAResult_CancelsThePresentationBeforeItCanReturn()
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            """{"previousCrowdAge":100,"crowdAge":100,"crowdCount":12,"actualAge":41,"guessAccepted":true}""");
        var page = await OpenStageAsync(context, "payoff-interrupted-loading", 54);
        await SubmitAndSettleAsync(page);
        await page.EvaluateAsync("""
            () => document.querySelector('#detailsModal .modal-content').classList.add('is-loading')
            """);
        await page.Clock.RunForAsync(100);
        Assert.Equal(0, await page.Locator(".gma-celebration-spark, .gma-pop-banner, .gma-reaction, #gmaGap").CountAsync());
        Assert.Equal(0, await page.Locator("#gmaRealBubble, #guessAgeContainer.is-submitting, #guessAgeContainer.is-revealing, #guessAgeContainer.celebrate-better").CountAsync());
        Assert.Null(await page.Locator("#guessAgeContainer").GetAttributeAsync("data-gma-reaction"));
        Assert.Equal("", await page.Locator("#guessAgeContainer").EvaluateAsync<string>("e => e.style.getPropertyValue('--gma-exit-height')"));
        await page.Clock.RunForAsync(20000);
        Assert.True(await page.Locator(".modal-content").EvaluateAsync<bool>("e => e.classList.contains('guess-mode')"));
    }

    [Theory]
    [InlineData(320, 760)]
    [InlineData(390, 844)]
    [InlineData(1440, 900)]
    public async Task EnlargedJackpot_KeepsTheLandedCopyAndFinalePulseInsideTheViewport(int width, int height)
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            """{"previousCrowdAge":100,"crowdAge":100,"crowdCount":12,"actualAge":41,"guessAccepted":true}""", width, height);
        var page = await OpenStageAsync(context, "payoff-enlarged-jackpot", 41);
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '200%'");
        await SubmitAndSettleAsync(page);
        // The waves are scheduled together. Advance to the finale without painting
        // every intervening confetti frame, then sample the actual CSS pulse.
        await AdvanceRevealUntilAsync(page, "() => !!document.querySelector('.gma-exact-jackpot')");
        await page.Clock.FastForwardAsync(12100);
        Assert.Equal("finale", await page.Locator(".gma-exact-jackpot").GetAttributeAsync("data-phase"));
        await page.EvaluateAsync("""
            async () => {
                await document.fonts.ready;
                for (const animation of document.querySelector('.gma-exact-jackpot-copy').getAnimations({ subtree: true })) {
                    animation.pause();
                    const timing = animation.effect.getTiming();
                    animation.currentTime = animation.animationName === 'gma-exact-title-finale'
                        ? timing.delay + timing.duration * 0.52 : timing.delay + timing.duration;
                }
            }
            """);
        var bounds = await page.EvaluateAsync<JsonElement>("""
            () => [...document.querySelectorAll('.gma-exact-jackpot-kicker, .gma-exact-jackpot-title, .gma-exact-jackpot-subtitle')]
                .map(element => {
                    const range = document.createRange(); range.selectNodeContents(element);
                    const rect = range.getBoundingClientRect();
                    return { text: element.textContent, left: rect.left, right: rect.right, top: rect.top, bottom: rect.bottom };
                })
            """);
        Assert.Equal(3, bounds.GetArrayLength());
        foreach (var bound in bounds.EnumerateArray())
        {
            Assert.True(bound.GetProperty("left").GetDouble() >= 0
                && bound.GetProperty("right").GetDouble() <= width
                && bound.GetProperty("top").GetDouble() >= 0
                && bound.GetProperty("bottom").GetDouble() <= height, $"Jackpot copy is clipped: {bound}");
        }
    }

    [Fact]
    public async Task Handoff_RevealsAKeyboardFocusedPartWithoutRestartingItOnBlur()
    {
        await using var context = await NewStageContextAsync(Browser, App.BaseAddress,
            """{"previousCrowdAge":100,"crowdAge":100,"crowdCount":12,"actualAge":41,"guessAccepted":true}""");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/patrick-ruff?guessmyage=1", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.querySelector('.modal-content.guess-mode:not(.is-loading)')");
        await page.Clock.InstallAsync();
        await PauseClockAsync(page);
        await page.Locator(".gma-btn--ghost:not(#gmaSkipAll)").EvaluateAsync("e => e.click()");
        await page.Clock.RunForAsync(300);
        var focus = await page.EvaluateAsync<JsonElement>("""
            () => {
                revealGmaProfileAfterHandoff();
                document.querySelector('.modal-content').getAnimations({ subtree: true })
                    .filter(a => a.animationName === 'gma-profile-settle')
                    .forEach(a => { a.pause(); a.currentTime = 0; });
                const parts = [...document.querySelectorAll('[data-gma-handoff-part]')];
                const part = parts.find(p => p.querySelector('button:not(:disabled),a[href],[tabindex="0"]'));
                const control = part.querySelector('button:not(:disabled),a[href],[tabindex="0"]');
                control.focus();
                const focusedOpacity = getComputedStyle(part).opacity;
                const focused = document.activeElement === control;
                control.blur();
                return {
                    focused, focusedOpacity, blurredOpacity: getComputedStyle(part).opacity,
                    released: !part.hasAttribute('data-gma-handoff-part'),
                    otherPartsStillStagger: parts.some(p => p !== part && p.getAnimations()
                        .some(a => a.animationName === 'gma-profile-settle'))
                };
            }
            """);
        Assert.True(focus.GetProperty("focused").GetBoolean());
        Assert.Equal("1", focus.GetProperty("focusedOpacity").GetString());
        Assert.Equal("1", focus.GetProperty("blurredOpacity").GetString());
        Assert.True(focus.GetProperty("released").GetBoolean());
        Assert.True(focus.GetProperty("otherPartsStillStagger").GetBoolean());
    }
}
