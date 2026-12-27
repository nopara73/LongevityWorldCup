using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;

namespace LongevityWorldCup.Website.Business;

public sealed record ApplicationSubmissionResponse(
    bool Success,
    bool PaymentRequired,
    string? CheckoutLink,
    string? InvoiceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PaymentUnavailable = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProfileImageId = null);

internal sealed class SubmissionRecoveryException(Exception cause)
    : IOException("The saved submission response could not be verified.", cause);

public sealed class ApplicationSubmissionRetryStore
{
    internal static readonly TimeSpan CompletedSubmissionLifetime =
        TimeSpan.FromMinutes(BtcpayInvoiceClient.MaximumInvoiceExpirationMinutes);
    private const string CacheKeyPrefix = "application-submission:";

    private readonly IMemoryCache _cache;
    private readonly string _storageDirectory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ApplicationSubmissionRetryStore> _logger;
    private readonly SubmissionConfirmationStore? _confirmations;
    private readonly Lock _fileChanges = new();
    private DateTimeOffset? _lastCleanup;
    private readonly ConcurrentDictionary<string, SubmissionLock> _locks = new(StringComparer.Ordinal);

    public ApplicationSubmissionRetryStore(
        IMemoryCache cache,
        ILogger<ApplicationSubmissionRetryStore> logger,
        SubmissionConfirmationStore confirmations)
        : this(
            cache,
            Path.Combine(EnvironmentHelpers.GetDataDir(), "ApplicationSubmissionResponses"),
            TimeProvider.System,
            logger,
            confirmations)
    {
    }

    public ApplicationSubmissionRetryStore(IMemoryCache cache)
        : this(
            cache,
            Path.Combine(EnvironmentHelpers.GetDataDir(), "ApplicationSubmissionResponses"),
            TimeProvider.System,
            NullLogger<ApplicationSubmissionRetryStore>.Instance)
    {
    }

    internal ApplicationSubmissionRetryStore(
        IMemoryCache cache,
        string storageDirectory,
        TimeProvider timeProvider,
        ILogger<ApplicationSubmissionRetryStore>? logger = null,
        SubmissionConfirmationStore? confirmations = null)
    {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _storageDirectory = string.IsNullOrWhiteSpace(storageDirectory)
            ? throw new ArgumentException("A submission response storage directory is required.", nameof(storageDirectory))
            : Path.GetFullPath(storageDirectory);
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? NullLogger<ApplicationSubmissionRetryStore>.Instance;
        _confirmations = confirmations;
    }

    public async ValueTask<Lease> AcquireAsync(
        string submissionId,
        string requestFingerprint,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(submissionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestFingerprint);

        var state = await EnterAsync(submissionId, ct).ConfigureAwait(false);

        try
        {
            var completedSubmission = await GetCompletedSubmissionAsync(submissionId, ct).ConfigureAwait(false);
            var fingerprintMatches = completedSubmission is not null
                && string.Equals(completedSubmission.RequestFingerprint, requestFingerprint, StringComparison.Ordinal);

            return new Lease(
                this,
                submissionId,
                requestFingerprint,
                state,
                fingerprintMatches ? RecoverResponse(completedSubmission!.Response) : null,
                completedSubmission is not null && !fingerprintMatches);
        }
        catch
        {
            Release(submissionId, state);
            throw;
        }
    }

    public async ValueTask<ApplicationSubmissionResponse?> GetCompletedResponseAsync(
        string submissionId,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(submissionId);
        var state = await EnterAsync(submissionId, ct).ConfigureAwait(false);

        try
        {
            var completedSubmission = await GetCompletedSubmissionAsync(submissionId, ct).ConfigureAwait(false);
            return completedSubmission is null ? null : RecoverResponse(completedSubmission.Response);
        }
        finally
        {
            Release(submissionId, state);
        }
    }

    private static ApplicationSubmissionResponse RecoverResponse(ApplicationSubmissionResponse response)
    {
        // The temporary Stripe checkout has been retired. Keep the accepted
        // receipt/idempotency record, but never replay its now-dead checkout URL.
        if (response.CheckoutLink is { } link
            && Uri.TryCreate(new Uri("https://longevityworldcup.com"), link, out var checkout)
            && checkout.AbsolutePath.StartsWith("/api/payments/stripe/checkout/", StringComparison.OrdinalIgnoreCase))
        {
            return response with { CheckoutLink = null, InvoiceId = null, PaymentUnavailable = true };
        }
        return response;
    }

    private async ValueTask<SubmissionLock> EnterAsync(string submissionId, CancellationToken ct)
    {
        var state = AcquireState(submissionId);
        try
        {
            await state.Gate.WaitAsync(ct).ConfigureAwait(false);
            return state;
        }
        catch
        {
            ReleaseReference(submissionId, state);
            throw;
        }
    }

