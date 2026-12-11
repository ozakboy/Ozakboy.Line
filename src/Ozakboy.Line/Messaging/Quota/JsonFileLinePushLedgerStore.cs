using Ozakboy.Core.Abstractions;
using Ozakboy.Line.Storage;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 把帳本存成一份 JSON 陣列檔的儲存體,能活過重啟。
/// A ledger store keeping the ledger in one JSON array file, which survives a restart.
/// </summary>
/// <remarks>
/// <para>
/// 寫入是原子化的(先寫 <c>.tmp</c> 再 rename)、每個檔案一把鎖 —— 細節見 <see cref="Storage.JsonFileStore{T}"/>。
/// 檔案損毀或讀寫失敗時回失敗的 Result(<see cref="LineErrorCodes.QuotaLedgerUnavailable"/>),
/// <b>絕不當成空帳本</b>:空帳本會讓守門員以為額度全空而放行。
/// Writes are atomic (a <c>.tmp</c> file, then a rename) with one lock per file — see
/// <see cref="Storage.JsonFileStore{T}"/>. A damaged file or an I/O failure returns a failed Result
/// (<see cref="LineErrorCodes.QuotaLedgerUnavailable"/>) and is <b>never read as an empty ledger</b>, which would
/// make the guard think nothing has been used and let everything through.
/// </para>
/// <para>
/// 每次寫入都重寫整個檔案,而且每次判決會整檔讀取數次,所以只適合小量(例如每月數千筆以內);
/// <b>預設不會清除舊紀錄</b>,要避免檔案無限成長請設定 <see cref="LinePushQuotaOptions.AutoPurgeKeepMonths"/>。
/// 單機適用;量大或多台機器共用請自行實作 <see cref="ILinePushLedgerStore"/>。
/// Every write rewrites the whole file and every decision reads the whole file several times, so it only suits
/// small volumes (a few thousand records a month, say); <b>old records are not purged by default</b> — set
/// <see cref="LinePushQuotaOptions.AutoPurgeKeepMonths"/> to keep the file from growing without bound. It is
/// single-machine; implement <see cref="ILinePushLedgerStore"/> yourself for large volumes or to share across
/// machines.
/// </para>
/// </remarks>
public sealed class JsonFileLinePushLedgerStore : ILinePushLedgerStore, IDisposable
{
    private readonly JsonFileStore<LinePushLedgerEntry> _store;

    /// <summary>
    /// 建立儲存體。
    /// Creates the store.
    /// </summary>
    /// <param name="filePath">JSON 檔路徑;目錄在第一次寫入時建立。The JSON file path; its directory is created on first write.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="filePath"/> 為 <see langword="null"/> 或空白時擲出。
    /// Thrown when <paramref name="filePath"/> is <see langword="null"/> or blank.
    /// </exception>
    public JsonFileLinePushLedgerStore(string filePath) =>
        _store = new JsonFileStore<LinePushLedgerEntry>(filePath);

    /// <summary>
    /// 釋放內部的鎖。
    /// Releases the internal lock.
    /// </summary>
    public void Dispose() => _store.Dispose();

    /// <inheritdoc />
    public Task<Result> AddAsync(IReadOnlyList<LinePushLedgerEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);

        return GuardAsync(
            async () =>
            {
                await _store.UpdateAsync<bool>(
                    items =>
                    {
                        items.AddRange(entries);
                        return (true, entries.Count > 0);
                    },
                    cancellationToken).ConfigureAwait(false);

                return Result.Success();
            });
    }

    /// <inheritdoc />
    public Task<Result<int>> UpdateStatusAsync(
        IReadOnlyCollection<string> entryIds,
        string status,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entryIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(status);

        return GuardAsync(
            async () => Result.Success(await _store.UpdateAsync<int>(
                items =>
                {
                    var count = LinePushLedgerOperations.UpdateStatus(items, entryIds, status, updatedAt);
                    return (count, count > 0);
                },
                cancellationToken).ConfigureAwait(false)));
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<LinePushLedgerEntry>>> ListMonthAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(monthKey);

        return GuardAsync(
            async () =>
            {
                var items = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
                return Result.Success<IReadOnlyList<LinePushLedgerEntry>>(LinePushLedgerOperations.Month(items, monthKey));
            });
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyDictionary<string, long>>> GetRecipientUsageAsync(
        IReadOnlyCollection<string> recipientKeys,
        string monthKey,
        bool includeReserved,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recipientKeys);
        ArgumentException.ThrowIfNullOrWhiteSpace(monthKey);

        return GuardAsync(
            async () =>
            {
                var items = await _store.ReadAsync(cancellationToken).ConfigureAwait(false);
                return Result.Success<IReadOnlyDictionary<string, long>>(
                    LinePushLedgerOperations.RecipientUsage(items, recipientKeys, monthKey, includeReserved));
            });
    }

    /// <inheritdoc />
    public Task<Result<int>> ReleaseExpiredAsync(
        DateTimeOffset createdBefore,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken = default) =>
        GuardAsync(
            async () => Result.Success(await _store.UpdateAsync<int>(
                items =>
                {
                    var count = LinePushLedgerOperations.ReleaseExpired(items, createdBefore, updatedAt);
                    return (count, count > 0);
                },
                cancellationToken).ConfigureAwait(false)));

    /// <inheritdoc />
    public Task<Result<int>> PurgeBeforeAsync(string monthKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(monthKey);

        return GuardAsync(
            async () => Result.Success(await _store.UpdateAsync<int>(
                items =>
                {
                    var count = LinePushLedgerOperations.PurgeBefore(items, monthKey);
                    return (count, count > 0);
                },
                cancellationToken).ConfigureAwait(false)));
    }

    /// <summary>
    /// 執行一個檔案操作,把損毀與 I/O 失敗轉成失敗的 Result。
    /// Runs a file operation and turns damage and I/O failures into a failed Result.
    /// </summary>
    /// <param name="operation">操作。The operation.</param>
    /// <returns>操作的結果,或失敗。The operation's result, or a failure.</returns>
    private static async Task<Result> GuardAsync(Func<Task<Result>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return Result.Failure(Unavailable(exception));
        }
    }

    /// <summary>
    /// 執行一個檔案操作,把損毀與 I/O 失敗轉成失敗的 Result。
    /// Runs a file operation and turns damage and I/O failures into a failed Result.
    /// </summary>
    /// <typeparam name="T">值的型別。The value type.</typeparam>
    /// <param name="operation">操作。The operation.</param>
    /// <returns>操作的結果,或失敗。The operation's result, or a failure.</returns>
    private static async Task<Result<T>> GuardAsync<T>(Func<Task<Result<T>>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return Result.Failure<T>(Unavailable(exception));
        }
    }

    private static Error Unavailable(Exception exception) =>
        Error.Internal(
            LineErrorCodes.QuotaLedgerUnavailable,
            $"推播額度帳本無法使用:{exception.Message} The push quota ledger is unavailable: {exception.Message}");
}
