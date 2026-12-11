using System.Text;
using Microsoft.Extensions.Logging;

namespace Ozakboy.Line.AspNetCore.Tests.TestSupport;

/// <summary>
/// 把所有記錄收集起來的記錄器提供者,用來斷言「某些字串從來沒有進過日誌」。
/// A logger provider that collects every entry, for asserting that certain strings never reached a log.
/// </summary>
/// <remarks>
/// 每筆記錄收集的是:類別、層級、格式化後的訊息、結構化狀態的每個鍵值、例外的完整字串(含內層例外),
/// 以及記錄當下所有範圍(scope)的內容 —— 洩漏可能藏在任何一處。
/// For each entry it keeps the category, the level, the formatted message, every key and value of the structured
/// state, the full string of the exception (inner exceptions included), and the contents of every scope active at
/// the time: a leak can hide in any of them.
/// </remarks>
internal sealed class RecordingLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    /// <summary>
    /// 一筆記錄。
    /// One recorded entry.
    /// </summary>
    /// <param name="Category">類別。The category.</param>
    /// <param name="Level">層級。The level.</param>
    /// <param name="Text">訊息、狀態、例外與範圍串成的全文。Message, state, exception and scopes joined into one text.</param>
    internal sealed record Entry(string Category, LogLevel Level, string Text);

    /// <summary>
    /// 目前收集到的所有記錄(快照)。
    /// A snapshot of every entry collected so far.
    /// </summary>
    internal IReadOnlyList<Entry> Entries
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
    public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

    /// <inheritdoc />
    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <summary>
    /// 加入一筆記錄。
    /// Adds an entry.
    /// </summary>
    /// <param name="entry">記錄。The entry.</param>
    private void Add(Entry entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    /// <summary>
    /// 對 <see cref="RecordingLoggerProvider"/> 寫入的記錄器。
    /// The logger that writes into a <see cref="RecordingLoggerProvider"/>.
    /// </summary>
    private sealed class RecordingLogger : ILogger
    {
        private readonly RecordingLoggerProvider _owner;
        private readonly string _category;

        internal RecordingLogger(RecordingLoggerProvider owner, string category)
        {
            _owner = owner;
            _category = category;
        }

        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => _owner._scopes.Push(state);

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var text = new StringBuilder();
            text.AppendLine(formatter(state, exception));

            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var pair in pairs)
                {
                    text.Append(pair.Key).Append('=').AppendLine(pair.Value?.ToString());
                }
            }
            else
            {
                text.AppendLine(state?.ToString());
            }

            if (exception is not null)
            {
                text.AppendLine(exception.ToString());
            }

            _owner._scopes.ForEachScope(
                static (scope, builder) =>
                {
                    if (scope is IEnumerable<KeyValuePair<string, object?>> scopePairs)
                    {
                        foreach (var pair in scopePairs)
                        {
                            builder.Append(pair.Key).Append('=').AppendLine(pair.Value?.ToString());
                        }
                    }
                    else
                    {
                        builder.AppendLine(scope?.ToString());
                    }
                },
                text);

            _owner.Add(new Entry(_category, logLevel, text.ToString()));
        }
    }
}
