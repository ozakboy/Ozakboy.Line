using System.Globalization;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 月份鍵的計算。LINE 的額度以日本時間換月,所以一律用固定的 UTC+9。
/// Month key computation. LINE rolls its quota over at Japan time, so a fixed UTC+9 is always used.
/// </summary>
/// <remarks>
/// 日本沒有夏令時間,固定偏移就夠了,也不依賴系統的時區資料(容器裡常常沒有)。
/// Japan has no daylight saving time, so a fixed offset is enough and nothing depends on the system's time zone
/// data (a container often has none).
/// </remarks>
internal static class LinePushQuotaMonth
{
    private static readonly TimeSpan JapanOffset = TimeSpan.FromHours(9);

    /// <summary>
    /// 取得某時刻的月份鍵。
    /// Gets the month key of a moment.
    /// </summary>
    /// <param name="moment">時刻。The moment.</param>
    /// <returns><c>yyyy-MM</c>(日本時間)。<c>yyyy-MM</c> in Japan time.</returns>
    internal static string Of(DateTimeOffset moment) =>
        moment.ToOffset(JapanOffset).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>
    /// 取得某時刻往前推若干個月的月份鍵。
    /// Gets the month key of the month a number of months before a moment's.
    /// </summary>
    /// <param name="moment">時刻。The moment.</param>
    /// <param name="months">往前推的月數(0 為當月)。How many months back (0 is the month itself).</param>
    /// <returns><c>yyyy-MM</c>(日本時間)。<c>yyyy-MM</c> in Japan time.</returns>
    internal static string MonthsBefore(DateTimeOffset moment, int months) =>
        moment.ToOffset(JapanOffset).AddMonths(-months).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>
    /// 檢查字串是否為 <c>yyyy-MM</c>。
    /// Checks whether a string is <c>yyyy-MM</c>.
    /// </summary>
    /// <param name="value">字串。The string.</param>
    /// <returns>合法為 <see langword="true"/>。<see langword="true"/> when valid.</returns>
    internal static bool IsValid(string value) =>
        DateTime.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
