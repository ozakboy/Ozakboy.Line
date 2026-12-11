using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 一律擲例外的每人上限政策,用來驗證政策的例外會往外傳。
/// A per-person cap policy that always throws, to verify a policy's exception propagates.
/// </summary>
internal sealed class ThrowingRecipientPolicy : ILinePushRecipientPolicy
{
    public ValueTask<int?> GetMonthlyCapAsync(string recipientKey, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("policy failed (test)");
}
