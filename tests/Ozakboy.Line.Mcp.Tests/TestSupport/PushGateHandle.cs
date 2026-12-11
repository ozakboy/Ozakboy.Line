using Ozakboy.Line.Tests.TestSupport;

namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 卡住推播用的兩個訊號:推播已到達、放行。
/// The two signals that hold a push: it has arrived, and let it go.
/// </summary>
internal sealed class PushGateHandle
{
    /// <summary>
    /// 第一個推播到達閘門時完成。
    /// Completes when the first push reaches the gate.
    /// </summary>
    internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 完成後放行所有卡在閘門的推播。
    /// Once completed, lets every push held at the gate go.
    /// </summary>
    internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 在假用戶端上裝一道閘門。
    /// Installs a gate on the fake client.
    /// </summary>
    /// <param name="messaging">假用戶端。The fake client.</param>
    /// <returns>閘門的訊號。The gate's signals.</returns>
    internal static PushGateHandle Install(FakeLineMessagingClient messaging)
    {
        ArgumentNullException.ThrowIfNull(messaging);

        var handle = new PushGateHandle();
        messaging.PushGate = () =>
        {
            handle.Entered.TrySetResult();
            return handle.Release.Task;
        };

        return handle;
    }
}
