using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Ozakboy.Core.Abstractions;
using Ozakboy.Line.Liff;
using Ozakboy.Line.Messaging;
using Ozakboy.Line.Messaging.RichMenu;

namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// <see cref="ILineMcpOutboxService"/> 的實作。
/// The implementation of <see cref="ILineMcpOutboxService"/>.
/// </summary>
public sealed class LineMcpOutboxService : ILineMcpOutboxService
{
    /// <summary>
    /// 圖文選單圖片的大小上限。
    /// The size cap on a rich menu image.
    /// </summary>
    /// <remarks>
    /// LINE 自己的上限是 1 MB。在抓取時就擋下來,而不是抓完整份再交給 LINE 退回 ——
    /// 位址由外部 AI 提供,沒有上限的話一個指向大檔的位址就能把宿主的記憶體吃掉。
    /// LINE's own limit is 1 MB. It is enforced while fetching rather than after downloading the whole thing and
    /// letting LINE refuse it: the address comes from an outside AI, and without a cap one pointing at a large
    /// file is enough to exhaust the host's memory.
    /// </remarks>
    private const int MaxImageBytes = 1024 * 1024;

    private static readonly string[] AllowedImageTypes = ["image/jpeg", "image/png"];

    /// <summary>
    /// 卡在核准中(<see cref="LineMcpOutboxStatus.Approved"/>)且不在本行程進行中的項目,超過這段時間就標為失敗。
    /// An item stuck in <see cref="LineMcpOutboxStatus.Approved"/> and not in flight in this process is marked
    /// failed once it has been there this long.
    /// </summary>
    internal static readonly TimeSpan StuckApprovalTimeout = TimeSpan.FromMinutes(10);

    private readonly ILineMcpOutboxStore _store;
    private readonly ILineMcpOutboxAtomicStore? _atomic;
    private readonly ILineMessagingClient _messaging;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeProvider _clock;
    private readonly ILineLiffClient? _liff;
    private readonly ILogger? _logger;

    // 服務層讀寫鎖:核准整段(佔用、送出、記錄結果)、MCP 工具的提案寫入與直送整段(送出、寫紀錄)持共享鎖,
    // 抹除持獨佔鎖。共享鎖不可重入(排隊中的獨佔者會擋住後來的共享者),所以持有共享鎖時不得再要共享鎖。
    // 鎖定順序固定為「服務鎖 → store 鎖」,任何路徑都不得反向。
    // The service-level read-write lock: an approval holds it shared from claim to recording, and so does an MCP
    // tool's proposal write or direct send (the send and the record together); an erasure holds it exclusive. The
    // shared lock is not reentrant (a queued exclusive waiter blocks later shared ones), so nothing holding it may
    // ask for it again. The lock order is always service lock first, store lock second, and no path may reverse it.
    private readonly LineMcpOutboxGate _gate = new();

