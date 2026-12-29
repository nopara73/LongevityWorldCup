using Microsoft.Playwright;
using System.Text.Json;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    [Fact]
    public async Task PageSystem_LongRankScoreAndStreakStayInsideTheirOwnTiles()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenDiscussionWorkspaceAsync(context);
        var values = page.Locator(".lmx-ops-tile strong");
        await Assertions.Expect(values).ToHaveCountAsync(3);
        await values.EvaluateAllAsync<object?>("tiles => tiles.forEach((tile, i) => tile.textContent = ['#1234', '154', '1234'][i])");
        foreach (var (width, textPercent) in new[] { (320, 100), (320, 200), (390, 200), (768, 200), (1440, 200) })
        {
            await page.SetViewportSizeAsync(width, 900);
            await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            var problems = await page.Locator(".lmx-ops-strip").EvaluateAsync<string[]>("""
                strip => {
                    const problems = [];
                    for (const tile of strip.children) {
                        const box = tile.getBoundingClientRect();
                        for (const label of tile.children) {
                            const range = document.createRange();
                            range.selectNodeContents(label);
                            for (const rect of range.getClientRects())
                                if (rect.left < box.left - 1 || rect.right > box.right + 1 || rect.top < box.top - 1 || rect.bottom > box.bottom + 1)
                                    problems.push(label.textContent + ': outside stat tile');
                        }
                    }
                    return problems;
                }
                """);
            Assert.True(problems.Length == 0, $"{width}px / {textPercent}%: {string.Join("; ", problems)}");
        }
    }

    [Theory]
    [InlineData(320, ColorScheme.Light)]
    [InlineData(390, ColorScheme.Dark)]
    [InlineData(844, ColorScheme.Light)]
    public async Task PageSystem_EnlargedParticipantTabsKeepIconsWordsAndKeyboardSelection(int width, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ColorScheme = theme,
            ReducedMotion = ReducedMotion.Reduce, HasTouch = width < 600
        });
        var page = await OpenDiscussionWorkspaceAsync(context, DiscussionWorkspaceState());
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var problems = await page.Locator("#lmxParticipantTabs").EvaluateAsync<string[]>("""
            tabs => {
                const problems = [];
                for (const tab of tabs.querySelectorAll('[role="tab"]')) {
                    const box = tab.getBoundingClientRect(), icon = tab.querySelector('i').getBoundingClientRect();
                    if (icon.width < 1 || icon.height < 1) problems.push(tab.id + ': missing icon');
                    if (box.height < 44 || box.width < 44) problems.push(tab.id + ': small target');
                    const walker = document.createTreeWalker(tab, NodeFilter.SHOW_TEXT);
                    let node;
                    while (node = walker.nextNode()) {
                        for (const word of node.textContent.matchAll(/\S+/g)) {
                            const range = document.createRange();
                            range.setStart(node, word.index);
                            range.setEnd(node, word.index + word[0].length);
                            const rects = [...range.getClientRects()];
                            if (rects.length !== 1) problems.push(word[0] + ': broken word');
                            if (rects.some(r => r.left < box.left - 1 || r.right > box.right + 1 || r.top < box.top - 1 || r.bottom > box.bottom + 1))
                                problems.push(word[0] + ': outside target');
                        }
                    }
                    if (icon.left < box.left - 1 || icon.right > box.right + 1) problems.push(tab.id + ': icon outside target');
                }
                if (document.documentElement.scrollWidth > innerWidth) problems.push('page overflows');
                return problems;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px / {theme}: {string.Join("; ", problems)}");
        await page.Locator("#lmxCheckinTab").FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(page.Locator("#lmxProfileTab")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#lmxProfileTab")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(page.Locator("#lmxCheckinPanel")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#lmxEditForm")).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(page.Locator("#lmxHomeTab")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#lmxHomePanel")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#lmxEditForm")).ToBeHiddenAsync();
        await page.Keyboard.PressAsync("Home");
        await Assertions.Expect(page.Locator("#lmxCheckinTab")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#lmxCheckinPanel")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task PageSystem_ParticipantTabNavigationPreservesTheFormAndDiscussion()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenDiscussionWorkspaceAsync(context);
        var home = page.Locator("#lmxHomeTab");
        await home.ClickAsync();
        await using var items = await page.EvaluateHandleAsync("""
            () => Array.from(document.querySelectorAll('#lmxCheckinList .lmx-plant, #lmxCheckinList input, #lmxNotes > article, #lmxNotes button'))
            """);
        await page.Keyboard.PressAsync("Home");
        await Assertions.Expect(page.Locator("#lmxCheckinTab")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(page.Locator("#lmxProfileTab")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("End");
        await Assertions.Expect(home).ToBeFocusedAsync();
        Assert.True(await items.EvaluateAsync<bool>("nodes => nodes.length > 0 && nodes.every(n => n.isConnected)"));
    }

    [Fact]
    public async Task PageSystem_ParticipantTabNavigationLeavesBrowserShortcutsAlone()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await OpenDiscussionWorkspaceAsync(context);
        var checkin = page.Locator("#lmxCheckinTab");
        await checkin.PressAsync("Control+End");
        await Assertions.Expect(checkin).ToBeFocusedAsync();
        await Assertions.Expect(checkin).ToHaveAttributeAsync("aria-selected", "true");
    }

    [Theory]
    [InlineData(1440, ColorScheme.Light)]
    [InlineData(1024, ColorScheme.Dark)]
    [InlineData(390, ColorScheme.Dark)]
    [InlineData(320, ColorScheme.Light)]
    public async Task PageSystem_DiscussionReadsAsSeparateConversationsUnderAHeaderBand(int width, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ColorScheme = theme,
            IsMobile = width < 600, HasTouch = width < 600
        });
        var page = await OpenDiscussionPolishAsync(context);
        await Assertions.Expect(page.Locator("#lmxBoardSection")).ToBeVisibleAsync();
        await WaitForFiniteAnimationsAsync(page);

        var feed = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const style = e => getComputedStyle(e);
                const rect = e => e.getBoundingClientRect();
                const panel = document.getElementById('lmxNotesPanel');
                const notes = [...document.querySelectorAll('#lmxNotes > article')];
                const bands = [document.querySelector('.lmx-board-header'), document.querySelector('.lmx-notes-header')];
                const titles = [document.getElementById('lmxBoardTitle'), document.getElementById('lmxNotesTitle')];
                const accent = (() => { const probe = document.createElement('div'); probe.style.background = 'var(--lmx-surface-accent)'; panel.append(probe); const value = style(probe).backgroundColor; probe.remove(); return value; })();
                const plain = notes.find(n => !n.classList.contains('lmx-announcement'));
                const body = plain.querySelector(':scope > p');
                const quick = plain.querySelector('[data-discussion-quick-reply]');
                return {
                    accent,
                    bandBackgrounds: bands.map(b => style(b).backgroundColor),
                    bandEdges: bands.map(b => [rect(b).left - rect(b.parentElement).left, rect(b.parentElement).right - rect(b).right]).flat(),
                    titleStyles: titles.map(t => [style(t).textTransform, style(t).fontSize, style(t).color].join('|')),
                    noteRadii: notes.map(n => parseFloat(style(n).borderTopLeftRadius)),
                    noteEdges: notes.map(n => [rect(n).left - rect(panel).left, rect(panel).right - rect(n).right]),
                    noteWidths: notes.map(n => rect(n).width),
                    gaps: notes.slice(1).map((n, i) => rect(n).top - rect(notes[i]).bottom),
                    quickOffset: quick ? rect(quick).left - rect(body).left : 0,
                    overflow: document.documentElement.scrollWidth - innerWidth
                };
            }
            """);
        var scenario = $"{width}px {theme}";
        var accent = feed.GetProperty("accent").GetString();
        Assert.All(feed.GetProperty("bandBackgrounds").EnumerateArray(), bg => Assert.Equal(accent, bg.GetString()));
        Assert.All(feed.GetProperty("bandEdges").EnumerateArray(), edge => Assert.InRange(edge.GetDouble(), -1, 1.5));
        var titles = feed.GetProperty("titleStyles").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Equal(titles[0], titles[1]);
        Assert.StartsWith("uppercase|", titles[0]);
        // Phones keep every sheet edge to edge; wider screens centre them in one reading column.
        var phone = width <= 600;
        Assert.All(feed.GetProperty("noteRadii").EnumerateArray(), radius => Assert.Equal(phone, radius.GetDouble() == 0));
        Assert.All(feed.GetProperty("noteEdges").EnumerateArray(), edges =>
        {
            Assert.InRange(edges[0].GetDouble() - edges[1].GetDouble(), -1.5, 1.5);
            if (phone) Assert.InRange(edges[0].GetDouble(), -1, 1.5);
        });
        Assert.All(feed.GetProperty("noteWidths").EnumerateArray(), noteWidth => Assert.InRange(noteWidth.GetDouble(), 1, 737));
        Assert.All(feed.GetProperty("gaps").EnumerateArray(), gap => Assert.InRange(gap.GetDouble(), 7.5, 24));
        Assert.True(Math.Abs(feed.GetProperty("quickOffset").GetDouble()) <= 1, $"{scenario}: the reply prompt does not line up with the post text.");
        Assert.True(feed.GetProperty("overflow").GetDouble() <= 0, $"{scenario}: the page scrolls sideways.");
    }
}