    private SubmissionLock AcquireState(string submissionId)
    {
        while (true)
        {
            var state = _locks.GetOrAdd(submissionId, static _ => new SubmissionLock());
            lock (state.Sync)
            {
                if (state.Removed)
                {
                    continue;
                }

                state.Users++;
                return state;
            }
        }
    }

    private async ValueTask<CompletedSubmission?> GetCompletedSubmissionAsync(
        string submissionId, CancellationToken ct)
    {
        var cacheKey = CacheKeyPrefix + submissionId;
        if (_cache.TryGetValue<CompletedSubmission>(cacheKey, out var cached) && cached is not null)
        {
            if (cached.ExpiresAtUtc > _timeProvider.GetUtcNow()) return cached;
            _cache.Remove(cacheKey);
        }

        // A valid copy in either store can recover an accepted submission.
        // Never treat an unreadable copy as permission to create another invoice.
        CompletedSubmission? completed = null;
        Exception? failure = null;
        try
        {
            var receipt = _confirmations?.Get(submissionId);
            if (receipt is not null && receipt.ExpiresAtUtc > _timeProvider.GetUtcNow())
                completed = new(receipt.RequestFingerprint, receipt.Response, receipt.ExpiresAtUtc);
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            failure = ex;
            _logger.LogWarning("Could not read a submission confirmation. ExceptionType={ExceptionType}", ex.GetType().Name);
        }

        if (completed is null)
        {
            try
            {
                completed = await ReadResponseFileAsync(GetStoragePath(submissionId), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                failure = ex;
                _logger.LogWarning("Could not read a saved submission response. ExceptionType={ExceptionType}", ex.GetType().Name);
            }
        }

        if (completed is not null) Remember(cacheKey, completed);
        else if (failure is not null) throw new SubmissionRecoveryException(failure);
        return completed;
    }

    private async ValueTask<CompletedSubmission?> ReadResponseFileAsync(string path, CancellationToken ct)
    {
        // Includes historical responses. Reading one must never create a new receipt.
        CompletedSubmission completed;
        try
        {
            await using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);
            completed = await JsonSerializer.DeserializeAsync<CompletedSubmission>(stream, ApplicationRecordJson.Options, ct)
                .ConfigureAwait(false) ?? throw new JsonException("Missing application response.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        if (!completed.BelongsTo(path)) throw new JsonException("Mismatched submission response.");
        if (completed.ExpiresAtUtc > _timeProvider.GetUtcNow()) return completed;
        TryDeleteExpiredSubmission(path);
        return null;
    }

    private void Remember(string cacheKey, CompletedSubmission completed)
    {
        try
        {
            _cache.Set(cacheKey, completed, completed.ExpiresAtUtc);
        }
        catch (InvalidOperationException ex)
        {
            // A cache with a size limit can refuse a new entry. The response
            // must still reach the applicant and the fallback file.
            _logger.LogWarning("Could not cache a submission response. ExceptionType={ExceptionType}", ex.GetType().Name);
        }
    }

    private void Complete(string submissionId, string requestFingerprint, ApplicationSubmissionResponse response, MimeMessage? confirmation)
    {
        var now = _timeProvider.GetUtcNow();
        try
        {
            _confirmations?.Complete(submissionId, requestFingerprint, response, confirmation, now);
        }
        catch (Exception ex)
        {
            // Storage failure must not invalidate a submission already saved for review or
            // duplicate its invoice. Preserve the existing response-file/memory fallback.
            _logger.LogError("Could not persist submission confirmation. ExceptionType={ExceptionType}", ex.GetType().Name);
        }
        var completedSubmission = new CompletedSubmission(requestFingerprint, response, now.Add(CompletedSubmissionLifetime));
        Remember(CacheKeyPrefix + submissionId, completedSubmission);

        try
        {
            PersistCompletedSubmission(submissionId, completedSubmission);
        }
        catch (Exception ex)
        {
            // Persistence must not turn an already accepted application and invoice
            // into a client-visible submission failure. Memory recovery still works.
            _logger.LogWarning(
                "Failed to persist an application submission response. ExceptionType={ExceptionType}",
                ex.GetType().Name);
        }
    }

    private void PersistCompletedSubmission(string submissionId, CompletedSubmission completedSubmission)
    {
        PrivateFiles.CreateDirectory(_storageDirectory);
        var destinationPath = GetStoragePath(submissionId);
        var temporaryPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (var output = PrivateFiles.CreateNew(temporaryPath))
            {
                JsonSerializer.Serialize(output, completedSubmission with { SubmissionKey = Path.GetFileNameWithoutExtension(destinationPath) });
                output.Flush(flushToDisk: true);
            }
            lock (_fileChanges)
            {
                // An expiry scan must not delete a replacement published by another request.
                File.Move(temporaryPath, destinationPath, overwrite: true);
                TryDeleteExpiredSubmissions();
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private string GetStoragePath(string submissionId) =>
        Path.Combine(_storageDirectory, SubmissionConfirmationStore.Key(submissionId) + ".json");

    private void TryDeleteExpiredSubmission(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Failed to delete an expired application submission response. ExceptionType={ExceptionType}", ex.GetType().Name);
        }
    }

    private void TryDeleteExpiredSubmissions()
    {
        try
        {
            var now = _timeProvider.GetUtcNow();
            // Individual reads always enforce expiry. A submission need not walk
            // the full 24-day directory if another request has just pruned it.
            if (_lastCleanup is { } last && now >= last && now - last < TimeSpan.FromHours(1)) return;
            _lastCleanup = now;
            var oldestRetainedWriteTime = now.Subtract(CompletedSubmissionLifetime).UtcDateTime;
            foreach (var path in Directory.EnumerateFiles(_storageDirectory, "*.json", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    // A restored file can have an older timestamp than its contents.
                    // Use mtime only to skip recent files, never to authorize deletion.
                    if (File.GetLastWriteTimeUtc(path) > oldestRetainedWriteTime) continue;
                    var saved = JsonSerializer.Deserialize<CompletedSubmission>(File.ReadAllBytes(path), ApplicationRecordJson.Options);
                    if (saved is not null && saved.BelongsTo(path) && saved.ExpiresAtUtc <= now)
                        File.Delete(path);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("Could not prune a submission response. ExceptionType={ExceptionType}", ex.GetType().Name);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to prune expired application submission responses.");
        }
    }

    private void Release(string submissionId, SubmissionLock state)
    {
        state.Gate.Release();
        ReleaseReference(submissionId, state);
    }

    private void ReleaseReference(string submissionId, SubmissionLock state)
    {
        lock (state.Sync)
        {
            state.Users--;
            if (state.Users != 0)
            {
                return;
            }

            state.Removed = true;
            _locks.TryRemove(new KeyValuePair<string, SubmissionLock>(submissionId, state));
        }
    }

    private sealed record CompletedSubmission(
        string RequestFingerprint,
        ApplicationSubmissionResponse Response,
        DateTimeOffset ExpiresAtUtc,
        string? SubmissionKey = null)
    {
        // Historical files did not include the key. New files must stay bound
        // to the same submission even when restored to a different directory.
        public bool BelongsTo(string path) => SubmissionKey is null ||
            string.Equals(SubmissionKey, Path.GetFileNameWithoutExtension(path), StringComparison.Ordinal);
    }

    internal sealed class SubmissionLock
    {
        public object Sync { get; } = new();
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public int Users { get; set; }
        public bool Removed { get; set; }
    }

    public sealed class Lease : IAsyncDisposable, IDisposable
    {
        private readonly ApplicationSubmissionRetryStore _owner;
        private readonly string _submissionId;
        private readonly string _requestFingerprint;
        private readonly SubmissionLock _state;
        private readonly Lock _lifetime = new();
        private bool _disposed;
        private volatile bool _canComplete;

        internal Lease(
            ApplicationSubmissionRetryStore owner,
            string submissionId,
            string requestFingerprint,
            SubmissionLock state,
            ApplicationSubmissionResponse? cachedResponse,
            bool hasFingerprintConflict)
        {
            _owner = owner;
            _submissionId = submissionId;
            _requestFingerprint = requestFingerprint;
            _state = state;
            CachedResponse = cachedResponse;
            HasFingerprintConflict = hasFingerprintConflict;
            _canComplete = cachedResponse is null && !hasFingerprintConflict;
        }

        public ApplicationSubmissionResponse? CachedResponse { get; }
        public bool HasFingerprintConflict { get; }
        public bool ShouldProcess => _canComplete;

        public void Complete(ApplicationSubmissionResponse response, MimeMessage? confirmation = null)
        {
            lock (_lifetime)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (!ShouldProcess)
                    throw new InvalidOperationException("Only a new application submission can be completed.");

                ArgumentNullException.ThrowIfNull(response);
                _owner.Complete(_submissionId, _requestFingerprint, response, confirmation);
                _canComplete = false;
            }
        }

        public void Dispose()
        {
            lock (_lifetime)
            {
                if (_disposed) return;
                _disposed = true;
                _canComplete = false;
            }
            _owner.Release(_submissionId, _state);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
