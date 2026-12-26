using Xunit;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeServiceTests
{
    [Fact]
    public async Task DiscussionSearch_FindsEarlierRepliesAndPersonalThreadsWithoutAcknowledgingThem()
    {
        using var fixture = TestChallengeFixture.Create();
        var owner = await fixture.ConfirmParticipantAsync("search-owner@example.com", "Jane Walker");
        var actor = await fixture.ConfirmParticipantAsync("search-actor@example.com", "José Runner");
        var ownerId = fixture.Service.GetParticipantState(owner).Participant.Id;
        var actorId = fixture.Service.GetParticipantState(actor).Participant.Id;
        SeedDiscussionFeed(fixture, ownerId);
        var first = Guid.NewGuid().ToString("N");
        fixture.Db.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                INSERT INTO LongevitymaxxingDiscussionReplies (Id, PostParticipantId, PostChallengeDay, AuthorParticipantId, Body, CreatedAtUtc)
                VALUES (@first, @owner, 1, @actor, 'Try a morning swim.', '2026-06-21T08:00:00Z');
                INSERT INTO LongevitymaxxingDiscussionNotifications
                    (Id, RecipientParticipantId, ActorParticipantId, PostParticipantId, PostChallengeDay, Kind, SourceReplyId, CreatedAtUtc)
                VALUES (lower(hex(randomblob(16))), @owner, @actor, @owner, 1, 'reply', @first, '2026-06-21T08:00:00Z');
                INSERT INTO LongevitymaxxingDiscussionReplies (Id, PostParticipantId, PostChallengeDay, AuthorParticipantId, Body, CreatedAtUtc)
                SELECT lower(hex(randomblob(16))), @owner, 1, @actor, 'Another walk.', '2026-06-21T09:00:00Z'
                FROM LongevitymaxxingCheckIns LIMIT 4;
                """;
            command.Parameters.AddWithValue("@first", first);
            command.Parameters.AddWithValue("@owner", ownerId);
            command.Parameters.AddWithValue("@actor", actorId);
            command.ExecuteNonQuery();
        });

        var reply = Assert.Single(fixture.Service.SearchDiscussion(new(null, "@jose SWIM")).Results);
        Assert.Equal(first, reply.ReplyId);
        Assert.False(reply.IsUnread);
        Assert.Equal("José Runner", reply.ReplyAuthor);
        Assert.Equal(1, Assert.Single(fixture.Service.SearchDiscussion(new(actor, "Jane", "mine")).Results).Thread.ChallengeDay);
        Assert.Empty(fixture.Service.SearchDiscussion(new(actor, "", "unread")).Results);
        Assert.Equal(first, Assert.Single(fixture.Service.SearchDiscussion(new(owner, "", "unread")).Results).ReplyId);
        Assert.True(Assert.Single(fixture.Service.SearchDiscussion(new(owner, "swim", "unread")).Results).IsUnread);
        Assert.Throws<UnauthorizedAccessException>(() => fixture.Service.SearchDiscussion(new(null, "", "mine")));
        Assert.Throws<UnauthorizedAccessException>(() => fixture.Service.SearchDiscussion(new("bad-token", "", "unread")));
    }

    [Fact]
    public async Task DiscussionSearch_PagesPastTheFeedAndRespectsVisibilityAndWithdrawnStories()
    {
        using var fixture = TestChallengeFixture.Create();
        var token = await fixture.ConfirmParticipantAsync("search-feed@example.com", "Feed Tester");
        SeedDiscussionFeed(fixture, fixture.Service.GetParticipantState(token).Participant.Id);
        fixture.Db.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                UPDATE LongevitymaxxingCheckIns SET CheckedInAtUtc = '2026-06-01T12:00:00Z', Note = 'Older private check-in' WHERE ChallengeDay = 1;
                INSERT INTO LongevitymaxxingAdviceRequests
                    (Id, ParticipantId, ChallengeDay, Status, TriggerRawScore, CharacterLimit, CreatedAtUtc, Story, PublishedAtUtc, UpdatedAtUtc)
                SELECT lower(hex(randomblob(16))), ParticipantId, ChallengeDay,
                       CASE ChallengeDay WHEN 2 THEN 'withdrawn' ELSE 'published' END,
                       4, 240, UpdatedAtUtc, 'How can I restart?', UpdatedAtUtc, UpdatedAtUtc
                FROM LongevitymaxxingCheckIns WHERE ChallengeDay IN (2, 3);
                """;
            command.ExecuteNonQuery();
        });
        Assert.Empty(fixture.Service.SearchDiscussion(new(null, "private")).Results);
        Assert.Single(fixture.Service.SearchDiscussion(new(token, "private")).Results);
        Assert.Equal(3, Assert.Single(fixture.Service.SearchDiscussion(new(null, "restart")).Results).Thread.ChallengeDay);
        Assert.True(Assert.Single(fixture.Service.SearchDiscussion(new(null, "", "advice")).Results).NeedsAdvice);
        var page = fixture.Service.SearchDiscussion(new(null, "feed discussion", Offset: 120));
        Assert.Equal(124, page.Total);
        Assert.Equal(4, page.Results.Count);
        Assert.Throws<InvalidOperationException>(() => fixture.Service.SearchDiscussion(new(null, "", Offset: -1)));
    }
}
