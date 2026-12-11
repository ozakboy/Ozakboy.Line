namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 擋在假 HTTP 處理器前面的閘門:額度端點的請求抵達時先通知「到了」,再等到測試放行才往下走。
/// A gate in front of the fake HTTP handler: when a quota endpoint request arrives it first signals "reached" and
/// then waits until the test lets it through.
/// </summary>
/// <remarks>
/// 用來證明「LINE 回應很慢時,別人的提交不會被卡住」。沒有設定 <see cref="Hold"/> 時完全透明。
/// It proves that a slow LINE answer does not stall anyone else's commit. It is fully transparent while
/// <see cref="Hold"/> is not set.
/// </remarks>
internal sealed class QuotaDelayingHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    /// <summary>額度端點請求要等的工作;<see langword="null"/> 為不等。The task a quota endpoint request waits for, or <see langword="null"/> for no waiting.</summary>
    internal Task? Hold { get; set; }

    /// <summary>有額度端點請求抵達閘門時完成。Completes when a quota endpoint request reaches the gate.</summary>
    internal TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var hold = Hold;
        if (hold is not null && request.RequestUri!.AbsolutePath.Contains("/quota", StringComparison.Ordinal))
        {
            Reached.TrySetResult();
            await hold.WaitAsync(cancellationToken);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
