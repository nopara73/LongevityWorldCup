using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class BadgeFamilyBrowserTests
{
    [Fact]
    public async Task ProfileShelf_OnPhoneTheLabelExplainsTheBadgeAndTheMedalOpensItsLeague()
    {
        var badges = new JsonArray(
            new JsonObject { ["BadgeLabel"] = "Age reduction", ["LeagueCategory"] = "Division", ["LeagueValue"] = "Open", ["Place"] = 1 });
        await using var context = await NewBadgeContextAsync(390, 844, dark: false, badges);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, $"/athlete/{Slug}");
        var shelf = page.Locator("#modalBadgeStrip");
        await shelf.Locator(".modal-badge-toggle").TapAsync();
        await Assertions.Expect(shelf.Locator(".modal-badge-explainer")).ToContainTextAsync("Open League");
        await shelf.Locator("a.badge-class").TapAsync();
        await Assertions.Expect(page.Locator("#leaderboardLeagueTitle")).ToHaveTextAsync("Open League");
    }

    [Fact]
    public async Task ShortShelf_CentersThreeMedalsTogetherAboveTheStoryOnPhone()
    {
        var badges = new JsonArray(
            new JsonObject { ["BadgeLabel"] = "≥2 submissions" },
            new JsonObject { ["BadgeLabel"] = "Best domain – vitamin D", ["Place"] = 1 },
            new JsonObject { ["BadgeLabel"] = "Age reduction", ["LeagueCategory"] = "Generation", ["LeagueValue"] = "Baby Boomers", ["Place"] = 3 });
        await using var context = await NewBadgeContextAsync(390, 844, dark: false, badges);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, $"/athlete/{Slug}");
        var shelf = page.Locator("#modalBadgeStrip");
        var buttons = shelf.Locator(".modal-badge-toggle");
        await Assertions.Expect(buttons).ToHaveCountAsync(3);
        await buttons.Nth(1).TapAsync();
        Assert.True(await shelf.EvaluateAsync<bool>("""
            shelf => {
                const items = [...shelf.querySelectorAll('.modal-badge-item')];
                const first = items[0].getBoundingClientRect(), last = items.at(-1).getBoundingClientRect();
                const bounds = shelf.getBoundingClientRect();
                return items.every(item => item.offsetTop === items[0].offsetTop)
                    && Math.abs((first.left + last.right - bounds.left - bounds.right) / 2) < 1
                    && shelf.lastElementChild.matches('.modal-badge-explainer');
            }
            """), "The three medals fit on one centered line, with the selected story below all three.");
    }

    [Fact]
    public async Task SelectingBadges_InsertsEachCompleteStoryOnceAndKeepsItsButtons()
    {
        await using var context = await NewBadgeContextAsync(390, 844, dark: true);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, $"/athlete/{Slug}");
        var shelf = page.Locator("#modalBadgeStrip");
        var buttons = shelf.Locator(".modal-badge-toggle");
        await Assertions.Expect(buttons).ToHaveCountAsync(7);
        var failure = await shelf.EvaluateAsync<string?>("""
            async shelf => {
                const buttons = [...shelf.querySelectorAll('.modal-badge-toggle')];
                const inserted = [];
                const observer = new MutationObserver(records => {
                    for (const record of records) {
                        for (const node of record.addedNodes) {
                            if (node.matches?.('.modal-badge-explainer')) inserted.push(node);
                        }
                    }
                });
                observer.observe(shelf, { childList: true });
                try {
                    for (const index of [0, 2]) {
                        const button = buttons[index];
                        button.focus();
                        button.click();
                        const story = document.getElementById(button.getAttribute('aria-controls'));
                        const source = button.closest('.modal-badge-item').querySelector('.badge-class');
                        const medal = story?.querySelector('.badge-explainer-medal');
                        if (!medal) return 'The story opened without the selected medal.';
                        if (medal.getAttribute('aria-hidden') !== 'true'
                            || medal.querySelector('i')?.className !== source.querySelector('i')?.className
                            || medal.dataset.badgeRarity !== source.dataset.badgeRarity
                            || ![...source.classList].filter(c => c.startsWith('badge-family-')).every(c => medal.classList.contains(c)))
                            return 'The story medal differs from the selected badge or is announced twice.';
                        // Allow the initial ResizeObserver delivery and its scheduled layout work.
                        for (let i = 0; i < 4; i++) await new Promise(requestAnimationFrame);
                        if (inserted.length !== 1 || inserted.pop() !== story) return 'The story was reinserted.';
                        if (document.activeElement !== button) return 'The selected button lost focus.';
                    }
                    const current = shelf.querySelectorAll('.modal-badge-toggle');
                    return current.length === buttons.length && buttons.every((button, i) => button === current[i])
                        ? null : 'The original badge buttons changed.';
                } finally {
                    observer.disconnect();
                }
            }
            """);
        Assert.Null(failure);
    }
}
