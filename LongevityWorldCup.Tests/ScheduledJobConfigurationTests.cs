using LongevityWorldCup.Website.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class ScheduledJobConfigurationTests
{
    [Fact]
    public async Task RegisteredJobs_PreserveUtcSchedulesAndStartupTriggers()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddQuartz(ScheduledJobs.Configure);
        await using var provider = services.BuildServiceProvider();
        var scheduler = await provider.GetRequiredService<ISchedulerFactory>().GetScheduler();

        var after = new DateTimeOffset(2030, 1, 31, 23, 59, 59, TimeSpan.Zero);
        (string Trigger, string Job, DateTimeOffset Next)[] schedules =
        [
            ("DailyTrigger", "DailyJob", new(2030, 2, 1, 0, 0, 0, TimeSpan.Zero)),
            ("WeeklyTrigger", "WeeklyJob", new(2030, 2, 4, 0, 0, 0, TimeSpan.Zero)),
            ("MonthlyTrigger", "MonthlyJob", new(2030, 2, 1, 0, 0, 0, TimeSpan.Zero)),
            ("DiscountSignupMonthlyReportTrigger", "DiscountSignupMonthlyReportJob", new(2030, 2, 4, 8, 0, 0, TimeSpan.Zero)),
            ("YearlyTrigger", "YearlyJob", new(2031, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            ("DatabaseBackupTrigger", "DatabaseBackupJob", new(2030, 2, 1, 0, 5, 0, TimeSpan.Zero)),
            ("BitcoinDonationCheckTrigger", "BitcoinDonationCheckJob", new(2030, 2, 1, 0, 0, 0, TimeSpan.Zero)),
            ("SeasonFinalizerTrigger", "SeasonFinalizerJob", new(2030, 2, 1, 0, 0, 0, TimeSpan.Zero)),
            ("XDailyPostTrigger_0800", "XDailyPostJob", new(2030, 2, 1, 8, 0, 0, TimeSpan.Zero)),
            ("XDailyPostTrigger_1200", "XDailyPostJob", new(2030, 2, 1, 12, 0, 0, TimeSpan.Zero)),
            ("XDailyPostTrigger_1600", "XDailyPostJob", new(2030, 2, 1, 16, 0, 0, TimeSpan.Zero)),
            ("XDailyPostTrigger_2000", "XDailyPostJob", new(2030, 2, 1, 20, 0, 0, TimeSpan.Zero)),
            ("ThreadsDailyPostTrigger", "ThreadsDailyPostJob", new(2030, 2, 1, 14, 0, 0, TimeSpan.Zero)),
            ("FacebookDailyPostTrigger", "FacebookDailyPostJob", new(2030, 2, 1, 15, 2, 0, TimeSpan.Zero)),
            ("MastodonDailyPostTrigger", "MastodonDailyPostJob", new(2030, 2, 1, 15, 4, 0, TimeSpan.Zero)),
            ("NostrDailyPostTrigger", "NostrDailyPostJob", new(2030, 2, 1, 15, 6, 0, TimeSpan.Zero)),
            ("RedditDailyPostTrigger", "RedditDailyPostJob", new(2030, 2, 1, 15, 8, 0, TimeSpan.Zero)),
            ("BlueskyDailyPostTrigger", "BlueskyDailyPostJob", new(2030, 2, 1, 15, 10, 0, TimeSpan.Zero)),
            ("InstagramDailyPostTrigger", "InstagramDailyPostJob", new(2030, 2, 1, 15, 12, 0, TimeSpan.Zero)),
            ("TelegramDailyPostTrigger", "TelegramPostJob", new(2030, 2, 1, 15, 14, 0, TimeSpan.Zero)),
            ("LongevitymaxxingReminderTrigger", "LongevitymaxxingReminderJob", new(2030, 2, 1, 0, 0, 0, TimeSpan.Zero))
        ];

        foreach (var (triggerName, jobName, next) in schedules)
        {
            var trigger = Assert.IsAssignableFrom<ICronTrigger>(await scheduler.GetTrigger(new TriggerKey(triggerName)));
            Assert.Equal(TimeZoneInfo.Utc, trigger.TimeZone);
            Assert.Equal(new JobKey(jobName), trigger.JobKey);
            Assert.Equal(next, trigger.GetFireTimeAfter(after));
            Assert.NotNull(await scheduler.GetJobDetail(trigger.JobKey));
        }

        string[] startupJobs = ["DatabaseBackupJob", "BitcoinDonationCheckJob", "SeasonFinalizerJob", "LongevitymaxxingReminderJob"];
        foreach (var jobName in startupJobs)
        {
            var triggerName = jobName.Replace("Job", "Trigger_Immediate", StringComparison.Ordinal);
            var trigger = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey(triggerName)));
            Assert.Equal(new JobKey(jobName), trigger.JobKey);
            Assert.Equal(0, trigger.RepeatCount);
        }

        var media = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey("AthleteMediaAnnouncementTrigger")));
        Assert.Equal(new JobKey(nameof(AthleteMediaAnnouncementJob)), media.JobKey);
        Assert.Equal(TimeSpan.FromMinutes(15), media.RepeatInterval);
        Assert.Equal(-1, media.RepeatCount);
        var announcements = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey("CrowdAgeAnnouncementTrigger")));
        Assert.Equal(new JobKey("CrowdAgeAnnouncementJob"), announcements.JobKey);
        Assert.Equal(TimeSpan.FromMinutes(1), announcements.RepeatInterval);
        Assert.Equal(-1, announcements.RepeatCount);
        Assert.NotNull(await scheduler.GetJobDetail(announcements.JobKey));
        var mastodon = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey("MastodonCustomPostTrigger")));
        Assert.Equal(new JobKey("MastodonCustomPostJob"), mastodon.JobKey);
        Assert.Equal(TimeSpan.FromMinutes(1), mastodon.RepeatInterval);
        Assert.Equal(-1, mastodon.RepeatCount);
        Assert.NotNull(await scheduler.GetJobDetail(mastodon.JobKey));
        var nostr = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey("NostrCustomPostTrigger")));
        Assert.Equal(new JobKey("NostrCustomPostJob"), nostr.JobKey);
        Assert.Equal(TimeSpan.FromMinutes(1), nostr.RepeatInterval);
        Assert.Equal(-1, nostr.RepeatCount);
        Assert.NotNull(await scheduler.GetJobDetail(nostr.JobKey));
        var reddit = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey("RedditIftttDispatchTrigger")));
        Assert.Equal(new JobKey("RedditIftttDispatchJob"), reddit.JobKey);
        Assert.Equal(TimeSpan.FromMinutes(1), reddit.RepeatInterval);
        Assert.Equal(-1, reddit.RepeatCount);
        Assert.NotNull(await scheduler.GetJobDetail(reddit.JobKey));
        var bluesky = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey("BlueskyCustomPostTrigger")));
        Assert.Equal(new JobKey("BlueskyCustomPostJob"), bluesky.JobKey);
        Assert.Equal(TimeSpan.FromMinutes(1), bluesky.RepeatInterval);
        Assert.Equal(-1, bluesky.RepeatCount);
        Assert.NotNull(await scheduler.GetJobDetail(bluesky.JobKey));
        var push = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey("WebPushPostTrigger")));
        Assert.Equal(new JobKey("WebPushPostJob"), push.JobKey);
        Assert.Equal(TimeSpan.FromMinutes(1), push.RepeatInterval);
        Assert.Equal(-1, push.RepeatCount);
        Assert.NotNull(await scheduler.GetJobDetail(push.JobKey));
        var instagram = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey("InstagramCustomPostTrigger")));
        Assert.Equal(new JobKey("InstagramCustomPostJob"), instagram.JobKey);
        Assert.Equal(TimeSpan.FromMinutes(1), instagram.RepeatInterval);
        Assert.Equal(-1, instagram.RepeatCount);
        Assert.NotNull(await scheduler.GetJobDetail(instagram.JobKey));
        var telegram = Assert.IsAssignableFrom<ISimpleTrigger>(await scheduler.GetTrigger(new TriggerKey("TelegramCustomPostTrigger")));
        Assert.Equal(new JobKey("TelegramPostJob"), telegram.JobKey);
        Assert.Equal(TimeSpan.FromMinutes(1), telegram.RepeatInterval);
        Assert.Equal(-1, telegram.RepeatCount);
        Assert.True(telegram.JobDataMap.GetBoolean(TelegramPostJob.CustomOnlyKey));
    }

    [Fact]
    public void QuartzJobs_DisallowConcurrentExecution()
    {
        var jobTypes = typeof(DailyJob).Assembly
            .GetTypes()
            .Where(type => typeof(IJob).IsAssignableFrom(type) && type is { IsAbstract: false, IsInterface: false })
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(jobTypes);
        foreach (var jobType in jobTypes)
        {
            Assert.True(
                Attribute.IsDefined(jobType, typeof(DisallowConcurrentExecutionAttribute)),
                $"{jobType.FullName} should prevent overlapping Quartz executions.");
        }
    }
}
