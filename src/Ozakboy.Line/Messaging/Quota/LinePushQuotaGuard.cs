using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ozakboy.Core.Abstractions;
using Ozakboy.Line.Storage;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 推播額度守門員的實作。請註冊為 singleton:並行保護靠實例層級的鎖。
/// The push quota guard implementation. Register it as a singleton: concurrency protection rests on an
/// instance-level lock.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="TryReserveAsync"/>、<see cref="CommitAsync(LinePushReservation, bool, CancellationToken)"/> 與
/// <see cref="GetStatusAsync"/> 的帳本讀寫都在同一把主鎖內執行,「算剩餘 → 寫預留」不可分割,所以並行請求不會超賣。
/// 會花時間又與帳本狀態無關的兩件事放在主鎖<b>之外</b>:查 LINE 額度(另有一把刷新鎖,同一時間只有一個請求去查,
/// 其餘等它的結果)與每人上限政策(<see cref="ILinePushRecipientPolicy"/>)。因此 LINE 回應再慢,也不會卡住別人的提交。
/// The ledger reads and writes of <see cref="TryReserveAsync"/>,
/// <see cref="CommitAsync(LinePushReservation, bool, CancellationToken)"/> and <see cref="GetStatusAsync"/> all run
/// inside one main lock, so "work out the remainder, then write the reservation" is indivisible and concurrent
/// requests cannot oversell. Two slow things that do not depend on the ledger state run <b>outside</b> the main
/// lock: the LINE quota lookup (guarded by its own refresh lock, so only one request asks while the rest wait for
/// its answer) and the per-person cap policy (<see cref="ILinePushRecipientPolicy"/>). However slow LINE is, it
/// therefore never stalls anyone else's commit.
/// </para>
/// <para>
/// 這把鎖只保護同一個行程內的並行;多台機器共用同一個帳本時需要宿主自己的分散式保護。
/// The lock protects concurrency within one process only; several machines sharing one ledger need the host's
/// own distributed protection.
/// </para>
/// </remarks>
public sealed partial class LinePushQuotaGuard : ILinePushQuotaGuard, IDisposable
{
    /// <summary>LINE 查詢失敗後,最短多久才再打一次。The shortest wait before asking LINE again after a failure.</summary>
    private static readonly TimeSpan FailureRetryInterval = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly ILinePushLedgerStore _ledger;
    private readonly ILineMessagingClient? _messaging;
    private readonly LinePushQuotaOptions _options;
    private readonly ILinePushRecipientPolicy? _policy;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;

    // 快照與失敗冷卻由刷新鎖寫入、主鎖內讀取:都是不可變 record,以 volatile 參考替換,讀的人永遠看到完整的一份。
    // The snapshot and the failure cooldown are written under the refresh lock and read under the main lock: both
    // are immutable records replaced through a volatile reference, so a reader always sees a whole one.
    private volatile LineQuotaSnapshot? _snapshot;
    private volatile LineLookupFailure? _lastFailure;
    private string? _purgedForMonth;
    private int _notConfiguredLogged;

    /// <summary>
    /// 建立守門員。
    /// Creates the guard.
    /// </summary>
    /// <param name="ledger">帳本儲存體。The ledger store.</param>
    /// <param name="messaging">
    /// 查額度用的 Messaging 用戶端;為 <see langword="null"/> 時視為每次 LINE 查詢都失敗(絕不改用別的帳號)。
    /// The Messaging client that looks the quota up; <see langword="null"/> counts as every LINE lookup failing
    /// (another account is never used instead).
    /// </param>
    /// <param name="options">設定;建構時複製一份,之後修改原物件不影響守門員。The options; copied at construction, so changing the original afterwards does not affect the guard.</param>
    /// <param name="recipientPolicy">每人上限政策;<see langword="null"/> 為無上限。The per-person cap policy, or <see langword="null"/> for no cap.</param>
    /// <param name="clock">時間來源;<see langword="null"/> 用系統時鐘。The time source, or <see langword="null"/> for the system clock.</param>
    /// <param name="logger">記錄器。The logger.</param>
    /// <exception cref="InvalidOperationException">設定不合理時擲出。Thrown when the options do not make sense.</exception>
    public LinePushQuotaGuard(
        ILinePushLedgerStore ledger,
        ILineMessagingClient? messaging,
        LinePushQuotaOptions options,
        ILinePushRecipientPolicy? recipientPolicy = null,
        TimeProvider? clock = null,
        ILogger<LinePushQuotaGuard>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(options);

        options.EnsureValid();

        _ledger = ledger;
        _messaging = messaging;
        _options = options.Clone();
        _policy = recipientPolicy;
        _clock = clock ?? TimeProvider.System;
        _logger = logger is null ? NullLogger.Instance : logger;
    }