    // 本行程正在送出的項目 id;用來分辨「進行中」與「行程當掉留下的卡住項目」。
    // Ids this process is sending right now, to tell "in progress" from "left behind by a crashed process".
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.Ordinal);

    /// <summary>
    /// 建立服務。
    /// Creates the service.
    /// </summary>
    /// <param name="store">待發佇列。The outbox.</param>
    /// <param name="messaging">Messaging API 用戶端。The Messaging API client.</param>
    /// <param name="httpClientFactory">抓圖用的用戶端工廠。The client factory used to fetch images.</param>
    /// <param name="clock">時間來源;為 <see langword="null"/> 時用系統時鐘。The time source, or <see langword="null"/> for the system clock.</param>
    /// <param name="liff">
    /// LIFF 用戶端;宿主沒呼叫 <c>AddLineLiff</c> 時為 <see langword="null"/>,核准 LIFF 項目會以
    /// <see cref="LineErrorCodes.NotConfigured"/> 標為失敗。
    /// The LIFF client; <see langword="null"/> when the host did not call <c>AddLineLiff</c>, in which case
    /// approving a LIFF item marks it failed with <see cref="LineErrorCodes.NotConfigured"/>.
    /// </param>
    /// <param name="logger">日誌記錄器,可為 <see langword="null"/>。The logger; may be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">
    /// 前三個參數之一為 <see langword="null"/> 時擲出。
    /// Thrown when any of the first three arguments is <see langword="null"/>.
    /// </exception>
    public LineMcpOutboxService(
        ILineMcpOutboxStore store,
        ILineMessagingClient messaging,
        IHttpClientFactory httpClientFactory,
        TimeProvider? clock = null,
        ILineLiffClient? liff = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(messaging);
        ArgumentNullException.ThrowIfNull(httpClientFactory);

        _store = store;
        _atomic = store as ILineMcpOutboxAtomicStore;
        _messaging = messaging;
        _httpClientFactory = httpClientFactory;
        _clock = clock ?? TimeProvider.System;
        _liff = liff;
        _logger = logger;

        if (_atomic is null && _logger is not null)
        {
            LineMcpOutboxLog.StoreNotAtomic(_logger);
        }
    }

    /// <summary>
    /// 在服務的共享鎖內執行一段工作,讓 <see cref="RedactRecipientAsync"/> 等它做完(MCP 工具的提案寫入與直送用)。
    /// Runs a piece of work under the service's shared lock, so <see cref="RedactRecipientAsync"/> waits for it (used
    /// by the MCP tools' proposal writes and direct sends).
    /// </summary>
    /// <typeparam name="T">工作的回傳型別。The work's return type.</typeparam>
    /// <param name="work">要執行的工作;裡面不得再要這把共享鎖。The work to run; it must not ask for the shared lock again.</param>
    /// <param name="cancellationToken">取消權杖,只用於等鎖。The cancellation token, used only while waiting for the lock.</param>
    /// <returns>工作的結果。The work's result.</returns>
    internal async Task<T> RunSharedAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        await _gate.EnterSharedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            _gate.ExitShared();
        }
    }

    /// <summary>
    /// 若 <paramref name="service"/> 是這個類別的實例就在它的共享鎖內執行,否則(宿主自己的實作、或沒給)直接執行。
    /// Runs the work under the shared lock when <paramref name="service"/> is an instance of this class, and plainly
    /// otherwise (a host's own implementation, or none given).
    /// </summary>
    /// <typeparam name="T">工作的回傳型別。The work's return type.</typeparam>
    /// <param name="service">待發服務,可為 <see langword="null"/>。The outbox service; may be <see langword="null"/>.</param>
    /// <param name="work">要執行的工作。The work to run.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>工作的結果。The work's result.</returns>
    internal static Task<T> RunSharedIfSupportedAsync<T>(ILineMcpOutboxService? service, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        return service is LineMcpOutboxService own
            ? own.RunSharedAsync(work, cancellationToken)
            : work();
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// store 支援 <see cref="ILineMcpOutboxAtomicStore"/> 時:先在一次原子操作裡把待審轉成
    /// <see cref="LineMcpOutboxStatus.Approved"/>(兩次並發核准只有一次成功,另一次得到
    /// <see cref="LineErrorCodes.McpOutboxInvalidStatus"/>),送出後再條件更新為 Sent 或 Failed,<b>只改狀態相關欄位</b>。
    /// 整段持服務的共享鎖,所以 <see cref="RedactRecipientAsync"/> 會等它做完。
    /// When the store supports <see cref="ILineMcpOutboxAtomicStore"/>: the item is first moved from pending to
    /// <see cref="LineMcpOutboxStatus.Approved"/> in one atomic operation (of two concurrent approvals only one
    /// succeeds, the other gets <see cref="LineErrorCodes.McpOutboxInvalidStatus"/>), and after sending it is
    /// conditionally updated to Sent or Failed, <b>touching only the status-related fields</b>. The whole span holds
    /// the service's shared lock, so <see cref="RedactRecipientAsync"/> waits for it.
    /// </para>
    /// <para>
    /// 沒有原子支援的自訂 store 退回 0.6.0 的行為:讀出、檢查待審、送出、整筆寫回,<b>沒有並發保證</b>。
    /// A custom store without atomic support falls back to the 0.6.0 behaviour — read, check pending, send, write
    /// the whole item back — with <b>no concurrency guarantee</b>.
    /// </para>
    /// </remarks>
    public async Task<Result<LineMcpOutboxItem>> ApproveAndSendAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (_atomic is null)
        {
            return await ApproveLegacyAsync(id, cancellationToken).ConfigureAwait(false);
        }

        await _gate.EnterSharedAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ApproveAtomicAsync(_atomic, id, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.ExitShared();
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <b>保證</b>:回傳之前已經開始的核准、MCP 工具的提案寫入與直送,都已完成並被抹除(抹除持獨佔鎖,等它們全部放手);
    /// 回傳之後,不會再以原收件人送出既有的紀錄。抹除期間(以及等待抹除期間)新到的核准、提案與直送會排在它後面。
    /// <b>已刪除的會員之後的新提案與新直送,要由宿主自己阻擋</b>:這裡只處理既有的紀錄,擋不了之後才產生的。
    /// <b>Guarantee</b>: every approval, MCP-tool proposal write and direct send that had started before it returns
    /// has finished and been erased (the erasure takes the exclusive lock and waits for them all to let go); after
    /// it returns, no existing record is sent to the original recipient. Approvals, proposals and direct sends
    /// arriving during an erasure, or while one is waiting, queue behind it. <b>New proposals and direct sends for a
    /// member already deleted must be blocked by the host itself</b>: this covers existing records only and cannot
    /// stop ones created afterwards.
    /// </para>
    /// <para>
    /// 只在 store 實作 <see cref="ILineMcpOutboxAtomicStore"/> 時可用,否則回
    /// <see cref="LineErrorCodes.McpOutboxRedactUnsupported"/>。<b>抹除不回收卡住的核准</b>(回收只在核准的入口做),
    /// 所以查無此人時永遠是全 0 且不寫檔。
    /// Available only when the store implements <see cref="ILineMcpOutboxAtomicStore"/>; otherwise it answers
    /// <see cref="LineErrorCodes.McpOutboxRedactUnsupported"/>. <b>An erasure does not reclaim stuck approvals</b>
    /// (reclaiming happens only at the approval entry), so an unknown person always answers all zeros and writes
    /// nothing.
    /// </para>
    /// <para>
    /// <b>單一實例</b>:鎖只保護這個服務實例;多個行程共用同一份儲存時,宿主要自己保證不同時核准與抹除。
    /// <b>Single instance</b>: the lock protects this service instance only; with several processes sharing one
    /// store, the host must make sure approvals and erasures do not overlap.
    /// </para>
    /// </remarks>
    public async Task<Result<LineMcpOutboxRedactResult>> RedactRecipientAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Error.Validation(
                LineErrorCodes.McpOutboxInvalidRecipient,
                "userId 不可為空白。The userId must not be blank.");
        }

        if (!IsLineUserId(userId))
        {
            // 格式不對就直接拒絕,而不是拿一個不像 userId 的字串去子字串比對 ——
            // 例如 "U1" 會把所有含 "U1" 的字串都換成 redacted。
            // A wrong shape is refused outright instead of substring-matching something that is not a userId:
            // "U1", for one, would turn every string containing "U1" into "redacted".
            return Error.Validation(
                LineErrorCodes.McpOutboxInvalidRecipient,
                "userId 必須是 U 加 32 個小寫十六進位字元。The userId must be a U followed by 32 lowercase hexadecimal characters.");
        }

        if (_atomic is null)
        {
            return Error.Validation(
                LineErrorCodes.McpOutboxRedactUnsupported,
                "待發佇列的儲存體未實作 ILineMcpOutboxAtomicStore,無法安全抹除收件人。The outbox store does not implement ILineMcpOutboxAtomicStore, so a recipient cannot be erased safely.");
        }

        await _gate.EnterExclusiveAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.GetUtcNow();
            var result = await _atomic
                .UpdateManyAsync<LineMcpOutboxRedactResult>(
                    items =>
                    {
                        var redacted = LineMcpOutboxRedactor.Redact(items, userId, now);
                        return (redacted.Result, redacted.Changed);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (_logger is not null)
            {
                if (result.UnparsableCount > 0)
                {
                    LineMcpOutboxLog.UnparsablePayloadsRedactedAsText(_logger, result.UnparsableCount);
                }

                LineMcpOutboxLog.RecipientRedacted(
                    _logger,
                    result.CanceledCount,
                    result.RedactedCount,
                    result.RemovedFromMulticastCount);
            }

            return Result.Success(result);
        }
        finally
        {
            _gate.ExitExclusive();
        }
    }

    /// <summary>
    /// 原子核准:佔用、送出、條件更新。
    /// Atomic approval: claim, send, conditional update.
    /// </summary>
    private async Task<Result<LineMcpOutboxItem>> ApproveAtomicAsync(
        ILineMcpOutboxAtomicStore atomic,
        string id,
        CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        var inFlight = false;

        try
        {
            // 第一步:原子佔用(順手回收卡住的核准),並取得要送出的快照。
            // Step one: claim atomically (reclaiming stuck approvals on the way) and take the snapshot to send.
            var claimed = await atomic
                .UpdateManyAsync<(Result<LineMcpOutboxItem> Outcome, int Reclaimed)>(
                    items =>
                    {
                        var reclaimed = ReclaimStuck(items, now);
                        var item = FindItem(items, id);
                        if (item is null)
                        {
                            return (((Result<LineMcpOutboxItem>)NotFound(id), reclaimed), reclaimed > 0);
                        }

                        if (item.Status != LineMcpOutboxStatus.PendingReview)
                        {
                            return (((Result<LineMcpOutboxItem>)InvalidStatus(id, item.Status), reclaimed), reclaimed > 0);
                        }

                        item.Status = LineMcpOutboxStatus.Approved;
                        item.DecidedAt = now;

                        // 用 |= :mutate 可能被 store 重跑(見 ILineMcpOutboxAtomicStore),第二次的 TryAdd 會因為
                        // 第一次已加過而回 false,直接賦值會把「我加過」蓋掉,id 就永遠留在進行中清單。
                        // |= because the store may rerun mutate (see ILineMcpOutboxAtomicStore): a second TryAdd
                        // returns false since the first already added the id, and a plain assignment would erase
                        // "I added it" and leave the id in the in-flight list for good.
                        inFlight |= _inFlight.TryAdd(id, 0);
                        return ((Result.Success(item.Clone()), reclaimed), true);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (claimed.Reclaimed > 0 && _logger is not null)
            {
                LineMcpOutboxLog.StuckApprovalsReclaimed(_logger, claimed.Reclaimed);
            }

            if (claimed.Outcome.IsFailure)
            {
                return claimed.Outcome;
            }

            var snapshot = claimed.Outcome.GetValueOrThrow();
            Result sent;
            try
            {
                sent = await SendAsync(snapshot, cancellationToken).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // 這裡要接住任何例外(含取消)才能當場記錄,記完用 throw; 原樣重擲。
            catch
            {
                // 送出擲例外(含取消):結果不明。當場記成 Failed(send_interrupted)再重擲,不讓項目停在 Approved 等回收。
                // The send threw (cancellation included): the outcome is unknown. Record Failed (send_interrupted)
                // on the spot and rethrow, rather than leaving the item at Approved waiting for reclamation.
                await RecordInterruptedAsync(atomic, id).ConfigureAwait(false);
                throw;
            }
#pragma warning restore CA1031

            // SentAt 是「送出完成的時間」,所以送完才取,不沿用佔用時的 now(那是 DecidedAt)。
            // SentAt is when the send finished, so it is read now rather than reusing the claim-time `now`, which is
            // DecidedAt.
            var sentAt = _clock.GetUtcNow();

            // 第二步:條件更新 Approved → Sent / Failed,只改狀態相關欄位。
            // 訊息已經送出去了,所以記錄結果不吃呼叫端的取消權杖(取消了就會留下「已核准」卻已送出的項目)。
            // Step two: conditionally move Approved to Sent or Failed, changing only the status fields. The message
            // is already out, so recording the outcome ignores the caller's cancellation token — honouring it would
            // leave an item stuck at Approved after it was in fact sent.
            var recorded = await atomic
                .UpdateManyAsync<(Result<LineMcpOutboxItem> Outcome, string? Anomaly)>(
                    items =>
                    {
                        var item = FindItem(items, id);
                        if (item is null)
                        {
                            return (((Result<LineMcpOutboxItem>)NotFoundAfterSend(id), "missing"), false);
                        }

                        if (item.Status != LineMcpOutboxStatus.Approved)
                        {
                            return ((Result.Success(item.Clone()), item.Status.ToString()), false);
                        }

                        item.Status = sent.IsSuccess ? LineMcpOutboxStatus.Sent : LineMcpOutboxStatus.Failed;
                        item.SentAt = sent.IsSuccess ? sentAt : null;
                        if (sent.IsSuccess)
                        {
                            LineMcpOutboxFailure.ClearFailure(item);
                        }
                        else
                        {
                            LineMcpOutboxFailure.ApplyFailure(item, sent.Error);
                        }

                        return ((Result.Success(item.Clone()), null), true);
                    },
                    CancellationToken.None)
                .ConfigureAwait(false);

            // 收尾時項目不見了、或狀態已經不是 Approved:訊息已送出卻沒能照原樣記錄,留一行警告(只放項目 id 與狀態,
            // 不放 userId)。日誌寫在 mutate 之外,免得 store 重跑 mutate 時寫兩次。
            // At the end the item is gone or no longer Approved: the message went out but could not be recorded as
            // intended, so a warning is left (item id and status only, never a userId). It is written outside mutate
            // so a store that reruns mutate does not log twice.
            if (recorded.Anomaly is not null && _logger is not null)
            {
                LineMcpOutboxLog.SentButNotRecorded(_logger, id, recorded.Anomaly);
            }

            return recorded.Outcome;
        }
        finally
        {
            if (inFlight)
            {
                _inFlight.TryRemove(id, out _);
            }
        }
    }

    /// <summary>
    /// 送出擲例外後,用 <see cref="CancellationToken.None"/> 以與正常收尾相同的條件(僅當仍為 Approved)記成 Failed。
    /// 記錄本身失敗只記一行 Warning(只含項目 id),絕不吞掉呼叫端要重擲的原例外。
    /// After a send threw, records Failed with <see cref="CancellationToken.None"/> under the same condition as the
    /// normal ending (only while still Approved). A failure to record is logged as one Warning (item id only) and
    /// never replaces the original exception the caller rethrows.
    /// </summary>
    private async Task RecordInterruptedAsync(ILineMcpOutboxAtomicStore atomic, string id)
    {
#pragma warning disable CA1031 // 記錄失敗不能蓋掉原例外。
        try
        {
            await atomic
                .UpdateManyAsync<bool>(
                    items =>
                    {
                        var item = FindItem(items, id);
                        if (item is null || item.Status != LineMcpOutboxStatus.Approved)
                        {
                            return (false, false);
                        }

                        item.Status = LineMcpOutboxStatus.Failed;
                        item.SentAt = null;
                        LineMcpOutboxFailure.ApplyInterrupted(item);
                        return (true, true);
                    },
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch
        {
            if (_logger is not null)
            {
                LineMcpOutboxLog.InterruptedNotRecorded(_logger, id);
            }
        }
#pragma warning restore CA1031
    }

    /// <summary>
    /// 直送模式(送出工具)送出擲例外時,記一行 Warning 說明「中斷紀錄也沒寫成」(不含項目內容與 userId)。
    /// When a direct-mode send throws and even the interruption record cannot be written, logs one Warning (no item
    /// content, no userId).
    /// </summary>
    internal static void LogDirectRecordFailed(ILineMcpOutboxService? service, ILogger? fallback, LineMcpOutboxKind kind)
    {
        var logger = (service as LineMcpOutboxService)?._logger ?? fallback;
        if (logger is not null)
        {
            LineMcpOutboxLog.DirectInterruptedNotRecorded(logger, kind.ToString());
        }
    }

    /// <summary>
    /// 把「卡在核准中、不在本行程進行中、核准時間早於逾時門檻」的項目標為失敗,絕不回到待審(回到待審就可能重送)。
    /// 核准時間取 <see cref="LineMcpOutboxItem.DecidedAt"/>;Approved 卻沒有 DecidedAt(宿主自己寫入、或舊資料)時
    /// 改用 <see cref="LineMcpOutboxItem.CreatedAt"/>,否則這種項目永遠不會被回收。
    /// Marks items that are Approved, not in flight in this process, and decided before the timeout as Failed —
    /// never back to pending, since that could send them twice. The decision time is
    /// <see cref="LineMcpOutboxItem.DecidedAt"/>; an Approved item with no DecidedAt (written by the host, or old
    /// data) falls back to <see cref="LineMcpOutboxItem.CreatedAt"/>, since otherwise it would never be reclaimed.
    /// </summary>
    /// <param name="items">全部項目。All items.</param>
    /// <param name="now">現在時間。The current time.</param>
    /// <returns>回收的筆數。How many were reclaimed.</returns>
    private int ReclaimStuck(IList<LineMcpOutboxItem> items, DateTimeOffset now)
    {
        var reclaimed = 0;
        var threshold = now - StuckApprovalTimeout;

        foreach (var item in items)
        {
            if (item.Status == LineMcpOutboxStatus.Approved
                && (item.DecidedAt ?? item.CreatedAt) < threshold
                && !_inFlight.ContainsKey(item.Id))
            {
                item.Status = LineMcpOutboxStatus.Failed;
                LineMcpOutboxFailure.ApplyInterrupted(item);
                reclaimed++;
            }
        }

        return reclaimed;
    }

    /// <summary>
    /// 是不是 LINE userId 的格式:<c>U</c> 加 32 個小寫十六進位字元(序數比對,不裁切空白)。
    /// Whether it has the shape of a LINE userId: <c>U</c> followed by 32 lowercase hexadecimal characters (ordinal,
    /// no trimming).
    /// </summary>
    private static bool IsLineUserId(string value)
    {
        if (value.Length != 33 || value[0] != 'U')
        {
            return false;
        }

        for (var index = 1; index < value.Length; index++)
        {
            var c = value[index];
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    private static LineMcpOutboxItem? FindItem(IList<LineMcpOutboxItem> items, string id)
    {
        foreach (var item in items)
        {
            if (string.Equals(item.Id, id, StringComparison.Ordinal))
            {
                return item;
            }
        }

        return null;
    }

    private static Error NotFound(string id) => Error.NotFound(
        LineErrorCodes.McpOutboxNotFound,
        $"找不到待發項目 {id}。There is no outbox item {id}.");

    // 收尾時項目已經不見:訊息已經送出去了,所以錯誤訊息要明說「已送出但無法記錄」,別讓呼叫端以為沒送。
    // The item is gone at the end: the message has already gone out, so the error says "sent but could not be
    // recorded" and the caller does not take it for unsent.
    private static Error NotFoundAfterSend(string id) => Error.NotFound(
        LineErrorCodes.McpOutboxNotFound,
        $"找不到待發項目 {id}(已送出但無法記錄)。There is no outbox item {id} (sent but could not be recorded).")
        .WithData(LineMcpOutboxErrorDataKeys.SentButNotRecorded, true);

    private static Error InvalidStatus(string id, LineMcpOutboxStatus status) => Error.Conflict(
        LineErrorCodes.McpOutboxInvalidStatus,
        $"待發項目 {id} 目前是 {status},只有待審中的項目可以做決定。Outbox item {id} is {status}; only a pending item can be decided.");

    /// <summary>
    /// 0.6.0 的核准流程,給沒有原子支援的 store。
    /// The 0.6.0 approval flow, for stores without atomic support.
    /// </summary>
    private async Task<Result<LineMcpOutboxItem>> ApproveLegacyAsync(string id, CancellationToken cancellationToken)
    {
        var found = await RequirePendingAsync(id, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return found;
        }

        var item = found.GetValueOrThrow();
        var now = _clock.GetUtcNow();

        Result sent;
        try
        {
            sent = await SendAsync(item, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // 接住任何例外(含取消)才能當場記錄,記完用 throw; 原樣重擲。
        catch
        {
            // 送出擲例外:結果不明。沒有原子支援就沒有條件更新,沿用 0.6.0 風格的整筆寫回;
            // 這條路徑從不寫 Approved,所以直接記成 Failed,記錄失敗只記 log。
            // The send threw: the outcome is unknown. Without atomic support there is no conditional update, so the
            // 0.6.0-style whole-item write is used; this path never writes Approved, so the item goes straight to
            // Failed, and a failure to record is only logged.
            try
            {
                item.DecidedAt = now;
                item.SentAt = null;
                item.Status = LineMcpOutboxStatus.Failed;
                LineMcpOutboxFailure.ApplyInterrupted(item);
                await _store.UpdateAsync(item, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                if (_logger is not null)
                {
                    LineMcpOutboxLog.InterruptedNotRecorded(_logger, id);
                }
            }

            throw;
        }
#pragma warning restore CA1031

        item.DecidedAt = now;
        item.SentAt = sent.IsSuccess ? _clock.GetUtcNow() : null;
        item.Status = sent.IsSuccess ? LineMcpOutboxStatus.Sent : LineMcpOutboxStatus.Failed;
        if (sent.IsSuccess)
        {
            LineMcpOutboxFailure.ClearFailure(item);
        }
        else
        {
            LineMcpOutboxFailure.ApplyFailure(item, sent.Error);
        }

        await _store.UpdateAsync(item, cancellationToken).ConfigureAwait(false);

        // 送出失敗時回的仍然是<b>成功</b>的 Result,值是那筆記為 Failed 的項目。
        // 這個方法的契約是「把決定套用上去並如實記錄」,而那件事做到了;
        // 送出本身的成敗看 Status 與 Error,不是看這個 Result —— 兩者混在一起的話,
        // 呼叫端會分不清「失敗」指的是「這筆沒能更新」還是「這則訊息沒發出去」。
        // A failed send still returns a <b>successful</b> Result whose value is the item marked Failed. This
        // method's contract is to apply the decision and record it faithfully, and it did; whether the send
        // itself worked is Status and Error's business, not this Result's. Merged, a caller could not tell a
        // failure to record from a failure to send.
        return Result.Success(item);
    }

    /// <inheritdoc />
    public async Task<Result<LineMcpOutboxItem>> RejectAsync(
        string id,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (_atomic is not null)
        {
            return await TransitionPendingAsync(_atomic, id, LineMcpOutboxStatus.Rejected, reason, setError: true, cancellationToken)
                .ConfigureAwait(false);
        }

        var found = await RequirePendingAsync(id, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return found;
        }

        var item = found.GetValueOrThrow();
        item.Status = LineMcpOutboxStatus.Rejected;
        item.DecidedAt = _clock.GetUtcNow();
        item.Error = reason;

        await _store.UpdateAsync(item, cancellationToken).ConfigureAwait(false);
        return Result.Success(item);
    }

    /// <inheritdoc />
    public async Task<Result<LineMcpOutboxItem>> CancelAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (_atomic is not null)
        {
            return await TransitionPendingAsync(_atomic, id, LineMcpOutboxStatus.Canceled, null, setError: false, cancellationToken)
                .ConfigureAwait(false);
        }

        var found = await RequirePendingAsync(id, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return found;
        }

        var item = found.GetValueOrThrow();
        item.Status = LineMcpOutboxStatus.Canceled;
        item.DecidedAt = _clock.GetUtcNow();

        await _store.UpdateAsync(item, cancellationToken).ConfigureAwait(false);
        return Result.Success(item);
    }

    /// <summary>
    /// 條件轉移:只有待審的項目會被轉成 <paramref name="target"/>,且只改狀態相關欄位。
    /// A conditional transition: only a pending item becomes <paramref name="target"/>, and only the status-related
    /// fields change.
    /// </summary>
    /// <remarks>
    /// 判定先後完全交給 store 的原子操作:與核准並發時,誰先在鎖內看到「待審」誰贏,輸的一方得到
    /// <see cref="LineErrorCodes.McpOutboxInvalidStatus"/>,<b>不會</b>蓋掉贏家的狀態。
    /// Which came first is settled entirely by the store's atomic operation: against a concurrent approval,
    /// whoever sees "pending" first inside the lock wins, and the loser gets
    /// <see cref="LineErrorCodes.McpOutboxInvalidStatus"/> rather than overwriting the winner.
    /// </remarks>
    private async Task<Result<LineMcpOutboxItem>> TransitionPendingAsync(
        ILineMcpOutboxAtomicStore atomic,
        string id,
        LineMcpOutboxStatus target,
        string? error,
        bool setError,
        CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();

        return await atomic
            .UpdateManyAsync<Result<LineMcpOutboxItem>>(
                items =>
                {
                    var item = FindItem(items, id);
                    if (item is null)
                    {
                        return ((Result<LineMcpOutboxItem>)NotFound(id), false);
                    }

                    if (item.Status != LineMcpOutboxStatus.PendingReview)
                    {
                        return ((Result<LineMcpOutboxItem>)InvalidStatus(id, item.Status), false);
                    }

                    item.Status = target;
                    item.DecidedAt = now;
                    if (setError)
                    {
                        item.Error = error;
                    }

                    return (Result.Success(item.Clone()), true);
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 取出項目並確認它還在待審狀態。
    /// Fetches an item and checks that it is still pending.
    /// </summary>
    /// <param name="id">項目識別碼。The item identifier.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>待審中的項目。The pending item.</returns>
    private async Task<Result<LineMcpOutboxItem>> RequirePendingAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var item = await _store.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (item is null)
        {
            return NotFound(id);
        }

        return item.Status == LineMcpOutboxStatus.PendingReview
            ? Result.Success(item)
            : InvalidStatus(id, item.Status);
    }

    /// <summary>
    /// 依項目種類呼叫對應的 Messaging API。
    /// Calls the Messaging API that goes with the item's kind.
    /// </summary>
    /// <param name="item">項目。The item.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>送出的結果。The send's result.</returns>
    private async Task<Result> SendAsync(LineMcpOutboxItem item, CancellationToken cancellationToken)
    {
        JsonDocument payload;
        try
        {
            payload = JsonDocument.Parse(item.PayloadJson);
        }
        catch (JsonException exception)
        {
            var error = Error.Validation(
                LineErrorCodes.InvalidJson,
                "待發項目的內容無法解析。The outbox item's payload could not be parsed.");
            return Result.Failure(error with { Exception = exception });
        }

        using (payload)
        {
            var root = payload.RootElement;

            return item.Kind switch
            {
                LineMcpOutboxKind.Push => await SendPushAsync(root, cancellationToken).ConfigureAwait(false),
                LineMcpOutboxKind.Multicast => await SendMulticastAsync(root, cancellationToken).ConfigureAwait(false),
                LineMcpOutboxKind.Broadcast => await _messaging
                    .BroadcastRawJsonAsync(ReadRaw(root, "messages"), ReadPushOptions(root), cancellationToken)
                    .ConfigureAwait(false),
                LineMcpOutboxKind.LiffCreate => await CreateLiffAppAsync(root, cancellationToken).ConfigureAwait(false),
                LineMcpOutboxKind.LiffDelete => await LineMcpLiff
                    .DeleteAsync(_liff, ReadString(root, "liffId"), _logger, cancellationToken)
                    .ConfigureAwait(false),
                _ => await ReplaceRichMenuAsync(root, cancellationToken).ConfigureAwait(false),
            };
        }
    }

    /// <summary>
    /// 送出推播。
    /// Sends a push.
    /// </summary>
    /// <param name="root">內容的根物件。The payload's root object.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>送出的結果。The send's result.</returns>
    /// <remarks>
    /// 推播的回應帶有已送出訊息的清單,但這裡不留 —— 待發項目要記的是「送出去了沒有」,
    /// 而訊息識別碼在這條路徑上沒有後續用途。
    /// A push answers with the list of messages it sent, which is not kept here: what an outbox item records is
    /// whether it went out, and the message identifiers have no further use on this path.
    /// </remarks>
    private async Task<Result> SendPushAsync(JsonElement root, CancellationToken cancellationToken)
    {
        var pushed = await _messaging
            .PushRawJsonAsync(ReadString(root, "to"), ReadRaw(root, "messages"), ReadPushOptions(root), cancellationToken)
            .ConfigureAwait(false);

        return pushed.ToResult();
    }

    /// <summary>
    /// 送出群發。
    /// Sends a multicast.
    /// </summary>
    /// <param name="root">內容的根物件。The payload's root object.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>送出的結果。The send's result.</returns>
    /// <remarks>
    /// 群發沒有 raw JSON 版本,所以這裡先把訊息 JSON 轉成 <c>RawMessage</c> 再送。
    /// There is no raw JSON form of multicast, so the message JSON is turned into <c>RawMessage</c> objects first.
    /// </remarks>
    private async Task<Result> SendMulticastAsync(JsonElement root, CancellationToken cancellationToken)
    {
        var userIds = new List<string>();
        if (root.TryGetProperty("userIds", out var ids) && ids.ValueKind == JsonValueKind.Array)
        {
            foreach (var id in ids.EnumerateArray())
            {
                if (id.ValueKind == JsonValueKind.String && id.GetString() is { } value)
                {
                    userIds.Add(value);
                }
            }
        }

        var messages = LineMcpMessages.Parse(ReadRaw(root, "messages"));
        return messages.IsFailure
            ? messages.ToResult()
            : await _messaging.MulticastAsync(userIds, messages.GetValueOrThrow(), ReadPushOptions(root), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 建立 LIFF 應用程式。
    /// Creates a LIFF app.
    /// </summary>
    /// <param name="root">內容的根物件。The payload's root object.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>建立的結果。The creation's result.</returns>
    private async Task<Result> CreateLiffAppAsync(JsonElement root, CancellationToken cancellationToken)
    {
        var app = LineMcpLiff.ParseCreate(
            ReadString(root, "viewType"),
            ReadString(root, "url"),
            ReadString(root, "description"),
            ReadString(root, "botPrompt"));
        if (app.IsFailure)
        {
            return app.ToResult();
        }

        var created = await LineMcpLiff.CreateAsync(_liff, app.GetValueOrThrow(), _logger, cancellationToken).ConfigureAwait(false);
        return created.ToResult();
    }

    /// <summary>
    /// 抓圖並替換圖文選單。
    /// Fetches the image and replaces the rich menu.
    /// </summary>
    /// <param name="root">內容的根物件。The payload's root object.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>替換的結果。The replacement's result.</returns>
    private async Task<Result> ReplaceRichMenuAsync(JsonElement root, CancellationToken cancellationToken)
    {
        if (!root.TryGetProperty("menu", out var menuElement) || menuElement.ValueKind != JsonValueKind.Object)
        {
            return Error.Validation(
                LineErrorCodes.InvalidJson,
                "待發項目缺少 menu 物件。The outbox item has no menu object.");
        }

        var parsed = LineMcpRichMenu.Parse(menuElement);
        if (parsed.IsFailure)
        {
            return parsed.ToResult();
        }

        var menu = parsed.GetValueOrThrow();

        var image = await FetchImageAsync(ReadString(root, "imageUrl"), cancellationToken).ConfigureAwait(false);
        if (image.IsFailure)
        {
            return image.ToResult();
        }

        var (bytes, contentType) = image.GetValueOrThrow();
        var options = new LineRichMenuReplaceOptions
        {
            SetAsDefault = root.TryGetProperty("setAsDefault", out var setAsDefault) && setAsDefault.ValueKind == JsonValueKind.True,
            OldRichMenuId = NullIfEmpty(ReadString(root, "oldRichMenuId")),
            AliasId = NullIfEmpty(ReadString(root, "aliasId")),
        };

        var replaced = await _messaging
            .ReplaceRichMenuAsync(menu, bytes, contentType, options, cancellationToken)
            .ConfigureAwait(false);

        return replaced.ToResult();
    }

    /// <summary>
    /// 抓取圖文選單圖片。
    /// Fetches a rich menu image.
    /// </summary>
    /// <param name="imageUrl">圖片位址。The image's address.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>圖片位元組與其型別。The image bytes and their type.</returns>
    /// <remarks>
    /// 三道檢查缺一不可:位址必須是絕對的 http / https(擋掉 <c>file://</c> 這類本機協定)、
    /// 型別必須是 JPEG 或 PNG、大小不得超過 1 MB。位址是外部 AI 給的,
    /// 這是整個套件裡唯一一條目的地不由自己決定的請求。
    /// All three checks matter: the address must be absolute http or https, which keeps schemes like
    /// <c>file://</c> out; the type must be JPEG or PNG; and the size must stay under 1 MB. The address comes
    /// from an outside AI, and this is the one request in the package whose destination is not its own.
    /// </remarks>
    private async Task<Result<(byte[] Bytes, string ContentType)>> FetchImageAsync(string imageUrl, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return Error.Validation(
                LineErrorCodes.McpImageFetchFailed,
                "圖片位址必須是絕對的 http 或 https 網址。The image address must be an absolute http or https URL.");
        }

        var client = _httpClientFactory.CreateClient(LineMcpHttpClientNames.ImageFetch);

        using var response = await client
            .GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return Error.Validation(
                LineErrorCodes.McpImageFetchFailed,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"抓取圖片失敗,狀態碼 {(int)response.StatusCode}。Fetching the image failed with status {(int)response.StatusCode}."));
        }

        var contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
        if (!AllowedImageTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
        {
            return Error.Validation(
                LineErrorCodes.McpImageFetchFailed,
                $"圖片型別必須是 image/jpeg 或 image/png,目前是「{contentType}」。The image type must be image/jpeg or image/png; it is \"{contentType}\".");
        }

        // 先看宣告的長度。伺服器誠實時,超大的檔案一個位元組都不用讀就能擋掉。
        // The declared length is checked first: when the server is honest, an oversized file is refused without
        // reading a byte of it.
        if (response.Content.Headers.ContentLength is { } declared && declared > MaxImageBytes)
        {
            return TooLarge(declared);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

        // 再看實際讀到的長度。Content-Length 可以是錯的、也可以根本沒有(分塊傳輸),
        // 只信標頭等於沒有上限。
        // And then the length actually read: Content-Length can be wrong, or absent altogether under chunked
        // transfer, and trusting the header alone is the same as having no cap.
        return bytes.Length > MaxImageBytes
            ? TooLarge(bytes.Length)
            : Result.Success((bytes, contentType));
    }

    /// <summary>
    /// 「圖片太大」的失敗。
    /// The "image is too large" failure.
    /// </summary>
    /// <param name="size">實際大小。The actual size.</param>
    /// <returns>失敗。The failure.</returns>
    private static Error TooLarge(long size) => Error.Validation(
        LineErrorCodes.McpImageFetchFailed,
        string.Create(
            CultureInfo.InvariantCulture,
            $"圖片大小為 {size} 位元組,超過上限 {MaxImageBytes} 位元組。The image is {size} bytes, over the {MaxImageBytes}-byte cap."));

    /// <summary>
    /// 讀一個字串欄位,沒有時回空字串。
    /// Reads a string field, or an empty string when it is absent.
    /// </summary>
    /// <param name="root">根物件。The root object.</param>
    /// <param name="name">欄位名。The field name.</param>
    /// <returns>欄位值。The value.</returns>
    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    /// <summary>
    /// 讀一個欄位的原始 JSON,沒有時回空陣列。
    /// Reads a field's raw JSON, or an empty array when it is absent.
    /// </summary>
    /// <param name="root">根物件。The root object.</param>
    /// <param name="name">欄位名。The field name.</param>
    /// <returns>原始 JSON。The raw JSON.</returns>
    private static string ReadRaw(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.GetRawText() : "[]";

    /// <summary>
    /// 從待發內容讀出送出選項;沒有統計單位時為 <see langword="null"/>。
    /// Reads the send options from the payload, or <see langword="null"/> when there is no aggregation unit.
    /// </summary>
    /// <param name="root">根物件。The root object.</param>
    /// <returns>送出選項。The send options.</returns>
    private static LinePushOptions? ReadPushOptions(JsonElement root) =>
        LineMcpAggregationUnit.ToOptions(NullIfEmpty(ReadString(root, LineMcpAggregationUnit.PayloadField)));

    /// <summary>
    /// 空字串轉 <see langword="null"/>。
    /// Turns an empty string into <see langword="null"/>.
    /// </summary>
    /// <param name="value">字串。The string.</param>
    /// <returns>有內容時為原值。The original value when it has content.</returns>
    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
