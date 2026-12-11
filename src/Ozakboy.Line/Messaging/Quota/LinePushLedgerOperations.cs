namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 記憶體與 JSON 檔兩種帳本共用的清單操作,讓兩邊的語意不會各自漂移。
/// The list operations shared by the in-memory and the JSON file ledgers, so the two cannot drift apart.
/// </summary>
internal static class LinePushLedgerOperations
{
    /// <summary>
    /// 把指定識別碼的紀錄改成某狀態。
    /// Sets the records with the given ids to a status.
    /// </summary>
    /// <param name="items">清單(會被修改)。The list (modified).</param>
    /// <param name="entryIds">識別碼。The ids.</param>
    /// <param name="status">新狀態。The new status.</param>
    /// <param name="updatedAt">更新時間。The update time.</param>
    /// <returns>更新的筆數。The number updated.</returns>
    internal static int UpdateStatus(
        List<LinePushLedgerEntry> items,
        IReadOnlyCollection<string> entryIds,
        string status,
        DateTimeOffset updatedAt)
    {
        var ids = new HashSet<string>(entryIds, StringComparer.Ordinal);
        var count = 0;
        for (var index = 0; index < items.Count; index++)
        {
            if (ids.Contains(items[index].Id))
            {
                items[index] = items[index] with { Status = status, UpdatedAt = updatedAt };
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// 釋放逾時的預留。
    /// Releases the timed-out reservations.
    /// </summary>
    /// <param name="items">清單(會被修改)。The list (modified).</param>
    /// <param name="createdBefore">建立時間上界(含)。The inclusive upper bound of the creation time.</param>
    /// <param name="updatedAt">更新時間。The update time.</param>
    /// <returns>釋放的筆數。The number released.</returns>
    internal static int ReleaseExpired(List<LinePushLedgerEntry> items, DateTimeOffset createdBefore, DateTimeOffset updatedAt)
    {
        var count = 0;
        for (var index = 0; index < items.Count; index++)
        {
            var entry = items[index];
            if (string.Equals(entry.Status, LinePushLedgerStatuses.Reserved, StringComparison.Ordinal)
                && entry.CreatedAt <= createdBefore)
            {
                items[index] = entry with { Status = LinePushLedgerStatuses.Released, UpdatedAt = updatedAt };
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// 計算各收件人某月的成本合計。
    /// Totals each recipient's cost for a month.
    /// </summary>
    /// <param name="items">清單。The list.</param>
    /// <param name="recipientKeys">收件人鍵。The recipient keys.</param>
    /// <param name="monthKey">月份鍵。The month key.</param>
    /// <param name="includeReserved">是否含預留中。Whether reserved records count.</param>
    /// <returns>每個鍵一筆的合計。A total for every key.</returns>
    internal static Dictionary<string, long> RecipientUsage(
        IReadOnlyList<LinePushLedgerEntry> items,
        IReadOnlyCollection<string> recipientKeys,
        string monthKey,
        bool includeReserved)
    {
        var usage = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var key in recipientKeys)
        {
            usage[key] = 0;
        }

        foreach (var entry in items)
        {
            if (entry.RecipientKey is null
                || !string.Equals(entry.MonthKey, monthKey, StringComparison.Ordinal)
                || !usage.ContainsKey(entry.RecipientKey))
            {
                continue;
            }

            var counts = string.Equals(entry.Status, LinePushLedgerStatuses.Sent, StringComparison.Ordinal)
                || (includeReserved && string.Equals(entry.Status, LinePushLedgerStatuses.Reserved, StringComparison.Ordinal));
            if (counts)
            {
                usage[entry.RecipientKey] += entry.Cost;
            }
        }

        return usage;
    }

    /// <summary>
    /// 刪除月份鍵小於指定值的紀錄。
    /// Removes records whose month key is below the given one.
    /// </summary>
    /// <param name="items">清單(會被修改)。The list (modified).</param>
    /// <param name="monthKey">月份鍵(不含)。The month key (exclusive).</param>
    /// <returns>刪除的筆數。The number removed.</returns>
    internal static int PurgeBefore(List<LinePushLedgerEntry> items, string monthKey) =>
        items.RemoveAll(entry => string.CompareOrdinal(entry.MonthKey, monthKey) < 0);

    /// <summary>
    /// 取出某月份鍵的紀錄。
    /// Picks the records of a month key.
    /// </summary>
    /// <param name="items">清單。The list.</param>
    /// <param name="monthKey">月份鍵。The month key.</param>
    /// <returns>紀錄。The records.</returns>
    internal static List<LinePushLedgerEntry> Month(IReadOnlyList<LinePushLedgerEntry> items, string monthKey) =>
        items.Where(entry => string.Equals(entry.MonthKey, monthKey, StringComparison.Ordinal)).ToList();
}