    /// <summary>
    /// 釋放內部的鎖(帳本儲存體由容器各自釋放)。
    /// Releases the internal locks (the ledger store is released by the container on its own).
    /// </summary>
    public void Dispose()
    {
        _gate.Dispose();
        _refreshGate.Dispose();
    }

    /// <inheritdoc />
    public async Task<Result<LinePushQuotaDecision>> TryReserveAsync(
        LinePushReservationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = request.Validate();
        if (invalid is not null)
        {
            return Result.Failure<LinePushQuotaDecision>(invalid);
        }

        // 鎖外的兩件事:問每人上限政策(與帳本狀態無關)、必要時向 LINE 取額度。政策擲例外就讓例外往外丟。
        // Two things outside the lock: asking the per-person cap policy (independent of the ledger state) and, when
        // needed, fetching the quota from LINE. A policy that throws lets its exception propagate.
        var caps = await GetRecipientCapsAsync(request, cancellationToken).ConfigureAwait(false);
        var confirmed = await RefreshLineAsync(cancellationToken).ConfigureAwait(false);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.GetUtcNow();
            var prepared = await PrepareAsync(now, confirmed, cancellationToken).ConfigureAwait(false);
            if (prepared.IsFailure)
            {
                return Result.Failure<LinePushQuotaDecision>(prepared.Error!);
            }

            var state = prepared.GetValueOrThrow();

            // 第一關:每位收件人的每月上限。分級 1 豁免,連政策都不必問。
            // First gate: each recipient's monthly cap. Tier 1 is exempt, so the policy need not even be asked.
            var allowed = new List<string>();
            var rejected = new List<LinePushRecipientRejection>();
            if (request.PerRecipient)
            {
                var capResult = await ApplyRecipientCapsAsync(request, caps, state.MonthKey, allowed, rejected, cancellationToken)
                    .ConfigureAwait(false);
                if (capResult is not null)
                {
                    return Result.Failure<LinePushQuotaDecision>(capResult);
                }

                if (allowed.Count == 0)
                {
                    Log.Denied(_logger, LinePushDenialReasons.RecipientCap, request.Tier, request.Category, request.RecipientKeys.Count);
                    return Result.Success(Denied(LinePushDenialReasons.RecipientCap, rejected, state.Status));
                }
            }

            var cost = request.PerRecipient ? allowed.Count : request.Cost;

            // 第二關:全站額度與分級保留線。
            // Second gate: the site-wide quota and the tier reserve lines.
            var reason = CheckSiteQuota(state.Status, request.Tier, cost);
            if (reason is not null)
            {
                Log.Denied(_logger, reason, request.Tier, request.Category, request.PerRecipient ? allowed.Count : 0);
                return Result.Success(Denied(reason, rejected, state.Status));
            }

            var entries = BuildEntries(request, allowed, state.MonthKey, now);
            var added = await _ledger.AddAsync(entries, cancellationToken).ConfigureAwait(false);
            if (added.IsFailure)
            {
                Log.LedgerFault(_logger, added.Error!.Code);
                return Result.Failure<LinePushQuotaDecision>(added.Error);
            }

            var reservation = new LinePushReservation
            {
                EntryIds = entries.Select(entry => entry.Id).ToList(),
                RecipientKeys = allowed,
                Cost = cost,
                Tier = request.Tier,
                Category = request.Category,
                MonthKey = state.MonthKey,
                ExpiresAt = now + _options.ReservationTimeout,
            };

            return Result.Success(new LinePushQuotaDecision
            {
                IsAllowed = true,
                Reservation = reservation,
                AllowedRecipients = allowed,
                RejectedRecipients = rejected,
                Quota = state.Status,
            });
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<Result> CommitAsync(
        LinePushReservation reservation,
        bool succeeded,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reservation);

        return await CommitCoreAsync(
            reservation,
            mine => succeeded
                ? (mine.Where(entry => !IsStatus(entry, LinePushLedgerStatuses.Sent)).Select(entry => entry.Id).ToList(), [])
                : ([], mine.Where(entry => IsStatus(entry, LinePushLedgerStatuses.Reserved)).Select(entry => entry.Id).ToList()),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> CommitAsync(
        LinePushReservation reservation,
        IReadOnlyCollection<string> sentRecipientKeys,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(sentRecipientKeys);

        if (reservation.RecipientKeys.Count == 0)
        {
            return Result.Failure(Error.Validation(
                LineErrorCodes.InvalidPushQuotaRequest,
                "沒有收件人鍵的預留(broadcast / narrowcast)不能部分提交。A reservation without recipient keys (broadcast or narrowcast) cannot be partially committed."));
        }

        var sent = new HashSet<string>(sentRecipientKeys, StringComparer.Ordinal);

        return await CommitCoreAsync(
            reservation,
            mine => (
                mine.Where(entry => entry.RecipientKey is not null && sent.Contains(entry.RecipientKey)
                    && !IsStatus(entry, LinePushLedgerStatuses.Sent)).Select(entry => entry.Id).ToList(),
                mine.Where(entry => (entry.RecipientKey is null || !sent.Contains(entry.RecipientKey))
                    && IsStatus(entry, LinePushLedgerStatuses.Reserved)).Select(entry => entry.Id).ToList()),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<LinePushQuotaStatus>> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var confirmed = await RefreshLineAsync(cancellationToken).ConfigureAwait(false);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var prepared = await PrepareAsync(_clock.GetUtcNow(), confirmed, cancellationToken).ConfigureAwait(false);
            return prepared.IsFailure
                ? Result.Failure<LinePushQuotaStatus>(prepared.Error!)
                : Result.Success(prepared.GetValueOrThrow().Status);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<Result<long>> GetRecipientSentCountAsync(
        string recipientKey,
        string? monthKey = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(recipientKey))
        {
            return Result.Failure<long>(Error.Validation(
                LineErrorCodes.InvalidPushQuotaRequest,
                "收件人鍵不可為空白。The recipient key must not be blank."));
        }

        if (monthKey is not null && !LinePushQuotaMonth.IsValid(monthKey))
        {
            return Result.Failure<long>(Error.Validation(
                LineErrorCodes.InvalidPushQuotaRequest,
                "月份鍵格式必須是 yyyy-MM。The month key must be in yyyy-MM format."));
        }

        var month = monthKey ?? LinePushQuotaMonth.Of(_clock.GetUtcNow());
        var usage = await _ledger.GetRecipientUsageAsync([recipientKey], month, includeReserved: false, cancellationToken)
            .ConfigureAwait(false);
        if (usage.IsFailure)
        {
            Log.LedgerFault(_logger, usage.Error!.Code);
            return Result.Failure<long>(usage.Error);
        }

        return Result.Success(usage.GetValueOrThrow().TryGetValue(recipientKey, out var count) ? count : 0L);
    }

    private static bool IsStatus(LinePushLedgerEntry entry, string status) =>
        string.Equals(entry.Status, status, StringComparison.Ordinal);

    private static LinePushQuotaDecision Denied(
        string reason,
        IReadOnlyList<LinePushRecipientRejection> rejected,
        LinePushQuotaStatus status) =>
        new()
        {
            IsAllowed = false,
            DenialReason = reason,
            RejectedRecipients = rejected,
            Quota = status,
        };

    private static List<LinePushLedgerEntry> BuildEntries(
        LinePushReservationRequest request,
        List<string> allowed,
        string monthKey,
        DateTimeOffset now)
    {
        LinePushLedgerEntry Create(string? recipientKey, long cost) => new()
        {
            Id = LineStoreIds.New(),
            RecipientKey = recipientKey,
            Category = request.Category,
            Tier = request.Tier,
            Cost = cost,
            MonthKey = monthKey,
            Status = LinePushLedgerStatuses.Reserved,
            CreatedAt = now,
            UpdatedAt = now,
        };

        return request.PerRecipient
            ? allowed.Select(key => Create(key, 1)).ToList()
            : [Create(null, request.Cost)];
    }

    /// <summary>
    /// 全站檢查;放行回 <see langword="null"/>,拒絕回原因。
    /// The site-wide check: <see langword="null"/> to let through, the reason to refuse.
    /// </summary>
    /// <param name="status">預留之前的額度狀態。The quota status before this reservation.</param>
    /// <param name="tier">分級。The tier.</param>
    /// <param name="cost">成本。The cost.</param>
    /// <returns>拒絕原因或 <see langword="null"/>。The refusal reason or <see langword="null"/>.</returns>
    private string? CheckSiteQuota(LinePushQuotaStatus status, int tier, long cost)
    {
        if (string.Equals(status.Source, LinePushQuotaSources.Unknown, StringComparison.Ordinal))
        {
            return tier == 1 ? null : LinePushDenialReasons.QuotaUnknown;
        }

        if (string.Equals(status.Source, LinePushQuotaSources.Unlimited, StringComparison.Ordinal))
        {
            return null;
        }

        // 到這裡一定有總額。剩餘(已扣預留)不足成本一律先判耗盡;分級 2、3 再看「送出之後」的剩餘比例。
        // A total exists from here on. A remainder (reservations already deducted) below the cost is always
        // exhausted, judged first; tiers 2 and 3 then look at the remaining ratio after this send.
        var remaining = status.Remaining ?? 0;
        if (remaining < cost)
        {
            return LinePushDenialReasons.QuotaExhausted;
        }

        if (tier == 1)
        {
            return null;
        }

        var minimum = tier == 3 ? _options.Tier3MinRemainingRatio : _options.Tier2MinRemainingRatio;
        var total = status.Total ?? 0;
        var ratioAfter = total > 0 ? (double)(remaining - cost) / total : 0d;

        return ratioAfter < minimum ? LinePushDenialReasons.TierReserve : null;
    }

    /// <summary>
    /// 向政策取得各收件人的每月上限(不持有任何鎖)。分級 1、沒有政策或不逐人計算時回空字典。
    /// Asks the policy for each recipient's monthly cap (holding no lock). An empty dictionary for tier 1, without
    /// a policy or when the request is not counted per recipient.
    /// </summary>
    /// <param name="request">請求。The request.</param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>有上限的收件人鍵與其上限。The recipient keys that have a cap, with their caps.</returns>
    private async Task<Dictionary<string, int>> GetRecipientCapsAsync(
        LinePushReservationRequest request,
        CancellationToken cancellationToken)
    {
        var caps = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!request.PerRecipient || request.Tier == 1 || _policy is null)
        {
            return caps;
        }

        foreach (var key in request.RecipientKeys)
        {
            var cap = await _policy.GetMonthlyCapAsync(key, cancellationToken).ConfigureAwait(false);
            if (cap is int value)
            {
                caps[key] = value;
            }
        }

        return caps;
    }

    private async Task<Error?> ApplyRecipientCapsAsync(
        LinePushReservationRequest request,
        Dictionary<string, int> caps,
        string monthKey,
        List<string> allowed,
        List<LinePushRecipientRejection> rejected,
        CancellationToken cancellationToken)
    {
        if (caps.Count == 0)
        {
            allowed.AddRange(request.RecipientKeys);
            return null;
        }

        IReadOnlyDictionary<string, long> usage = new Dictionary<string, long>(StringComparer.Ordinal);
        if (caps.Count > 0)
        {
            // 已送 + 預留中都算,批次一次查完。
            // Sent plus reserved both count, fetched in one batch.
            var usageResult = await _ledger.GetRecipientUsageAsync(caps.Keys.ToList(), monthKey, includeReserved: true, cancellationToken)
                .ConfigureAwait(false);
            if (usageResult.IsFailure)
            {
                Log.LedgerFault(_logger, usageResult.Error!.Code);
                return usageResult.Error;
            }

            usage = usageResult.GetValueOrThrow();
        }

        foreach (var key in request.RecipientKeys)
        {
            // 帳本漏回某個鍵時視為 0 用量:上限 0 的人仍要被擋下,不能因為「查無資料」就放行。
            // A key the ledger left out counts as zero usage: someone with a cap of 0 must still be refused, not
            // let through because "no data came back".
            if (caps.TryGetValue(key, out var cap) && usage.GetValueOrDefault(key) >= cap)
            {
                rejected.Add(new LinePushRecipientRejection { RecipientKey = key, Reason = LinePushDenialReasons.RecipientCap });
            }
            else
            {
                allowed.Add(key);
            }
        }

        return null;
    }

    private async Task<Result> CommitCoreAsync(
        LinePushReservation reservation,
        Func<List<LinePushLedgerEntry>, (List<string> ToSent, List<string> ToReleased)> plan,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var listed = await _ledger.ListMonthAsync(reservation.MonthKey, cancellationToken).ConfigureAwait(false);
            if (listed.IsFailure)
            {
                Log.LedgerFault(_logger, listed.Error!.Code);
                return Result.Failure(listed.Error);
            }

            var ids = new HashSet<string>(reservation.EntryIds, StringComparer.Ordinal);
            var mine = listed.GetValueOrThrow().Where(entry => ids.Contains(entry.Id)).ToList();
            if (mine.Count == 0)
            {
                return Result.Failure(Error.NotFound(
                    LineErrorCodes.QuotaReservationNotFound,
                    "找不到這筆預留的帳本紀錄。The ledger records of this reservation cannot be found."));
            }

            var now = _clock.GetUtcNow();
            var (toSent, toReleased) = plan(mine);

            foreach (var (entryIds, status) in new[]
            {
                (toSent, LinePushLedgerStatuses.Sent),
                (toReleased, LinePushLedgerStatuses.Released),
            })
            {
                if (entryIds.Count == 0)
                {
                    continue;
                }

                var updated = await _ledger.UpdateStatusAsync(entryIds, status, now, cancellationToken).ConfigureAwait(false);
                if (updated.IsFailure)
                {
                    Log.LedgerFault(_logger, updated.Error!.Code);
                    return Result.Failure(updated.Error);
                }
            }

            return Result.Success();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 備妥一次判決所需的一切:釋放逾時預留、讀帳本、決定額度基準。必須在持有鎖時呼叫。
    /// Gets everything a decision needs: releases timed-out reservations, reads the ledger and settles the quota
    /// basis. Must be called while holding the lock.
    /// </summary>
    /// <param name="now">現在。Now.</param>
    /// <param name="confirmed">
    /// 本次請求在鎖外確認過仍新鮮的快照;同月份就直接當新鮮用,不用本次的 <paramref name="now"/> 重判快取時間。
    /// The snapshot this request confirmed as fresh outside the lock; for the same month it is used as fresh without
    /// re-judging the cache period against this call's <paramref name="now"/>.
    /// </param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>備妥的狀態,或帳本故障。The prepared state, or a ledger fault.</returns>
    private async Task<Result<PreparedState>> PrepareAsync(
        DateTimeOffset now,
        LineQuotaSnapshot? confirmed,
        CancellationToken cancellationToken)
    {
        var monthKey = LinePushQuotaMonth.Of(now);

        // 預留逾時自動釋放:CreatedAt ≤ now − timeout 即釋放。
        // Timed-out reservations are released: anything created at or before now minus the timeout.
        var released = await _ledger.ReleaseExpiredAsync(now - _options.ReservationTimeout, now, cancellationToken)
            .ConfigureAwait(false);
        if (released.IsFailure)
        {
            Log.LedgerFault(_logger, released.Error!.Code);
            return Result.Failure<PreparedState>(released.Error);
        }

        // 自動清除是選用的(預設不清):帳本可能是宿主自己的資料庫,套件不得預設刪宿主的資料。
        // 有設定時,每個月份第一次進來才清掉保留範圍之前的紀錄,免得 JSON 檔無限成長。
        // Auto-purge is opt-in (off by default): the ledger may be the host's own database and the package must not
        // delete host data by default. When configured, the first time each month comes through, records before the
        // retention window are dropped, so a JSON file does not grow without bound.
        if (_options.AutoPurgeKeepMonths is int keepMonths
            && !string.Equals(_purgedForMonth, monthKey, StringComparison.Ordinal))
        {
            // 清除失敗只記警告、不擋判決:清不掉舊紀錄不影響本月的帳,不該因此讓推播全停;下次判決會再試。
            // 截止月份 = 本月往前 keepMonths − 1 個月(keepMonths ≥ 1),所以清除永遠不會碰到本月。
            // A failed purge is only logged as a warning and never blocks the verdict: old records that could not be
            // dropped do not affect this month's books, so pushing should not stop for it; the next decision tries
            // again. The cutoff is keepMonths − 1 months before this one (keepMonths ≥ 1), so a purge never touches
            // the current month.
            var purged = await _ledger.PurgeBeforeAsync(LinePushQuotaMonth.MonthsBefore(now, keepMonths - 1), cancellationToken).ConfigureAwait(false);
            if (purged.IsFailure)
            {
                Log.PurgeFailed(_logger, purged.Error!.Code);
            }
            else
            {
                _purgedForMonth = monthKey;
            }
        }

        var listed = await _ledger.ListMonthAsync(monthKey, cancellationToken).ConfigureAwait(false);
        if (listed.IsFailure)
        {
            Log.LedgerFault(_logger, listed.Error!.Code);
            return Result.Failure<PreparedState>(listed.Error);
        }

        var entries = listed.GetValueOrThrow();

        // 只讀現有快照(刷新在鎖外已做過);過期或換月就當作沒有新鮮數字。
        // Only the existing snapshot is read (the refresh already ran outside the lock); an expired or
        // wrong-month one counts as having no fresh figures.
        var current = _snapshot;
        var fresh = confirmed is not null && string.Equals(confirmed.MonthKey, monthKey, StringComparison.Ordinal)
            ? confirmed
            : IsFresh(current, now, monthKey) ? current : null;
        var reserved = SumCost(entries.Where(entry => IsStatus(entry, LinePushLedgerStatuses.Reserved)));
        var sent = entries.Where(entry => IsStatus(entry, LinePushLedgerStatuses.Sent)).ToList();
        var sentTotal = SumCost(sent);

        string source;
        long? total;
        long used;
        DateTimeOffset? fetchedAt = null;

        if (fresh is not null)
        {
            fetchedAt = fresh.FetchedAt;
            if (fresh.Total is long lineTotal)
            {
                (source, total, used) = (LinePushQuotaSources.Line, lineTotal, UsedFromLine(fresh, sent));
            }
            else if (_options.MonthlyBudget is long budget)
            {
                (source, total, used) = (LinePushQuotaSources.LocalBudget, budget, sentTotal);
            }
            else
            {
                (source, total, used) = (LinePushQuotaSources.Unlimited, null, sentTotal);
            }
        }
        else if (_options.MonthlyBudget is long fallbackBudget)
        {
            (source, total, used) = (LinePushQuotaSources.LocalBudget, fallbackBudget, sentTotal);
        }
        else if (current is { Total: not null } old
            && string.Equals(old.MonthKey, monthKey, StringComparison.Ordinal)
            && now - old.FetchedAt <= _options.SnapshotMaxAge)
        {
            fetchedAt = old.FetchedAt;
            (source, total, used) = (LinePushQuotaSources.LineSnapshot, old.Total, UsedFromLine(old, sent));
        }
        else
        {
            (source, total, used) = (LinePushQuotaSources.Unknown, null, sentTotal);
        }

        // 已用 + 預留用飽和加法,免得異常大的帳本數字讓減法溢位。
        // Used plus reserved uses saturating addition, so an abnormally large ledger figure cannot overflow the subtraction.
        var spent = Math.Max(0L, SaturatingAdd(used, reserved));
        long? remaining = total is null ? null : (spent >= total.Value ? 0L : total.Value - spent);
        double? ratio = total is null ? null : (total.Value > 0 ? (double)remaining!.Value / total.Value : 0d);

        return Result.Success(new PreparedState(
            monthKey,
            new LinePushQuotaStatus
            {
                MonthKey = monthKey,
                Source = source,
                Total = total,
                Used = used,
                Reserved = reserved,
                Remaining = remaining,
                RemainingRatio = ratio,
                LineFetchedAt = fetchedAt,
            }));
    }

    /// <summary>
    /// LINE 的已用量加上快照之後才送出、LINE 數字還沒算到的部分。
    /// LINE's used amount plus what was sent after the snapshot, which LINE's figure has not counted yet.
    /// </summary>
    private static long UsedFromLine(LineQuotaSnapshot snapshot, List<LinePushLedgerEntry> sent) =>
        SaturatingAdd(snapshot.Consumption, SumCost(sent.Where(entry => entry.UpdatedAt > snapshot.FetchedAt)));

    /// <summary>
    /// 加總成本,溢位時飽和在 <see cref="long.MaxValue"/>(帳本是宿主的資料,不能因為數字異常就擲例外)。
    /// Sums costs, saturating at <see cref="long.MaxValue"/> on overflow (the ledger is host data and an odd figure
    /// must not throw).
    /// </summary>
    private static long SumCost(IEnumerable<LinePushLedgerEntry> entries)
    {
        var total = 0L;
        foreach (var entry in entries)
        {
            total = SaturatingAdd(total, entry.Cost);
        }

        return total;
    }

    private static long SaturatingAdd(long left, long right)
    {
        if (right > 0 && left > long.MaxValue - right)
        {
            return long.MaxValue;
        }

        if (right < 0 && left < long.MinValue - right)
        {
            return long.MinValue;
        }

        return left + right;
    }

    /// <summary>
    /// 快照是否仍可當新鮮數字用:同月份、年齡在快取時間內。時鐘倒退(現在早於取得時間)視為過期。
    /// Whether a snapshot still counts as fresh: same month and younger than the cache period. A clock that went
    /// backwards (now earlier than the fetch time) counts as expired.
    /// </summary>
    private bool IsFresh(LineQuotaSnapshot? snapshot, DateTimeOffset now, string monthKey) =>
        snapshot is not null
        && string.Equals(snapshot.MonthKey, monthKey, StringComparison.Ordinal)
        && now >= snapshot.FetchedAt
        && now - snapshot.FetchedAt < _options.CacheDuration;

    /// <summary>
    /// 是否還在失敗冷卻內:失敗後 1 分鐘(或 CacheDuration 更短時以它為準)不重試。時鐘倒退視為冷卻已過。
    /// Whether the failure cooldown is still running: no retry within one minute of a failure (or within
    /// CacheDuration when that is shorter). A clock that went backwards counts as the cooldown being over.
    /// </summary>
    private bool InCooldown(LineLookupFailure? failure, DateTimeOffset now, string monthKey)
    {
        var retryInterval = _options.CacheDuration < FailureRetryInterval ? _options.CacheDuration : FailureRetryInterval;
        return failure is not null
            && string.Equals(failure.MonthKey, monthKey, StringComparison.Ordinal)
            && now >= failure.At
            && now - failure.At < retryInterval;
    }

    /// <summary>
    /// 必要時重新向 LINE 取額度(不持有主鎖)。快照過期、又不在失敗冷卻內才查;同一時間只有一個請求在查,
    /// 取得刷新鎖後再確認一次(double-check),別人剛查完就直接用。
    /// Fetches the quota from LINE again when needed (holding no main lock). It asks only when the snapshot has
    /// expired and no failure cooldown is running; only one request asks at a time, and after taking the refresh
    /// lock it checks once more (double-check), so a lookup someone else just finished is simply used.
    /// </summary>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>
    /// 本次請求確認過仍新鮮的快照(自己剛查到的,或刷新時確認仍新鮮的);沒有則為 null。主鎖內同月份就直接使用它,
    /// 不再用第二個「現在」重判 <c>CacheDuration</c>,免得刷新與進鎖之間剛好過期而退到預算。
    /// The snapshot this request confirmed as fresh (one it just fetched, or one verified fresh during the refresh),
    /// or null. Inside the main lock it is used as-is for the same month, without re-judging <c>CacheDuration</c>
    /// against a second "now", so an expiry between the refresh and taking the lock does not drop to the budget.
    /// </returns>
    private async Task<LineQuotaSnapshot?> RefreshLineAsync(CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        var monthKey = LinePushQuotaMonth.Of(now);
        if (!NeedsLookup(now, monthKey))
        {
            return FreshSnapshotOrNull(now, monthKey);
        }

        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            now = _clock.GetUtcNow();
            monthKey = LinePushQuotaMonth.Of(now);
            if (!NeedsLookup(now, monthKey))
            {
                return FreshSnapshotOrNull(now, monthKey);
            }

            await LookupLineAsync(now, monthKey, cancellationToken).ConfigureAwait(false);

            // 查詢成功時快照的取得時間就是這個 now,所以必為新鮮;失敗則沒有。
            // After a successful lookup the snapshot's fetch time is this very now, so it is fresh; a failure yields none.
            return FreshSnapshotOrNull(now, monthKey);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private LineQuotaSnapshot? FreshSnapshotOrNull(DateTimeOffset now, string monthKey)
    {
        var current = _snapshot;
        return IsFresh(current, now, monthKey) ? current : null;
    }

    private bool NeedsLookup(DateTimeOffset now, string monthKey) =>
        !IsFresh(_snapshot, now, monthKey) && !InCooldown(_lastFailure, now, monthKey);

    /// <summary>
    /// 向 LINE 查額度與用量,成功則換上新快照,失敗則記下失敗時間(冷卻用)。必須持有刷新鎖。
    /// Asks LINE for the quota and consumption: a success swaps in a new snapshot, a failure remembers when it
    /// happened (for the cooldown). The refresh lock must be held.
    /// </summary>
    private async Task LookupLineAsync(DateTimeOffset now, string monthKey, CancellationToken cancellationToken)
    {
        var errorCode = LineErrorCodes.NotConfigured;
        LineQuotaSnapshot? fetched = null;
        if (_messaging is not null)
        {
            var quota = await _messaging.GetQuotaAsync(cancellationToken).ConfigureAwait(false);
            if (quota.IsFailure)
            {
                errorCode = quota.Error!.Code;
            }
            else
            {
                var consumption = await _messaging.GetQuotaConsumptionAsync(cancellationToken).ConfigureAwait(false);
                if (consumption.IsFailure)
                {
                    errorCode = consumption.Error!.Code;
                }
                else
                {
                    var value = quota.GetValueOrThrow();
                    if (string.Equals(value.Type, "limited", StringComparison.Ordinal) && value.Value is >= 0)
                    {
                        fetched = new LineQuotaSnapshot(monthKey, now, value.Value, consumption.GetValueOrThrow());
                    }
                    else if (string.Equals(value.Type, "none", StringComparison.Ordinal))
                    {
                        fetched = new LineQuotaSnapshot(monthKey, now, null, consumption.GetValueOrThrow());
                    }
                    else
                    {
                        errorCode = LineErrorCodes.ApiInvalidResponse;
                    }
                }
            }
        }

        if (fetched is null)
        {
            _lastFailure = new LineLookupFailure(monthKey, now);

            // 沒設定(沒有用戶端或憑證空白)是永久狀態:只有第一次記警告,之後降為除錯,免得每分鐘洗版。
            // Not being configured (no client, or blank credentials) is a permanent state: only the first one is a
            // warning and the rest drop to debug, so the log is not flooded every minute.
            if (string.Equals(errorCode, LineErrorCodes.NotConfigured, StringComparison.Ordinal)
                && Interlocked.Exchange(ref _notConfiguredLogged, 1) == 1)
            {
                Log.LineLookupFailedRepeated(_logger, errorCode);
            }
            else
            {
                Log.LineLookupFailed(_logger, errorCode);
            }

            return;
        }

        _snapshot = fetched;
        _lastFailure = null;
    }

    /// <summary>
    /// 從 LINE 取得的額度快照;<c>Total</c> 為 <see langword="null"/> 表示 LINE 回不限量。
    /// A quota snapshot from LINE; a <see langword="null"/> <c>Total</c> means LINE answered unlimited.
    /// </summary>
    private sealed record LineQuotaSnapshot(string MonthKey, DateTimeOffset FetchedAt, long? Total, long Consumption);

    /// <summary>
    /// 一次 LINE 查詢失敗的紀錄(冷卻用)。
    /// The record of one failed LINE lookup (for the cooldown).
    /// </summary>
    private sealed record LineLookupFailure(string MonthKey, DateTimeOffset At);

    /// <summary>
    /// 一次判決所需的備妥狀態。
    /// The prepared state a decision needs.
    /// </summary>
    private sealed record PreparedState(string MonthKey, LinePushQuotaStatus Status);

    /// <summary>
    /// 記錄訊息的定義。不記 token、不記收件人鍵。
    /// The log message definitions. Neither tokens nor recipient keys are logged.
    /// </summary>
    private static partial class Log
    {
        /// <summary>
        /// 推播被拒絕。
        /// A push was refused.
        /// </summary>
        /// <param name="logger">記錄器。The logger.</param>
        /// <param name="reason">原因。The reason.</param>
        /// <param name="tier">分級。The tier.</param>
        /// <param name="category">類別。The category.</param>
        /// <param name="recipients">人數。The number of recipients.</param>
        [LoggerMessage(
            EventId = 2500,
            Level = LogLevel.Information,
            Message = "推播額度守門員拒絕:原因 {Reason}、分級 {Tier}、類別 {Category}、{Recipients} 人。The push quota guard refused: reason {Reason}, tier {Tier}, category {Category}, {Recipients} recipients.")]
        internal static partial void Denied(ILogger logger, string reason, int tier, string category, int recipients);

        /// <summary>
        /// 向 LINE 查額度失敗。
        /// Looking the quota up at LINE failed.
        /// </summary>
        /// <param name="logger">記錄器。The logger.</param>
        /// <param name="errorCode">錯誤代碼。The error code.</param>
        [LoggerMessage(
            EventId = 2501,
            Level = LogLevel.Warning,
            Message = "向 LINE 查詢推播額度失敗({ErrorCode}),改用預算或快照。Looking up the push quota at LINE failed ({ErrorCode}); a budget or a snapshot is used instead.")]
        internal static partial void LineLookupFailed(ILogger logger, string errorCode);

        /// <summary>
        /// 帳本故障。
        /// The ledger failed.
        /// </summary>
        /// <param name="logger">記錄器。The logger.</param>
        /// <param name="errorCode">錯誤代碼。The error code.</param>
        [LoggerMessage(
            EventId = 2502,
            Level = LogLevel.Error,
            Message = "推播額度帳本故障({ErrorCode}),不放行。The push quota ledger failed ({ErrorCode}); nothing is let through.")]
        internal static partial void LedgerFault(ILogger logger, string errorCode);

        /// <summary>
        /// 向 LINE 查額度失敗,且原因是「沒設定」(第一次以外的重複記錄,降為除錯)。
        /// Looking the quota up at LINE failed because nothing is configured (repeats after the first, at debug level).
        /// </summary>
        /// <param name="logger">記錄器。The logger.</param>
        /// <param name="errorCode">錯誤代碼。The error code.</param>
        [LoggerMessage(
            EventId = 2503,
            Level = LogLevel.Debug,
            Message = "向 LINE 查詢推播額度失敗({ErrorCode},未設定,重複記錄)。Looking up the push quota at LINE failed ({ErrorCode}; not configured, repeated).")]
        internal static partial void LineLookupFailedRepeated(ILogger logger, string errorCode);

        /// <summary>
        /// 自動清除舊帳本失敗(不影響判決)。
        /// Automatically purging the old ledger failed (the verdict is unaffected).
        /// </summary>
        /// <param name="logger">記錄器。The logger.</param>
        /// <param name="errorCode">錯誤代碼。The error code.</param>
        [LoggerMessage(
            EventId = 2504,
            Level = LogLevel.Warning,
            Message = "推播額度帳本自動清除失敗({ErrorCode}),略過、下次判決再試。Automatically purging the push quota ledger failed ({ErrorCode}); skipped and retried at the next decision.")]
        internal static partial void PurgeFailed(ILogger logger, string errorCode);
    }
}
