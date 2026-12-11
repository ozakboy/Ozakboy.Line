using Microsoft.Extensions.Logging;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 把每一筆記錄的全文收集起來的記錄器,用來斷言「某些字串從來沒有進過日誌」。
/// A logger that keeps the full text of every entry, for asserting that certain strings never reached a log.
/// </summary>
/// <remarks>
/// 收集的是:層級、格式化後的訊息、結構化狀態的每個鍵與值、例外的完整字串 —— 洩漏可能藏在任何一處。
/// What it keeps: the level, the formatted message, every key and value of the structured state and the full string
/// of the exception, because a leak can hide in any of them.
/// </remarks>
internal sealed class QuotaRecordingLogger<T> : ILogger<T>
{
    private readonly object _gate = new();
    private readonly List<(LogLevel Level, string Text)> _entries = [];

    /// <summary>
    /// 目前收集到的所有記錄(快照)。
    /// A snapshot of every entry collected so far.
    /// </summary>
    internal IReadOnlyList<(LogLevel Level, string Text)> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    /// <inheritdoc />
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc />
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);

        var parts = new List<string> { formatter(state, exception) };
        if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            foreach (var pair in pairs)
            {
                parts.Add($"{pair.Key}={pair.Value}");
            }
        }

        if (exception is not null)
        {
            parts.Add(exception.ToString());
        }

        lock (_gate)
        {
            _entries.Add((logLevel, string.Join(" | ", parts)));
        }
    }
}
