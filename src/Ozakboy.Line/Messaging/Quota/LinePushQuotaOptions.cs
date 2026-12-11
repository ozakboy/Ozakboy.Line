namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 推播額度守門員的設定。
/// Settings of the push quota guard.
/// </summary>
/// <remarks>
/// 守門員建構時會複製一份設定的值,之後再改這個物件不會影響已建立的守門員;
/// 透過 <c>AddLinePushQuotaGuard</c> 註冊時以<b>第一次註冊</b>為準(後續註冊因 TryAdd 而不生效)。
/// The guard copies the values when it is constructed, so changing this object afterwards does not affect a guard
/// that already exists; when registered through <c>AddLinePushQuotaGuard</c> the <b>first registration</b> wins
/// (later registrations have no effect because of TryAdd).
/// </remarks>
public sealed class LinePushQuotaOptions
{
    /// <summary>
    /// LINE 額度數字的快取時間;預設 10 分鐘。
    /// How long LINE's quota figures are cached; ten minutes by default.
    /// </summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// LINE 查詢失敗時,上一次成功快照可沿用多久;預設 1 小時。
    /// How long the last successful snapshot may be reused when a LINE lookup fails; one hour by default.
    /// </summary>
    public TimeSpan SnapshotMaxAge { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// 本地月預算(則數);<see langword="null"/> 為未設定。LINE 回不限量或查詢失敗時用它當總額。
    /// The local monthly budget in messages, or <see langword="null"/> when unset. It stands in as the total when
    /// LINE answers unlimited or the lookup fails. 查詢失敗時以預算為準,所以預算應設成不大於 LINE 實際的月額度。
    /// When the lookup fails the budget governs, so set it no larger than LINE's actual monthly quota.
    /// </summary>
    public long? MonthlyBudget { get; set; }

    /// <summary>
    /// 分級 3 需要的最低剩餘比例;預設 0.6(送出後剩餘剛好 60% 可送,低於不送)。
    /// The minimum remaining ratio tier 3 needs; 0.6 by default (exactly 60% left after sending may be sent, below it may not).
    /// </summary>
    /// <remarks>
    /// 比例看的是<b>送出之後</b>:<c>(剩餘 − 本次成本) / 總額 ≥ 此值</c>(剩餘已扣掉預留中的量)。
    /// 所以一次大量的分級 3 群發會被擋下,而不是先放行再把額度吃到保留線以下。
    /// The ratio is the one <b>after sending</b>: <c>(remaining − this cost) / total ≥ this value</c> (the remainder
    /// already excludes reservations). A large tier 3 bulk send is therefore refused rather than let through to eat
    /// the quota below the reserve line.
    /// </remarks>
    public double Tier3MinRemainingRatio { get; set; } = 0.6;

    /// <summary>
    /// 分級 2 需要的最低剩餘比例;預設 0.3(同樣看送出之後的比例)。
    /// The minimum remaining ratio tier 2 needs; 0.3 by default (also the ratio after sending).
    /// </summary>
    public double Tier2MinRemainingRatio { get; set; } = 0.3;

    /// <summary>
    /// 預留的逾時時間;預設 10 分鐘。過了之後未提交的預留自動釋放。
    /// The reservation timeout; ten minutes by default. An uncommitted reservation is released after it.
    /// </summary>
    public TimeSpan ReservationTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 自動清除舊帳本時保留幾個月(含本月);<see langword="null"/>(預設)為<b>不自動清除</b>。
    /// How many months of the ledger to keep, the current one included, when purging old records automatically;
    /// <see langword="null"/> (the default) means <b>no automatic purge</b>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 設 2 = 保留本月與上個月,刪除更早的;設 1 = 只保留本月。必須 ≥ 1,否則註冊期擲 <see cref="InvalidOperationException"/>。
    /// 清除在每個月份(日本時間)第一次用到守門員時執行一次,呼叫帳本的 <c>PurgeBeforeAsync</c>;清除失敗只記警告、不影響判決,下次再試。
    /// A value of 2 keeps this month and the previous one and deletes anything older; 1 keeps only this month. It must
    /// be at least 1, otherwise registration throws <see cref="InvalidOperationException"/>. The purge runs once the
    /// first time each month (Japan time) uses the guard and calls the ledger's <c>PurgeBeforeAsync</c>; a failed purge is only
    /// logged as a warning, leaves the verdict alone and is retried next time.
    /// </para>
    /// <para>
    /// 預設不清,因為帳本可能是宿主自己的資料庫(例如 EF 實作的 <see cref="ILinePushLedgerStore"/>),套件不得預設刪宿主資料。
    /// 使用 <see cref="UseJsonFile(string)"/> 的人可以開啟它,避免 JSON 檔無限成長。
    /// It is off by default because the ledger may be the host's own database (an EF-backed
    /// <see cref="ILinePushLedgerStore"/>, say) and the package must not delete host data by default. Users of
    /// <see cref="UseJsonFile(string)"/> can turn it on to keep the JSON file from growing without bound.
    /// </para>
    /// </remarks>
    public int? AutoPurgeKeepMonths { get; set; }

    /// <summary>
    /// 用哪個 channel 的 Messaging 用戶端查額度;<see langword="null"/> 或空字串為預設 channel。
    /// Which channel's Messaging client looks up the quota; <see langword="null"/> or empty is the default channel.
    /// </summary>
    public string? ChannelName { get; set; }

    /// <summary>
    /// JSON 檔帳本的路徑;<see langword="null"/> 時用記憶體帳本。
    /// The JSON ledger file path, or <see langword="null"/> for the in-memory ledger.
    /// </summary>
    public string? JsonFilePath { get; private set; }

    /// <summary>
    /// 帳本改用 JSON 檔。
    /// Switches the ledger to a JSON file.
    /// </summary>
    /// <param name="filePath">檔案路徑。The file path.</param>
    /// <returns>同一個設定物件。The same options object.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="filePath"/> 為 <see langword="null"/> 或空白時擲出。
    /// Thrown when <paramref name="filePath"/> is <see langword="null"/> or blank.
    /// </exception>
    public LinePushQuotaOptions UseJsonFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        JsonFilePath = filePath;
        return this;
    }

