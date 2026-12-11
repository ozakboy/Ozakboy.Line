namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 可以任意設定(包括往回撥)的時鐘;<c>FakeTimeProvider</c> 不允許時間倒退,所以時鐘倒退的測試用它。
/// A clock that can be set freely, backwards included; <c>FakeTimeProvider</c> does not allow time to go back, so
/// the clock-regression tests use this one.
/// </summary>
internal sealed class SettableClock(DateTimeOffset start) : TimeProvider
{
    /// <summary>目前時間,直接指定即可。The current time; assign it directly.</summary>
    internal DateTimeOffset Now { get; set; } = start;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => Now;
}
