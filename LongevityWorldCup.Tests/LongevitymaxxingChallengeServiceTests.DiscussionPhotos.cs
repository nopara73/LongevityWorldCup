using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net.Http.Json;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeServiceTests
{
    [Fact]
    public async Task ReplyMedia_UsesElapsedTimeFromConfirmationAndTheOriginalThreadOwner()
    {
        using var fixture = TestChallengeFixture.Create();
        var service = fixture.Service;
        var author = await fixture.ConfirmParticipantAsync("host@example.com", "Host");
        var confirmed = DateTimeOffset.Parse("2026-06-19T21:00:00Z");
        var access = await fixture.ConfirmParticipantAsync("guest@example.com", "Guest", nowUtc: confirmed.AddMinutes(-1));
        var unlock = confirmed.AddHours(24);
        var now = unlock.AddSeconds(-1);
        var host = service.SubmitCheckIn(new(author, 12, 2, 2, 2, 2, "Walking."), now).Participant.Id;
        using var photo = CreateNotePhotoStream();
        var own = await service.SubmitCheckInAsync(new(access, 12, 2, 2, 2, 2, "https://example.org/walk"),
            [CreatePngFormFile(photo)], now);
        Assert.Equal(1, own.ReplyMediaWaitSeconds);
        var reply = new LongevitymaxxingDiscussionReplyRequest(access, host, 12, "I walked 3.5 km!", Guid.NewGuid().ToString("N"));
        service.SubmitDiscussionReply(reply with { PostParticipantId = own.Participant.Id, Body = "www.example.org" }, now);
        reply = reply with { ReplyId = Guid.NewGuid().ToString("N") };
        service.SubmitDiscussionReply(reply, now);
        var nested = reply with { ReplyToId = reply.ReplyId, ReplyId = Guid.NewGuid().ToString("N") };
        foreach (var link in new[] { "HTTP://example.org", "(WWW.example.org)", "[walk](//example.org)",
                     "Try youtu.be/abcdefghijk!", "https://localhost", "例子.测试", "192.0.2.1/walk" })
            Assert.Contains("24 hours", Assert.Throws<InvalidOperationException>(() =>
                service.SubmitDiscussionReply(nested with { Body = link }, now)).Message);
        Assert.Throws<InvalidOperationException>(() => service.EditDiscussionReply(new(access, reply.ReplyId, "example.org"), now));
        using var upload = CreateNotePhotoStream();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SubmitDiscussionReplyWithPhotosAsync(
            nested, [CreatePngFormFile(upload)], now));
        Assert.Single(Directory.GetFiles(PhotoDirectory(fixture)));
        var allowed = await service.SubmitDiscussionReplyWithPhotosAsync(nested with { Body = "https://example.org" },
            [CreatePngFormFile(upload)], unlock);
        Assert.Equal(0, allowed.ReplyMediaWaitSeconds);
        Assert.Equal("example.org", service.EditDiscussionReply(new(access, reply.ReplyId, "example.org"), unlock).Body);
    }

    [Fact]
    public async Task ReplyMedia_WelcomeApiChecksJsonAndMultipartIncludingEdits()
    {
        using var fixture = TestChallengeFixture.Create();
        var host = await fixture.ConfirmParticipantAsync("host@example.com", "Host");
        var access = await fixture.ConfirmParticipantAsync("guest@example.com", "Guest", nowUtc: DateTimeOffset.UtcNow.AddHours(-1));
        var state = fixture.Service.GetParticipantState(access);
        var owner = fixture.Service.GetParticipantState(host).Participant.Id;
        var welcome = state.SystemDiscussionPosts.Single(post => post.ParticipantId == owner);
        await using var factory = new TestWebApplicationFactory(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton(fixture.Service)));
        using var client = factory.CreateClient();
        const string path = "/api/longevitymaxxing/discussion/replies";
        var replyId = Guid.NewGuid().ToString("N");
        // An unrelated postParticipantId must not confer ownership of a system post.
        var reply = new LongevitymaxxingDiscussionReplyRequest(access, state.Participant.Id, 0, "Welcome!", replyId, welcome.Id);
        using var link = await client.PostAsJsonAsync(path, reply with { Body = "https://example.org" });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, link.StatusCode);
        using var text = await client.PostAsJsonAsync(path, reply);
        text.EnsureSuccessStatusCode();
        using var edit = await client.PostAsJsonAsync(path + "/edit", new { accessToken = access, replyId, body = "www.example.org" });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, edit.StatusCode);
        using var image = CreateNotePhotoStream();
        foreach (var editing in new[] { false, true })
        {
            using var form = new MultipartFormDataContent {
                { new StringContent(access), "accessToken" }, { new StringContent(welcome.Id), "systemPostId" },
                { new StringContent(state.Participant.Id), "postParticipantId" },
                { new StringContent(editing ? replyId : Guid.NewGuid().ToString("N")), "replyId" },
                { new StringContent(Guid.NewGuid().ToString()), "photoIds" },
                { new ByteArrayContent(image.ToArray()), "photos", "walk.png" }
            };
            using var response = await client.PostAsync(editing ? path + "/edit" : path, form);
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("24 hours", await response.Content.ReadAsStringAsync());
        }
        var saved = Assert.Single(fixture.Service.GetDiscussionThread(null, 0, welcome.Id).SystemPost!.Replies);
        Assert.Equal(reply.Body, saved.Body);
        Assert.Empty(saved.Images);
    }

    [Fact]
    public async Task DiscussionPhotos_MultilineCaptionsMatchTextOnlyEditsAndLimits()
    {
        using var fixture = TestChallengeFixture.Create();
        var access = await fixture.ConfirmParticipantAsync("captions@example.com", "Photo Author");
        var now = DateTimeOffset.Parse("2026-06-20T08:00:00Z");
        const string original = "After lunch.\nOut walking.";
        var state = fixture.Service.SubmitCheckIn(new(access, 12, 2, 2, 2, 2, original), now);
        var replyId = Guid.NewGuid().ToString("N");
        fixture.Service.SubmitDiscussionReply(new(access, state.Participant.Id, 12, original, replyId), now);

        var formOriginal = original.Replace("\n", "\r\n");
        using var walk = CreateNotePhotoStream();
        var updated = await fixture.Service.EditDiscussionPostWithPhotosAsync(
            new(access, 12, formOriginal, "After lunch.\r\nWalked home."),
            [CreatePngFormFile(walk)], [Guid.NewGuid().ToString()], now);
        Assert.Equal("After lunch.\nWalked home.", updated.UpdatedDiscussionThread!.Note);

        var caption = "Walk.\n" + new string('x', 140);
        using var lunch = CreateNotePhotoStream();
        var reply = await fixture.Service.EditDiscussionReplyWithPhotosAsync(
            new(access, replyId, caption.Replace("\n", "\r\n"), OriginalBody: formOriginal),
            [CreatePngFormFile(lunch)], [Guid.NewGuid().ToString()], now);
        Assert.Equal(caption, reply.Body);
        Assert.Single(reply.Images);
        Assert.Throws<LongevitymaxxingDiscussionReplyChangedException>(() =>
            fixture.Service.EditDiscussionReply(new(access, replyId, "A stale edit.", OriginalBody: original), now));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscussionPhotos_AppearAcrossViewsAndSurviveRetriesAndTextEdits(bool welcome)
    {
        using var fixture = TestChallengeFixture.Create();
        var author = await fixture.ConfirmParticipantAsync("photo-author@example.com", "Photo Author");
        var replier = await fixture.ConfirmParticipantAsync("photo-replier@example.com", "Photo Replier");
        var now = DateTimeOffset.Parse("2026-06-20T08:00:00Z");
        var state = fixture.Service.SubmitCheckIn(new(author, 12, 2, 2, 2, 2, "Opening post."), now);
        var participant = state.Participant.Id;
        var post = welcome ? state.Public.SystemDiscussionPosts.Single(item => item.ParticipantId == participant).Id : null;
        var request = new LongevitymaxxingDiscussionReplyRequest(replier, participant, 12, "", Guid.NewGuid().ToString("N"), post);
        using var first = CreatePngStream(1800, 900);
        using var second = CreateNotePhotoStream(16);
        await fixture.Service.SubmitDiscussionReplyWithPhotosAsync(request, [CreatePngFormFile(first), CreatePngFormFile(second)], now);
        var thread = fixture.Service.GetDiscussionThread(participant, 12, post);
        var reply = Assert.Single(thread.Note?.Replies ?? thread.SystemPost!.Replies);
        Assert.Empty(reply.Body);
        Assert.Equal(2, reply.Images.Count);
        Assert.Equal(1600, reply.Images[0].Width);
        Assert.Equal(800, reply.Images[0].Height);
        Assert.All(reply.Images, image => Assert.Contains(".webp?v=", image.Url));
        var urls = reply.Images.Select(image => image.Url).ToArray();

        var restarted = new LongevitymaxxingChallengeService(fixture.Db, fixture.Config, fixture.Http, fixture.Environment, fixture.Email,
            NullLogger<LongevitymaxxingChallengeService>.Instance, fixture.Athletes, fixture.Statistics);
        using var retryFirst = CreatePngStream(1800, 900);
        using var retrySecond = CreateNotePhotoStream(16);
        await restarted.SubmitDiscussionReplyWithPhotosAsync(request, [CreatePngFormFile(retryFirst), CreatePngFormFile(retrySecond)], now.AddMinutes(1));
        Assert.Equal(2, Directory.GetFiles(PhotoDirectory(fixture)).Length);
        Assert.Equal(1, CountContextNotifications(fixture, request.ReplyId));
        var paged = Assert.Single(restarted.GetDiscussionReplyPage(new(null, participant, 12, null, null, post)).Replies);
        Assert.Equal(urls, paged.Images.Select(image => image.Url));
        var edited = restarted.EditDiscussionReply(new(replier, request.ReplyId, "Added a caption."), now.AddMinutes(2));
        Assert.Equal(urls, edited.Images.Select(image => image.Url));
        Assert.Empty(restarted.EditDiscussionReply(new(replier, request.ReplyId, ""), now.AddMinutes(3)).Body);
        Assert.Equal("Opening post.", Assert.Single(restarted.GetParticipantState(author, now).Notes).Note);
        Assert.Throws<UnauthorizedAccessException>(() => restarted.DeleteDiscussionReply(new(author, request.ReplyId), now));
        Assert.Equal(2, Directory.GetFiles(PhotoDirectory(fixture)).Length);
        var firstName = Path.GetFileName(new Uri($"https://example.test{urls[0]}").AbsolutePath);
        var editedPhotos = restarted.EditDiscussionReply(new(replier, request.ReplyId, "", [firstName]), now);
        Assert.Equal(urls[1], Assert.Single(editedPhotos.Images).Url);
        Assert.False(File.Exists(Path.Combine(PhotoDirectory(fixture), firstName)));
        var lastName = Path.GetFileName(new Uri($"https://example.test{urls[1]}").AbsolutePath);
        Assert.Throws<InvalidOperationException>(() => restarted.EditDiscussionReply(new(replier, request.ReplyId, "", [lastName]), now));
        Assert.Single(Directory.GetFiles(PhotoDirectory(fixture)));
        restarted.DeleteDiscussionReply(new(replier, request.ReplyId), now);
        Assert.Empty(Directory.GetFiles(PhotoDirectory(fixture)));
    }

    [Fact]
    public async Task SavedPhotos_ReplaceAtCapacityAndReplayWithoutDeletingAnotherPhoto()
    {
        using var fixture = TestChallengeFixture.Create();
        var token = await fixture.ConfirmParticipantAsync("photos@example.com", "Photo Author");
        var now = DateTimeOffset.Parse("2026-06-20T08:00:00Z");
        var request = new LongevitymaxxingCheckInRequest(token, 12, 1, 2, 2, 2, "Saved remarks.");
        using var png = CreateNotePhotoStream();
        var state = await fixture.Service.SubmitCheckInAsync(request, Enumerable.Range(0, 4).Select(_ => CreatePngFormFile(png)).ToList(), now);
        var photos = Assert.Single(state.Notes).Images;
        var remove = Path.GetFileName(new Uri($"https://example.test{photos[1].Url}").AbsolutePath);
        var edit = request with { SubmissionId = Guid.NewGuid().ToString(), RemovedPhotoNames = [remove] };
        using var replacement = CreateNotePhotoStream(16);
        var saved = await fixture.Service.SubmitCheckInAsync(edit, [CreatePngFormFile(replacement)], now);
        var images = Assert.Single(saved.Notes).Images;
        Assert.Equal(4, images.Count);
        Assert.Equal(photos.Where((_, i) => i != 1), images.Take(3));
        Assert.False(File.Exists(Path.Combine(PhotoDirectory(fixture), remove)));
        Assert.Equal(images, saved.EligibleDays.Single(day => day.ChallengeDay == 12).Existing!.Images);
        using var retry = CreateNotePhotoStream(16);
        var replay = await fixture.Service.SubmitCheckInAsync(edit, [CreatePngFormFile(retry)], now);
        Assert.Equal(images, Assert.Single(replay.Notes).Images);
        using var changed = CreateNotePhotoStream(16);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.SubmitCheckInAsync(
            edit with { RemovedPhotoNames = [] }, [CreatePngFormFile(changed)], now));
        Assert.Equal(4, Directory.GetFiles(PhotoDirectory(fixture)).Length);
    }

    [Fact]
    public async Task SavedPhotos_EditAClosedPostPreservesScoresRepliesAndOtherParticipantsFiles()
    {
        using var fixture = TestChallengeFixture.Create();
        var author = await fixture.ConfirmParticipantAsync("author@example.com", "Photo Author");
        var other = await fixture.ConfirmParticipantAsync("other@example.com", "Other Author");
        var now = DateTimeOffset.Parse("2026-06-20T08:00:00Z");
        using var first = CreateNotePhotoStream();
        var state = await fixture.Service.SubmitCheckInAsync(new(author, 12, 1, 2, 0, 2, "Original."), [CreatePngFormFile(first)], now);
        var owner = state.Participant.Id;
        var photo = Assert.Single(Assert.Single(state.Notes).Images);
        var file = Path.GetFileName(new Uri($"https://example.test{photo.Url}").AbsolutePath);
        fixture.Service.SubmitCheckIn(new(other, 12, 2, 2, 2, 2, "My post."), now);
        fixture.Service.SubmitDiscussionReply(new(other, owner, 12, "Keep this reply.", Guid.NewGuid().ToString("N")), now);
        var later = now.AddDays(6);
        Assert.DoesNotContain(fixture.Service.GetParticipantState(author, later).EligibleDays, day => day.ChallengeDay == 12);
        var before = fixture.Service.GetPublicState(later).Leaderboard.Single(row => row.ParticipantId == owner).Cells.Single(cell => cell.ChallengeDay == 12);
        fixture.Service.EditDiscussionPost(new(other, 12, "My post.", "Mine.", [file]), later);
        Assert.Throws<InvalidOperationException>(() => fixture.Service.EditDiscussionPost(new(author, 12, "Original.", "", [file]), later));
        Assert.True(File.Exists(Path.Combine(PhotoDirectory(fixture), file)));
        var updated = fixture.Service.EditDiscussionPost(new(author, 12, "Original.", "Corrected.", [file]), later);
        var note = updated.UpdatedDiscussionThread!;
        Assert.Equal("Corrected.", note.Note);
        Assert.Empty(note.Images);
        Assert.Equal("Keep this reply.", Assert.Single(note.Replies).Body);
        Assert.Equal(before, updated.Public.Leaderboard.Single(row => row.ParticipantId == owner).Cells.Single(cell => cell.ChallengeDay == 12));
        Assert.False(File.Exists(Path.Combine(PhotoDirectory(fixture), file)));
        Assert.Throws<LongevitymaxxingDiscussionPostChangedException>(() => fixture.Service.EditDiscussionPost(new(author, 12, "Original.", "Stale edit."), later));
        fixture.Service.EditDiscussionPost(new(author, 12, "Original.", "Original.", [file]), later);
        Assert.Equal("Corrected.", fixture.Service.GetDiscussionThread(owner, 12).Note!.Note);
    }

    [Fact]
    public async Task SavedPhotos_ReplaceFromTheDiscussionEditorAndReplayTheSameUpload()
    {
        using var fixture = TestChallengeFixture.Create();
        var access = await fixture.ConfirmParticipantAsync("post-photos@example.com", "Post Photos");
        var now = DateTimeOffset.Parse("2026-06-20T08:00:00Z");
        using var original = CreatePngStream(80, 2);
        var state = await fixture.Service.SubmitCheckInAsync(new(access, 12, 2, 1, 0, 2, "Original."),
            Enumerable.Range(0, 4).Select(_ => CreatePngFormFile(original)).ToArray(), now);
        var post = Assert.Single(state.Notes);
        var remove = Path.GetFileName(new Uri($"https://example.test{post.Images[1].Url}").AbsolutePath);
        var photoId = Guid.NewGuid().ToString();
        await using var factory = new TestWebApplicationFactory(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton(fixture.Service)));
        using var client = factory.CreateClient();
        async Task<HttpResponseMessage> SaveAsync(bool removeOriginal, int width = 16)
        {
            using var image = CreatePngStream(width, 1);
            using var form = new MultipartFormDataContent {
                { new StringContent(access), "accessToken" }, { new StringContent("12"), "challengeDay" },
                { new StringContent("Original."), "originalNote" }, { new StringContent("Corrected."), "note" },
                { new StringContent(photoId), "photoIds" }, { new ByteArrayContent(image.ToArray()), "photos", "replacement.png" }
            };
            if (removeOriginal) form.Add(new StringContent(remove), "removedPhotoNames");
            return await client.PostAsync("/api/longevitymaxxing/discussion/post/edit", form);
        }
        using var full = await SaveAsync(false);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, full.StatusCode);
        using var save = await SaveAsync(true);
        Assert.True(save.IsSuccessStatusCode, await save.Content.ReadAsStringAsync());
        var updated = (await save.Content.ReadFromJsonAsync<LongevitymaxxingParticipantState>())!.UpdatedDiscussionThread!;
        Assert.Equal("Corrected.", updated.Note);
        Assert.Equal(4, updated.Images.Count);
        Assert.Equal(16 * updated.Images[^1].Height, updated.Images[^1].Width);
        Assert.Equal(post.Images.Where((_, i) => i != 1), updated.Images.Take(3));
        using var replay = await SaveAsync(true);
        Assert.True(replay.IsSuccessStatusCode, await replay.Content.ReadAsStringAsync());
        Assert.Equal(updated.Images, (await replay.Content.ReadFromJsonAsync<LongevitymaxxingParticipantState>())!.UpdatedDiscussionThread!.Images);
        using var differentFile = await SaveAsync(true, 32);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, differentFile.StatusCode);
        Assert.Equal(4, Directory.GetFiles(PhotoDirectory(fixture)).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavedPhotos_ReplyReplacementAtCapacityCanBeRetriedAfterACaptionChange(bool welcome)
    {
        using var fixture = TestChallengeFixture.Create();
        var access = await fixture.ConfirmParticipantAsync("edit-photos@example.com", "Photo Author");
        var now = DateTimeOffset.Parse("2026-06-20T08:00:00Z");
        var state = fixture.Service.SubmitCheckIn(new(access, 12, 2, 2, 2, 2, "Opening post."), now);
        var owner = state.Participant.Id;
        var post = welcome ? state.Public.SystemDiscussionPosts.Single(item => item.ParticipantId == owner).Id : null;
        var replyId = Guid.NewGuid().ToString("N");
        using var png = CreateNotePhotoStream();
        await fixture.Service.SubmitDiscussionReplyWithPhotosAsync(new(access, owner, 12, "", replyId, post),
            Enumerable.Range(0, 4).Select(_ => CreatePngFormFile(png)).ToArray(), now);
        var thread = fixture.Service.GetDiscussionThread(owner, 12, post);
        var original = Assert.Single(thread.Note?.Replies ?? thread.SystemPost!.Replies);
        var remove = Path.GetFileName(new Uri($"https://example.test{original.Images[1].Url}").AbsolutePath);
        var uploadId = Guid.NewGuid().ToString();
        await using var factory = new TestWebApplicationFactory(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton(fixture.Service)));
        using var client = factory.CreateClient();
        async Task<HttpResponseMessage> ReplaceAsync(bool removeOriginal, string caption = "")
        {
            using var image = CreatePngStream(20, 1);
            using var form = new MultipartFormDataContent {
                { new StringContent(access), "accessToken" }, { new StringContent(replyId), "replyId" },
                { new StringContent(""), "originalBody" }, { new StringContent(caption), "body" },
                { new StringContent(uploadId), "photoIds" }, { new ByteArrayContent(image.ToArray()), "photos", "replacement.png" }
            };
            if (removeOriginal) form.Add(new StringContent(remove), "removedPhotoNames");
            return await client.PostAsync("/api/longevitymaxxing/discussion/replies/edit", form);
        }
        using var full = await ReplaceAsync(false);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, full.StatusCode);
        fixture.Service.EditDiscussionReply(new(access, replyId, "Caption from another tab."), now.AddSeconds(1));
        using var conflict = await ReplaceAsync(true, "Conflicting caption.");
        Assert.Equal(System.Net.HttpStatusCode.Conflict, conflict.StatusCode);
        using var save = await ReplaceAsync(true);
        Assert.True(save.IsSuccessStatusCode, await save.Content.ReadAsStringAsync());
        var updated = (await save.Content.ReadFromJsonAsync<LongevitymaxxingDiscussionReply>())!;
        Assert.Equal("Caption from another tab.", updated.Body);
        Assert.Equal(4, updated.Images.Count);
        Assert.Equal(original.Images.Where((_, i) => i != 1), updated.Images.Take(3));
        Assert.Equal(20 * updated.Images[^1].Height, updated.Images[^1].Width);
        using var replay = await ReplaceAsync(true);
        Assert.True(replay.IsSuccessStatusCode, await replay.Content.ReadAsStringAsync());
        var retried = (await replay.Content.ReadFromJsonAsync<LongevitymaxxingDiscussionReply>())!;
        Assert.Equal(updated.EditedAtUtc, retried.EditedAtUtc);
        Assert.Equal(updated.Images, retried.Images);
        Assert.Equal(4, Directory.GetFiles(PhotoDirectory(fixture)).Length);
        Assert.False(File.Exists(Path.Combine(PhotoDirectory(fixture), remove)));
    }

    [Fact]
    public async Task DiscussionPhotos_ChangedAndInvalidUploadsCannotAlterAnAcceptedReply()
    {
        using var fixture = TestChallengeFixture.Create();
        var access = await fixture.ConfirmParticipantAsync("photo-validation@example.com", "Photo Validation");
        var now = DateTimeOffset.Parse("2026-06-20T08:00:00Z");
        var state = fixture.Service.SubmitCheckIn(new(access, 12, 2, 2, 2, 2, "Opening post."), now);
        var request = new LongevitymaxxingDiscussionReplyRequest(access, state.Participant.Id, 12, "Photo reply.", Guid.NewGuid().ToString("N"));
        using var original = CreateNotePhotoStream();
        await fixture.Service.SubmitDiscussionReplyWithPhotosAsync(request, [CreatePngFormFile(original)], now);
        using var different = CreateNotePhotoStream(16);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.SubmitDiscussionReplyWithPhotosAsync(request, [CreatePngFormFile(different)], now));
        Assert.Throws<InvalidOperationException>(() => fixture.Service.SubmitDiscussionReply(request, now));
        using var valid = CreateNotePhotoStream(16);
        using var invalid = new MemoryStream([1, 2, 3]);
        var failedRequest = request with { ReplyId = Guid.NewGuid().ToString("N") };
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.SubmitDiscussionReplyWithPhotosAsync(failedRequest,
            [CreatePngFormFile(valid), new FormFile(invalid, 0, invalid.Length, "photos", "invalid.png")], now));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => fixture.Service.SubmitDiscussionReplyWithPhotosAsync(
            request with { AccessToken = "invalid-token" }, [CreatePngFormFile(valid)], now));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.SubmitDiscussionReplyWithPhotosAsync(failedRequest,
            Enumerable.Range(0, 5).Select(_ => CreatePngFormFile(valid)).ToArray(), now));
        Assert.Single(Directory.GetFiles(PhotoDirectory(fixture)));
        Assert.Single(Assert.Single(fixture.Service.GetParticipantState(access, now).Notes).Replies);
    }

    [Fact]
    public async Task DiscussionPhotos_ConcurrentRetriesPublishOnceAndCleanUnusedFiles()
    {
        using var fixture = TestChallengeFixture.Create();
        var access = await fixture.ConfirmParticipantAsync("photo-concurrent@example.com", "Concurrent Photos");
        var now = DateTimeOffset.Parse("2026-06-20T08:00:00Z");
        var state = fixture.Service.SubmitCheckIn(new(access, 12, 2, 2, 2, 2, "Opening post."), now);
        var request = new LongevitymaxxingDiscussionReplyRequest(access, state.Participant.Id, 12, "", Guid.NewGuid().ToString("N"));
        using var gate = new Barrier(2);
        var states = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            using var image = CreateNotePhotoStream();
            return await fixture.Service.SubmitDiscussionReplyWithPhotosAsync(request, [new PairedUpload(CreatePngFormFile(image), gate)], now);
        })));
        Assert.All(states, result => Assert.Single(Assert.Single(Assert.Single(result.Notes).Replies).Images));
        Assert.Single(Directory.GetFiles(PhotoDirectory(fixture)));
    }

    [Fact]
    public async Task DiscussionPhotos_MultipartControllerAcceptsAnImageWithoutText()
    {
        using var fixture = TestChallengeFixture.Create();
        var access = await fixture.ConfirmParticipantAsync("photo-controller@example.com", "Controller Photos");
        var state = fixture.Service.GetParticipantState(access);
        await using var factory = new TestWebApplicationFactory(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton(fixture.Service)));
        using var client = factory.CreateClient();
        using var image = CreateNotePhotoStream();
        var replyId = Guid.NewGuid().ToString("N");
        var postId = state.Public.SystemDiscussionPosts.Single(post => post.ParticipantId == state.Participant.Id).Id;
        using var form = new MultipartFormDataContent
        {
            { new StringContent(access), "accessToken" },
            { new StringContent(replyId), "replyId" },
            { new StringContent(postId), "systemPostId" },
            { new ByteArrayContent(image.ToArray()), "photos", "clipboard.png" }
        };
        using var result = await client.PostAsync("/api/longevitymaxxing/discussion/replies", form);
        Assert.True(result.IsSuccessStatusCode, await result.Content.ReadAsStringAsync());
        var saved = (await result.Content.ReadFromJsonAsync<LongevitymaxxingParticipantState>())!;
        Assert.Single(Assert.Single(saved.Public.SystemDiscussionPosts.Single(post => post.ParticipantId == state.Participant.Id).Replies).Images);
        using var edit = await client.PostAsJsonAsync("/api/longevitymaxxing/discussion/replies/edit", new { accessToken = access, replyId, body = "" });
        Assert.True(edit.IsSuccessStatusCode, await edit.Content.ReadAsStringAsync());
        using var textOnly = await client.PostAsJsonAsync("/api/longevitymaxxing/discussion/replies",
            new LongevitymaxxingDiscussionReplyRequest(access, state.Participant.Id, 0, "Text still works.", Guid.NewGuid().ToString("N"), postId));
        Assert.True(textOnly.IsSuccessStatusCode, await textOnly.Content.ReadAsStringAsync());
    }
}