    /// <summary>
    /// 複製一份目前的值,讓守門員不受之後對原物件的修改影響。
    /// Copies the current values, so the guard is unaffected by later changes to the original object.
    /// </summary>
    /// <returns>複本。The copy.</returns>
    internal LinePushQuotaOptions Clone() => new()
    {
        CacheDuration = CacheDuration,
        SnapshotMaxAge = SnapshotMaxAge,
        MonthlyBudget = MonthlyBudget,
        Tier3MinRemainingRatio = Tier3MinRemainingRatio,
        Tier2MinRemainingRatio = Tier2MinRemainingRatio,
        ReservationTimeout = ReservationTimeout,
        AutoPurgeKeepMonths = AutoPurgeKeepMonths,
        ChannelName = ChannelName,
        JsonFilePath = JsonFilePath,
    };

    /// <summary>
    /// 檢查設定是否合理(註冊期呼叫)。
    /// Checks that the settings make sense (called at registration).
    /// </summary>
    /// <exception cref="InvalidOperationException">設定不合理時擲出。Thrown when the settings do not make sense.</exception>
    internal void EnsureValid()
    {
        if (!IsRatio(Tier3MinRemainingRatio) || !IsRatio(Tier2MinRemainingRatio))
        {
            throw new InvalidOperationException(
                "分級的最低剩餘比例必須在 0 到 1 之間。The tier minimum remaining ratios must be between 0 and 1.");
        }

        if (Tier3MinRemainingRatio < Tier2MinRemainingRatio)
        {
            throw new InvalidOperationException(
                "Tier3MinRemainingRatio 不可小於 Tier2MinRemainingRatio。Tier3MinRemainingRatio must not be less than Tier2MinRemainingRatio.");
        }

        if (CacheDuration <= TimeSpan.Zero || SnapshotMaxAge <= TimeSpan.Zero || ReservationTimeout <= TimeSpan.Zero)
        {
            throw new InvalidOperationException(
                "CacheDuration、SnapshotMaxAge 與 ReservationTimeout 都必須大於 0。CacheDuration, SnapshotMaxAge and ReservationTimeout must all be greater than zero.");
        }

        if (MonthlyBudget is <= 0)
        {
            throw new InvalidOperationException(
                "MonthlyBudget 若有設定必須大於 0。MonthlyBudget must be greater than zero when set.");
        }

        if (AutoPurgeKeepMonths is < 1)
        {
            throw new InvalidOperationException(
                "AutoPurgeKeepMonths 若有設定必須至少為 1。AutoPurgeKeepMonths must be at least 1 when set.");
        }
    }

    private static bool IsRatio(double value) => !double.IsNaN(value) && value >= 0 && value <= 1;
}
