namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 把不同型別的 Result 攤平成非泛型的,方便用同一個迴圈檢查。
/// Flattens Results of different types to the non-generic one, so one loop can check them.
/// </summary>
internal static class ResultFlattening
{
    internal static Result ToFailureOrSuccess<T>(this Result<T> result) =>
        result.IsSuccess ? Result.Success() : Result.Failure(result.Error!);
}
