using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 以字典回傳每人上限的測試用政策;沒有的鍵回 <see langword="null"/>(不設上限)。
/// A test policy answering per-person caps from a dictionary; a key that is absent answers
/// <see langword="null"/> (no cap).
/// </summary>
internal sealed class DictionaryRecipientPolicy(Dictionary<string, int> caps, int? fallback = null) : ILinePushRecipientPolicy
{
    public ValueTask<int?> GetMonthlyCapAsync(string recipientKey, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(caps.TryGetValue(recipientKey, out var cap) ? cap : fallback);
}
