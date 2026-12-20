using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class FooterCompositionBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private static readonly string[] Labels =
        ["Merch", "GitHub", "History", "Ruleset", "Contact", "Podcast", "Instagram", "YouTube", "X", "Nostr", "Reddit", "Threads", "Mastodon", "Telegram", "RSS", "Browser notifications", "MCP", "API docs"];

    private static readonly string[] Destinations =
    [
        "https://merch.longevityworldcup.com/", "https://github.com/nopara73/LongevityWorldCup/",
        "/history", "/ruleset", "mailto:hi@longevityworldcup.com",
        "https://www.youtube.com/playlist?list=PL4nqc85w185sO4i7eR3oUO_lMmlJ2K1cL",
        "https://www.instagram.com/LongevityWorldCup/", "https://www.youtube.com/@longevityworldcup",
        "https://x.com/LongevityWorldC", "https://primal.net/p/npub1dgxhzvhhca4hrpzmakc2n8hpvmawtvlacdy80r4wsaghf4h5486sg8tqtl",
        "https://www.reddit.com/r/LongevityWorldCup/", "https://www.threads.com/@longevityworldcup",
        "https://mastodon.social/@longevityworldcup", "https://t.me/longevityworldcup", "/feeds/events.rss", "/events#eventBoardTitle",
        "/plugin/support#mcp", "/swagger/index.html"
    ];

    [Theory]
    [InlineData("/", 1440, false, false, 100)]
    [InlineData("/history", 1440, true, false, 200)]
    [InlineData("/ruleset", 320, false, true, 100)]
    [InlineData("/ruleset", 320, true, true, 200)]
    [InlineData("/ruleset", 376, false, false, 100)]
    [InlineData("/ruleset", 377, true, false, 100)]
    [InlineData("/ruleset", 378, false, false, 100)]
    [InlineData("/ruleset", 390, false, true, 100)]
    [InlineData("/ruleset", 390, true, true, 200)]
    [InlineData("/events", 600, true, false, 200)]
    [InlineData("/leaderboard", 768, false, true, 200)]
    [InlineData("/longevitymaxxing", 844, true, true, 100)]
    public async Task Footer_PreservesIconDesignTargetsAndOrderWithActualTextEnlargement(
        string path, int width, bool dark, bool touch, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce, IsMobile = touch, HasTouch = touch
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        var labels = page.Locator(".footer-link-label");
        var originalSizes = await labels.EvaluateAllAsync<double[]>("labels => labels.map(l => parseFloat(getComputedStyle(l).fontSize))");
        if (textPercent != 100)
        {
            await labels.EvaluateAllAsync<object>(
                "(labels, sizes) => labels.forEach((label, i) => label.style.fontSize = sizes[i] * 2 + 'px')", originalSizes);
        }
        await page.Locator(".footer").ScrollIntoViewIfNeededAsync();
        await SettleAsync(page);
        var sizes = await labels.EvaluateAllAsync<double[]>("labels => labels.map(l => parseFloat(getComputedStyle(l).fontSize))");
        for (var i = 0; i < sizes.Length; i++) Assert.InRange(sizes[i], originalSizes[i] * textPercent / 100 - 0.1, originalSizes[i] * textPercent / 100 + 0.1);
        var links = page.Locator(".footer .footer-link");
        Assert.Equal(Labels, await links.EvaluateAllAsync<string[]>("links => links.map(l => l.textContent.trim() || l.title)"));
        Assert.Equal(Destinations, await links.EvaluateAllAsync<string[]>("links => links.map(l => l.getAttribute('href'))"));
        var problems = await page.EvaluateAsync<string[]>(
            $$"""
            () => {
                const problems = [];
                const ink = {{BrowserIconAssertions.Ink}};
                const links = [...document.querySelectorAll('.footer .footer-link')];
                const contains = (outer, inner) => inner.left >= outer.left - 1 && inner.right <= outer.right + 1 && inner.top >= outer.top - 1 && inner.bottom <= outer.bottom + 1;
                const boxes = links.map(link => link.getBoundingClientRect());
                links.forEach((link, i) => {
                    const box = boxes[i], name = link.getAttribute('aria-label') || link.textContent.trim();
                    if (!link.getAttribute('aria-label')) problems.push(name + ': missing accessible name');
                    if (box.width < 44 || box.height < 44) problems.push(name + ': small target');
                    if (box.left < 0 || box.right > innerWidth + 1) problems.push(name + ': clipped target');
                    const icon = link.querySelector('i, svg');
                    const painted = ink(icon);
                    if (!painted || !contains(box, painted)) problems.push(name + ': missing or clipped icon');
                    const label = link.querySelector('.footer-link-label');
                    if (label && label.getBoundingClientRect().width > 1) {
                        const range = document.createRange(); range.selectNodeContents(label);
                        for (const rect of range.getClientRects()) if (!contains(box, rect)) problems.push(name + ': clipped text');
                    } else if (link.closest('.footer-column--explore')) problems.push(name + ': hidden name');
                    if (link.closest('.footer-column--follow') && label && getComputedStyle(label).clipPath !== 'inset(50%)') problems.push(name + ': unexpected visible caption');
                    if (link.target === '_blank' && !link.relList.contains('noopener')) problems.push(name + ': unsafe external target');
                    for (let j = i + 1; j < boxes.length; j++) {
                        const other = boxes[j];
                        if (box.left < other.right - 1 && other.left < box.right - 1 && box.top < other.bottom - 1 && other.top < box.bottom - 1) problems.push(name + ': overlapping target');
                    }
                    if (i && (box.top < boxes[i - 1].top - 1 || (Math.abs(box.top - boxes[i - 1].top) < 1 && box.left < boxes[i - 1].left))) problems.push(name + ': visual order differs from DOM order');
                });
                const pages = links.slice(0, 6), platforms = links.slice(6);
                if (Math.min(...platforms.map(l => l.getBoundingClientRect().top)) < Math.max(...pages.map(l => l.getBoundingClientRect().bottom))) problems.push('groups overlap');
                const featured = links.slice(6, 9).map(l => l.getBoundingClientRect());
                const remaining = links.slice(9).map(l => l.getBoundingClientRect());
                if (featured.some(b => Math.abs(b.top - featured[0].top) > 1)) problems.push('featured platforms split across rows');
                if (Math.min(...remaining.map(b => b.top)) < Math.max(...featured.map(b => b.bottom))) problems.push('other icons share the featured row');
                if (Math.min(...featured.map(b => b.width)) <= Math.max(...remaining.map(b => b.width))) problems.push('featured platforms are not larger');
                if (!document.fonts.check('400 16px Roboto')) problems.push('Roboto missing');
                return problems;
            }
            """);
        Assert.True(problems.Length == 0, $"{path}, {width}px, {textPercent}% actual text: {string.Join("; ", problems)}");
        var current = page.Locator(".footer [aria-current=page]");
        if (path is "/ruleset" or "/history")
        {
            Assert.Equal(1, await current.CountAsync());
            Assert.Equal(path, await current.GetAttributeAsync("href"));
            var indicator = page.Locator(".footer .nav-glide.is-shown.is-current");
            await Assertions.Expect(indicator).ToBeVisibleAsync();
            Assert.NotEqual("none", await indicator.EvaluateAsync<string>("el => getComputedStyle(el).boxShadow"));
            Assert.True(await current.EvaluateAsync<bool>("""
                link => {
                    const indicator = link.parentElement.querySelector('.nav-glide');
                    const target = link.getBoundingClientRect(), actual = indicator.getBoundingClientRect();
                    return ['left', 'top', 'width', 'height'].every(key => Math.abs(actual[key] - target[key]) <= 1);
                }
                """), "The current-page indicator must cover the current link.");
        }
        else Assert.Equal(0, await current.CountAsync());
        BrowserContrast.AssertMinimum("footer", await BrowserContrast.MeasureVisibleTextAsync(page, ".footer-link-label"));
    }

    [Fact]
    public async Task Footer_PhoneLinksArePaintedAndTappableFromTheirFirstVisiblePixels()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/about");
        await SettleAsync(page);
        var issues = await page.EvaluateAsync<string[]>("""
            async () => {
                const links = [...document.querySelectorAll('.footer a:is([href="/history"], [href="/ruleset"])')];
                if (links.length !== 2) return ['Missing History or Ruleset'];
                const entry = scrollY + links[0].getBoundingClientRect().top - innerHeight;
                const issues = [];
                for (const pixels of [2, 16, 40]) {
                    scrollTo({ top: entry + pixels, behavior: 'instant' });
                    await new Promise(requestAnimationFrame);
                    for (const link of links) {
                        const box = link.getBoundingClientRect();
                        const visible = Math.min(box.bottom, innerHeight) - box.top;
                        if (Math.abs(visible - pixels) > 1) return ['Unexpected scroll position'];
                        const hit = document.elementFromPoint(box.left + box.width / 2, box.top + visible / 2);
                        let opacity = 1;
                        for (let node = link; node; node = node.parentElement) opacity *= getComputedStyle(node).opacity;
                        if (opacity !== 1 || !link.contains(hit))
                            issues.push(link.pathname + ' at ' + pixels + 'px: opacity ' + opacity + ', hit ' + hit?.tagName);
                    }
                }
                return issues;
            }
            """);
        Assert.Empty(issues);
    }

    [Theory]
    [InlineData(390, false, false)]
    [InlineData(390, true, true)]
    [InlineData(768, false, false)]
    [InlineData(1440, true, false)]
    [InlineData(1440, false, true)]
    public async Task Platforms_FeaturedRailSharesThePagesEdgesAndUtilitiesWrapTogether(int width, bool dark, bool menu)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce, IsMobile = width < 600, HasTouch = width < 600
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        var scope = ".footer";
        if (menu)
        {
            await page.Locator("header .site-menu-toggle").ClickAsync();
            await Assertions.Expect(page.Locator("#site-menu .site-menu-follow .footer-link").Last).ToBeVisibleAsync();
            scope = "#site-menu";
        }
        else await page.Locator(".footer").ScrollIntoViewIfNeededAsync();
        await SettleAsync(page);
        var problems = await page.EvaluateAsync<string[]>("""
            scope => {
                const root = document.querySelector(scope), problems = [];
                const pages = root.querySelector('.footer-column--explore, .site-menu-pages').getBoundingClientRect();
                const rail = root.querySelector('.footer-follow-links--primary');
                const edges = rail.getBoundingClientRect();
                if (Math.abs(edges.left - pages.left) > 1 || Math.abs(edges.right - pages.right) > 1)
                    problems.push(`featured rail ${Math.round(edges.left)}–${Math.round(edges.right)} vs pages ${Math.round(pages.left)}–${Math.round(pages.right)}`);
                const cells = [...rail.querySelectorAll('.footer-link')].map(l => l.getBoundingClientRect());
                if (cells.some(c => Math.abs(c.top - cells[0].top) > 1 || Math.abs(c.width - cells[0].width) > 1)) problems.push('featured cells are not one row of equal cells');
                const span = cells.at(-1).right - cells[0].left;
                if (span < edges.width - 3) problems.push(`featured cells span ${Math.round(span)} of ${Math.round(edges.width)}`);
                const marks = [...root.querySelectorAll('.footer-follow-links:not(.footer-follow-links--primary) .footer-link, .footer-utilities .footer-link')]
                    .map(l => l.getBoundingClientRect());
                if (marks.length !== 9) problems.push(`${marks.length} other platforms and utilities`);
                const rows = Object.values(Object.groupBy(marks, m => Math.round(m.top))).map(row => row.length);
                if (rows.join() !== (pages.width > 512 ? '9' : '5,4')) problems.push('unexpected icon rows ' + rows);
                if (marks.some(m => m.top < edges.bottom)) problems.push('marks are not below the featured rail');
                if (marks.some(m => m.left < pages.left - 1 || m.right > pages.right + 1)) problems.push('marks leave the column');
                return problems;
            }
            """, scope);
        Assert.True(problems.Length == 0, $"{width}px {(menu ? "menu" : "footer")}: {string.Join("; ", problems)}");
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(1440, true)]
    [InlineData(390, true)]
    public async Task Integrations_CopyThePublicEndpointAndOfferManualCopyOnDenial(int width, bool useMenu)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, IsMobile = width < 600, HasTouch = useMenu
        });
        var page = await context.NewPageAsync();
        var path = useMenu && width > 600 ? "/swagger/index.html" : "/";
        await NavigateAndSettleAsync(page, path);
        if (path == "/")
        {
            var setup = page.GetByRole(AriaRole.Link, new() { Name = "MCP server", Exact = true });
            await Assertions.Expect(setup).ToBeVisibleAsync();
            await Assertions.Expect(setup).ToHaveAttributeAsync("href", "/plugin/support#mcp");
        }
        await page.EvaluateAsync("""
            Object.defineProperty(navigator, 'clipboard', { value: {
                writeText: async value => { window.copied = value; }
            }})
            """);
        if (useMenu) await page.Locator("header .site-menu-toggle").TapAsync();
        var tools = page.Locator((useMenu ? "#site-menu" : ".footer") + " .footer-integrations");
        var copy = tools.GetByRole(AriaRole.Link, new() { Name = "Copy MCP server URL" });
        await Assertions.Expect(copy.GetByText("MCP", new() { Exact = true })).ToBeVisibleAsync();
        var check = copy.Locator(".footer-copy-check");
        await Assertions.Expect(check).ToBeHiddenAsync();
        if (useMenu) await copy.TapAsync();
        else await copy.PressAsync("Enter");
        await Assertions.Expect(tools.GetByRole(AriaRole.Status)).ToHaveTextAsync("MCP URL copied");
        Assert.Equal("https://longevityworldcup.com/mcp", await page.EvaluateAsync<string>("window.copied"));
        Assert.EndsWith(path, page.Url);
        await Assertions.Expect(check).ToBeVisibleAsync();
        var metrics = await check.EvaluateAsync<double[]>("""
            mark => {
                const link = mark.closest('a');
                const target = link.getBoundingClientRect();
                const icon = mark.getBoundingClientRect();
                // The press animation scales both rectangles, but the layout target stays full size.
                return [link.offsetWidth, link.offsetHeight,
                    icon.left + icon.width / 2 - target.left - target.width / 2,
                    icon.top + icon.height / 2 - target.top - target.height / 2];
            }
            """);
        Assert.True(metrics[0] >= 44 && metrics[1] >= 44);
        Assert.InRange(metrics[2], -1, 1);
        Assert.InRange(metrics[3], -1, 1);
        Assert.Empty(await tools.Locator("[data-lwc-hit]").AllAsync());
        await Assertions.Expect(copy.Locator("use")).ToBeHiddenAsync();
        await Assertions.Expect(copy.Locator("use")).ToBeVisibleAsync();
        await Assertions.Expect(check).ToBeHiddenAsync();
        await page.EvaluateAsync("() => { navigator.clipboard.writeText = async () => { throw new Error('denied'); }; }");
        await copy.ClickAsync();
        await page.WaitForURLAsync("**/plugin/support#mcp");
        await Assertions.Expect(page.Locator("code")).ToHaveTextAsync("https://longevityworldcup.com/mcp");
    }

    [Theory]
    [InlineData(320, 200)]
    [InlineData(160, 100)]
    public async Task WrappedFeaturedLinks_KeepTheOutsideCornersAndInsideDividers(int width, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 640 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = percent + '%'", textPercent);
        await page.Locator("header .site-menu-toggle").ClickAsync();
        await SettleAsync(page);
        foreach (var scope in new[] { ".footer", "#site-menu" })
        {
            var rail = page.Locator($"{scope} .footer-follow-links--primary");
            var cells = await rail.Locator("a").EvaluateAllAsync<string[]>("""
                links => links.map(link => {
                    const box = link.getBoundingClientRect(), style = getComputedStyle(link);
                    const top = box.top < link.parentElement.getBoundingClientRect().top + 2;
                    const corners = ['TopLeft', 'TopRight', 'BottomRight', 'BottomLeft']
                        .filter(c => parseFloat(style['border' + c + 'Radius']) > 0);
                    return [top ? 'first' : 'second', style.borderLeftWidth, style.borderTopWidth, ...corners].join(' ');
                })
                """);
            Assert.Equal(["first 0px 0px TopLeft", "first 1px 0px TopRight", "second 0px 1px BottomRight BottomLeft"], cells);
        }
    }

    [Fact]
    public async Task HoveringAnEnlargedPlatformNearTheStickyHeader_KeepsItsWholeNameVisible()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 844, Height = 390 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.EvaluateAsync("""
            () => {
                document.documentElement.style.fontSize = '200%';
                window.scrollTo({ top: document.documentElement.scrollHeight, behavior: 'instant' });
            }
            """);
        await SettleAsync(page);
        var instagram = page.Locator(".footer .footer-follow-links--primary a").First;
        var box = (await instagram.BoundingBoxAsync())!;
        await page.Mouse.MoveAsync(box.X + box.Width / 2, box.Y + box.Height / 2);
        await SettleAsync(page);
        Assert.True(await instagram.EvaluateAsync<bool>("""
            a => {
                const name = a.querySelector('.footer-link-label'), r = name.getBoundingClientRect(), link = a.getBoundingClientRect();
                return r.width > 1 && (r.bottom <= link.top || r.top >= link.bottom)
                    && [r.top + 2, r.bottom - 2].every(y => document.elementFromPoint(r.left + r.width / 2, y) === name);
            }
            """));
    }

    [Theory]
    [InlineData(257, 600)] // 272px with a 15px scrollbar
    [InlineData(305, 640)] // 320px with a 15px scrollbar
    [InlineData(640, 320)]
    public async Task EnlargedPlatformNames_ClearTheStickyBarAndViewportEdges(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await page.Locator(".footer-column--explore .footer-link").Last.FocusAsync();
        foreach (var label in await page.Locator(".footer .footer-follow-links .footer-link-label").AllAsync())
        {
            await page.Keyboard.PressAsync("Tab");
            await SettleAsync(page);
            Assert.True(await label.EvaluateAsync<bool>("""
                label => {
                    const box = label.getBoundingClientRect();
                    const rail = label.closest('.footer-follow-links--primary')?.getBoundingClientRect();
                    return box.width > 1 && box.left >= 0 && box.right <= document.documentElement.clientWidth
                        && (!rail || (box.left >= rail.left - 1 && box.right <= rail.right + 1))
                        && [box.top + 2, box.bottom - 2].every(y =>
                            document.elementFromPoint(box.left + box.width / 2, y) === label);
                }
                """), $"Obscured {await label.TextContentAsync()} at {width}×{height}");
        }

        // A pause on Telegram should leave its own name visible exactly once.
        await page.Clock.FastForwardAsync(1000);
        Assert.Equal(0, await page.Locator(".lwc-tip.is-open").CountAsync());
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".lwc-tip.is-open")).ToHaveTextAsync("RSS");
    }

    [Theory]
    [InlineData(376)]
    [InlineData(377)]
    [InlineData(378)]
    public async Task Footer_IntermediatePhoneWidthsDoNotOrphanAPlatform(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 844 } });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        var rowSizes = await page.Locator(".footer-follow-links .footer-link").EvaluateAllAsync<int[]>(
            "links => Object.values(Object.groupBy(links, l => Math.round(l.getBoundingClientRect().top))).map(row => row.length)");
        Assert.DoesNotContain(1, rowSizes);
    }

    [Theory]
    [InlineData(390, false, 100)]
    [InlineData(390, true, 100)]
    [InlineData(320, false, 200)]
    [InlineData(390, true, 200)]
    public async Task Footer_KeyboardOrderFocusAndPlatformNamesRemainVisible(int width, bool dark, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = parseFloat(getComputedStyle(document.documentElement).fontSize) * percent / 100 + 'px'", textPercent);
        await SettleAsync(page);
        var links = page.Locator(".footer .footer-link");
        await links.First.FocusAsync();
        for (var i = 0; i < Labels.Length; i++)
        {
            var link = links.Nth(i);
            await Assertions.Expect(link).ToBeFocusedAsync();
            Assert.True(await link.EvaluateAsync<bool>(
                "l => l.matches(':focus-visible') && parseFloat(getComputedStyle(l).outlineWidth) >= 2"));
            if (i >= 6 && i < 14)
            {
                var label = link.Locator(".footer-link-label");
                await Assertions.Expect(label).ToBeVisibleAsync();
                Assert.True(await label.EvaluateAsync<bool>("l => { const b=l.getBoundingClientRect(); return b.width > 1 && b.left >= 0 && b.right <= innerWidth && getComputedStyle(l).clipPath === 'none'; }"),
                    $"{Labels[i]} label was hidden or clipped at {width}px / {textPercent}% text.");
                await page.Keyboard.PressAsync("Escape");
                Assert.Equal("inset(50%)", await label.EvaluateAsync<string>("l => getComputedStyle(l).clipPath"));
                await Assertions.Expect(link).ToBeFocusedAsync();
            }
            else if (i >= 14)
                Assert.Equal(Labels[i] == "MCP" ? "Copy MCP URL" : Labels[i], await link.GetAttributeAsync("title"));
            await page.Keyboard.PressAsync("Tab");
        }
        await page.EvaluateAsync("() => document.activeElement?.blur()");
        var hoveredLink = links.Nth(7);
        var hoveredLabel = hoveredLink.Locator(".footer-link-label");
        await hoveredLink.HoverAsync();
        Assert.True(await hoveredLink.EvaluateAsync<bool>("l => l.matches(':hover') && document.activeElement === document.body"));
        Assert.True(await hoveredLabel.EvaluateAsync<bool>("l => l.getBoundingClientRect().width > 1 && getComputedStyle(l).clipPath === 'none'"));
        await page.Keyboard.PressAsync("Escape");
        Assert.Equal("inset(50%)", await hoveredLabel.EvaluateAsync<string>("l => getComputedStyle(l).clipPath"));
        Assert.True(await hoveredLink.EvaluateAsync<bool>("l => l.matches(':hover') && document.activeElement === document.body"));
        await page.Mouse.MoveAsync(0, 0);
        await hoveredLink.HoverAsync();
        Assert.Equal("none", await hoveredLabel.EvaluateAsync<string>("l => getComputedStyle(l).clipPath"));
    }

    [Fact]
    public async Task Footer_PageFeedContactAndExternalLinksKeepTheirDestinations()
    {
        await using var context = await NewContextAsync(Browser, App, new() { HasTouch = true, IsMobile = true, ViewportSize = new() { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.Locator(".footer a[href='/history']").TapAsync();
        await Assertions.Expect(page).ToHaveURLAsync(App.BaseAddress + "history");
        await page.Locator(".footer a[href='/ruleset']").TapAsync();
        await Assertions.Expect(page).ToHaveURLAsync(App.BaseAddress + "ruleset");
        await page.Locator(".footer a[href^='mailto:']").EvaluateAsync("l => l.addEventListener('click', e => { e.preventDefault(); window.footerContact = l.href; }, {once:true})");
        await page.Locator(".footer a[href^='mailto:']").TapAsync();
        Assert.Equal(Destinations[4], await page.EvaluateAsync<string>("window.footerContact"));
        await context.RouteAsync(Destinations[6], r => r.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = "<title>External navigation fixture</title>" }));
        var popup = await page.RunAndWaitForPopupAsync(() => page.Locator(".footer-follow-links .footer-link").First.TapAsync());
        await popup.WaitForDocumentLoadedAsync();
        Assert.Equal(Destinations[6], popup.Url);
        Assert.True(await popup.EvaluateAsync<bool>("window.opener === null"));
        await popup.CloseAsync();
        using var client = App.CreateClient();
        using var response = await client.GetAsync("/feeds/events.rss");
        response.EnsureSuccessStatusCode();
        Assert.Equal("application/rss+xml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("rss", System.Xml.Linq.XDocument.Parse(await response.Content.ReadAsStringAsync()).Root?.Name.LocalName);
        var nostr = page.GetByRole(AriaRole.Link, new() { Name = "Follow Longevity World Cup on Nostr", Exact = true });
        await Assertions.Expect(nostr.Locator("svg")).ToBeVisibleAsync();
        Assert.Contains("primal.net", await nostr.GetAttributeAsync("href"));
    }

    [Fact]
    public async Task Footer_NotificationShortcutDoesNotOptInAndCancelledPermissionRestoresKeyboardFocus()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 } });
        await context.RouteAsync("**/api/web-push/configuration", r => r.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = """{"publicKey":"test"}""" }));
        await context.AddInitScriptAsync("""
            window.footerPermissionRequests = 0;
            Object.defineProperty(Notification, 'permission', { get: () => 'default' });
            Notification.requestPermission = () => {
                window.footerPermissionRequests++;
                return new Promise(resolve => window.dismissFooterPermission = () => resolve('default'));
            };
            """);
        var writes = 0;
        await context.RouteAsync("**/api/web-push/subscribe", async r => { writes++; await r.AbortAsync(); });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.GetByRole(AriaRole.Link, new() { Name = "Get browser notifications on Highlights", Exact = true }).ClickAsync();
        await page.WaitForDocumentLoadedAsync();
        await SettleAsync(page);
        await Assertions.Expect(page.Locator("#eventBoardTitle")).ToBeInViewportAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("window.footerPermissionRequests"));
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(bell).ToBeVisibleAsync();
        await bell.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(bell).ToBeDisabledAsync();
        Assert.Equal(1, await page.EvaluateAsync<int>("window.footerPermissionRequests"));
        await page.EvaluateAsync("window.dismissFooterPermission()");
        await Assertions.Expect(bell).ToBeEnabledAsync();
        await Assertions.Expect(bell).ToBeFocusedAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
        await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveTextAsync("Announcement notifications were not enabled.");
        Assert.Equal(0, writes);
    }

    private static async Task SettleAsync(IPage page)
    {
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
    }
}
