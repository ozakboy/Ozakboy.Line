using Microsoft.Extensions.Logging;

namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 把每一筆日誌(含格式化後的訊息與結構化參數值)記下來的 <see cref="ILogger"/>,用來驗證「日誌裡沒有 userId」。
/// An <see cref="ILogger"/> that records every entry — the formatted message and the structured argument values —
/// to verify that no userId reaches the log.
/// </summary>
internal sealed class RecordingLogger : ILogger
{
    /// <summary>
    /// 記下來的日誌。
    /// The recorded entries.
    /// </summary>
    internal List<(EventId EventId, LogLevel Level, string Message)> Entries { get; } = [];

    /// <inheritdoc />
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc />
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);

        // 結構化參數的值也要一併收進來:格式化後的訊息之外,值本身也不該含 userId。
        // The structured values are collected too: beyond the formatted message, the values themselves must not
        // carry a userId either.
        var text = formatter(state, exception);
        if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            text += " | " + string.Join(", ", pairs.Select(pair => $"{pair.Key}={pair.Value}"));
        }

        Entries.Add((eventId, logLevel, text));
    }
}
