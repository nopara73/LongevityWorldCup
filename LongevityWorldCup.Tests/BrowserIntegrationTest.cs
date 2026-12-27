using Microsoft.Playwright;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace LongevityWorldCup.Tests;

/// <summary>
/// Leases the single test-process Chromium instance to one bounded browser-work
/// collection. Collections overlap through independent physical contexts
/// without multiplying renderer/browser processes.
/// </summary>
public sealed class PlaywrightBrowserFixture : IAsyncLifetime
{
    private SharedPlaywrightBrowser.Lease? _lease;

    public IBrowser Browser { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _lease = await SharedPlaywrightBrowser.AcquireAsync();
        Browser = _lease.Browser;
    }

    public async Task DisposeAsync()
    {
        if (_lease is not null)
            await _lease.DisposeAsync();
    }
}

/// <summary>
/// Reference-counts Chromium across xUnit collection fixtures. The last active
/// collection closes the browser deterministically; a later filtered collection
/// can safely create a new generation after that boundary.
/// </summary>
internal static class SharedPlaywrightBrowser
{
    private static readonly object Sync = new();
    private static Task<State>? s_stateTask;
    private static int s_leaseCount;

    public static async Task<Lease> AcquireAsync()
    {
        Task<State> stateTask;
        lock (Sync)
        {
            s_leaseCount++;
            stateTask = s_stateTask ??= State.StartAsync();
        }

        try
        {
            return new Lease(stateTask, await stateTask);
        }
        catch
        {
            ReleaseFailedAcquisition(stateTask);
            throw;
        }
    }

    private static void ReleaseFailedAcquisition(Task<State> stateTask)
    {
        lock (Sync)
        {
            s_leaseCount--;
            if (s_leaseCount == 0 && ReferenceEquals(s_stateTask, stateTask))
                s_stateTask = null;
        }
    }

    private static async ValueTask ReleaseAsync(Task<State> stateTask, State state)
    {
        State? stateToDispose = null;
        lock (Sync)
        {
            s_leaseCount--;
            if (s_leaseCount == 0 && ReferenceEquals(s_stateTask, stateTask))
            {
                s_stateTask = null;
                stateToDispose = state;
            }
        }

        if (stateToDispose is not null)
            await stateToDispose.DisposeAsync();
    }

    internal sealed class Lease(Task<State> stateTask, State state) : IAsyncDisposable
    {
        private int _disposed;

        public IBrowser Browser => state.Browser;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                await ReleaseAsync(stateTask, state);
        }
    }

    internal sealed class State(IPlaywright playwright, IBrowser browser) : IAsyncDisposable
    {
        public IBrowser Browser { get; } = browser;

        public static async Task<State> StartAsync()
        {
            var playwright = await Playwright.CreateAsync();
            try
            {
                var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
                {
                    Headless = true
                });
                return new State(playwright, browser);
            }
            catch
            {
                playwright.Dispose();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Browser.CloseAsync();
            }
            finally
            {
                playwright.Dispose();
            }
        }
    }
}

/// <summary>
/// Owns one production-equivalent application for one bounded browser-work
/// collection. Tests that mutate shared domain state opt into their own app.
/// </summary>
public sealed class BrowserTestAppFixture : IAsyncLifetime
{
    public BrowserTestApp App { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        App = await BrowserTestApp.StartAsync();
        // Shared browser tests exercise the complete footer and menu with a test key.
        App.ConfigureWebPush();
    }

    public async Task DisposeAsync()
    {
        if (App is not null)
            await App.DisposeAsync();
    }
}

