namespace Ozakboy.Line.Mcp.Tests.TestSupport;

/// <summary>
/// 測試用的暫存目錄,釋放時整個刪掉。
/// A scratch directory for a test, deleted whole on disposal.
/// </summary>
internal sealed class TempDirectory : IDisposable
{
    /// <summary>
    /// 建立一個新的空目錄。
    /// Creates a new empty directory.
    /// </summary>
    internal TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "oz-line-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    /// <summary>
    /// 目錄路徑。
    /// The directory's path.
    /// </summary>
    internal string Path { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
