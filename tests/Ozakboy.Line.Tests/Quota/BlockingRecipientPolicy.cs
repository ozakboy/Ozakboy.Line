using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 被呼叫時先通知「到了」、再等測試放行才回答的每人上限政策,用來證明政策是在守門員的鎖外執行。
/// A per-person cap policy that signals "reached" when called and answers only once the test lets it, to prove the
/// policy runs outside the guard's lock.
/// </summary>
internal sealed class BlockingRecipientPolicy(int cap) : ILinePushRecipientPolicy
{
    /// <summary>政策被呼叫時完成。Completes when the policy is called.</summary>
    internal TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>測試完成它才放行政策。The policy is let through when the test completes it.</summary>
    internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async ValueTask<int?> GetMonthlyCapAsync(string recipientKey, CancellationToken cancellationToken = default)
    {
        Reached.TrySetResult();
        await Release.Task.WaitAsync(cancellationToken);
        return cap;
    }
}