/// <summary>
/// Exposes the collection-owned browser and application. Each test
/// remains responsible for disposing its own isolated browser contexts.
/// </summary>
public abstract class BrowserIntegrationTest(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : IAsyncLifetime
{
    private BrowserTestApp? _isolatedApp;

    protected BrowserTestApp App => _isolatedApp ?? appFixture.App;
    protected IBrowser Browser => browserFixture.Browser;
    protected virtual bool UseIsolatedApplicationPerTest => false;

    protected static async Task PauseBrowserClockAsync(IPage page, DateTime? time = null)
    {
        var pauseAt = time ?? DateTime.UtcNow;
        // Keep the target from becoming past while the pause command reaches the renderer.
        await page.Clock.SetFixedTimeAsync(pauseAt);
        await page.Clock.PauseAtAsync(pauseAt);
        // Let test-driven advances move Date.now along with timers.
        await page.Clock.SetSystemTimeAsync(pauseAt);
    }

    // A failed browser action may leave its renderer unresponsive. Keep evidence
    // collection bounded, and preserve the original exception if it also fails.
    protected static async Task WriteFailureDiagnosticsAsync(
        IPage page, ITestOutputHelper output, string operation, string expression, object? argument = null)
    {
        try
        {
            var state = await page.EvaluateAsync<System.Text.Json.JsonElement>(expression, argument)
                .WaitAsync(TimeSpan.FromSeconds(2));
            output.WriteLine($"{operation}: {state}");
        }
        catch (Exception error)
        {
            output.WriteLine($"{operation}: browser diagnostics unavailable ({error.GetType().Name}: {error.Message})");
        }
    }

    protected static async Task ScrollToAndDecodeImageAsync(ILocator image)
    {
        await image.EvaluateAsync("img => img.scrollIntoView({ block: 'center', behavior: 'instant' })");
        // Scrolling schedules the lazy load. Chromium can reject decode() before it starts.
        await Assertions.Expect(image).ToHaveJSPropertyAsync("complete", true);
        await image.EvaluateAsync("img => img.decode()");
    }

    // Scroll/view timelines settle at a scroll position, not after elapsed time.
    // Poll finite clock-driven effects with a deadline instead of awaiting every
    // animation's finished promise. A paused effect holds its sampled position.
    // A selector limits effect targets; include descendants explicitly when needed.
    protected static async Task WaitForFiniteAnimationsAsync(IPage page, string? selector = null)
    {
        await page.WaitForFunctionAsync("""
            selector => {
                document.body.getBoundingClientRect();
                return document.getAnimations()
                    .filter(animation => animation.timeline === document.timeline
                        && Number.isFinite(animation.effect?.getComputedTiming().endTime)
                        && (!selector || animation.effect?.target?.matches?.(selector)))
                    .every(animation => !animation.pending
                        && ['finished', 'idle', 'paused'].includes(animation.playState));
            }
            """, selector, new() { Timeout = 10_000 });
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
    }

    // A profile tells its story once the reader nears the end of its biomarkers.
    protected static async Task RevealAthleteStoryAsync(IPage page)
    {
        // The compact loading card already contains the proofs element, but
        // cannot scroll far enough to trigger the story's observer.
        await page.Locator("#detailsModal .modal-content[data-athlete-slug]:not(.is-loading) #athlete-proofs").EvaluateAsync(
            "proofs => proofs.scrollIntoView({ block: 'end', behavior: 'instant' })");
        await WaitForAthleteStoryAsync(page);
    }

    protected static Task WaitForAthleteStoryAsync(IPage page) => page.WaitForFunctionAsync("""
        () => {
            const story = document.getElementById('athleteHighlights');
            return !!story && !story.hidden && document.fonts.status === 'loaded'
                && story.querySelector('.events-board')?.getAttribute('aria-busy') === 'false'
                && !!story.querySelector('tr.main-row');
        }
        """);

    protected async Task RouteAthleteFixtureAsync(IBrowserContext context, Action<JsonArray> transform)
    {
        // Prepare transformed data before navigation instead of spending the
        // browser's initialization deadline on a second intercepted HTTP fetch.
        using var client = App.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);
        var athletes = JsonNode.Parse(await client.GetStringAsync("/api/data/athletes"))!.AsArray();
        transform(athletes);
        var body = athletes.ToJsonString();
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            Status = 200, ContentType = "application/json", Body = body
        }));
    }

    public virtual async Task InitializeAsync()
    {
        if (UseIsolatedApplicationPerTest)
            _isolatedApp = await BrowserTestApp.StartAsync();
    }

    public virtual async Task DisposeAsync()
    {
        if (_isolatedApp is not null)
            await _isolatedApp.DisposeAsync();
    }
}
