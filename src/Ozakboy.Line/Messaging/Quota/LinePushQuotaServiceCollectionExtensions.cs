using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Ozakboy.Line.Messaging.Quota;

/// <summary>
/// 把推播額度守門員註冊進相依注入容器。
/// Registers the push quota guard with the dependency injection container.
/// </summary>
public static class LinePushQuotaServiceCollectionExtensions
{
    /// <summary>
    /// 註冊 <see cref="ILinePushQuotaGuard"/> 與它的帳本。
    /// Registers <see cref="ILinePushQuotaGuard"/> and its ledger.
    /// </summary>
    /// <param name="services">服務集合。The service collection.</param>
    /// <param name="configure">調整設定;不給時用預設值與記憶體帳本。Adjusts the options; the defaults and the in-memory ledger when omitted.</param>
    /// <returns>服務集合本身。The service collection.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="services"/> 為 <see langword="null"/> 時擲出。
    /// Thrown when <paramref name="services"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">設定不合理時擲出。Thrown when the options do not make sense.</exception>
    /// <remarks>
    /// <para>
    /// 帳本:呼叫了 <see cref="LinePushQuotaOptions.UseJsonFile"/> 用 JSON 檔,否則用記憶體;宿主先註冊自己的
    /// <see cref="ILinePushLedgerStore"/> 則沿用宿主的。<see cref="ILinePushRecipientPolicy"/> 從容器選用,
    /// 沒有註冊就沒有每人上限。Messaging 用戶端依 <see cref="LinePushQuotaOptions.ChannelName"/> 取得:
    /// 空字串優先用直接註冊的用戶端,具名 channel 一律走工廠,找不到就當作 LINE 查詢失敗,絕不改用別的帳號。
    /// The ledger is a JSON file when <see cref="LinePushQuotaOptions.UseJsonFile"/> was called, in memory
    /// otherwise; a host that registered its own <see cref="ILinePushLedgerStore"/> first keeps it.
    /// <see cref="ILinePushRecipientPolicy"/> is optional from the container; without it there is no per-person
    /// cap. The Messaging client follows <see cref="LinePushQuotaOptions.ChannelName"/>: the empty name prefers a
    /// directly registered client, a named channel always goes through the factory, and a missing one counts as
    /// a failed LINE lookup — another account is never used instead.
    /// </para>
    /// <para>
    /// 守門員與帳本都註冊為 singleton。
    /// The guard and the ledger are both singletons.
    /// </para>
    /// </remarks>
    public static IServiceCollection AddLinePushQuotaGuard(
        this IServiceCollection services,
        Action<LinePushQuotaOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new LinePushQuotaOptions();
        configure?.Invoke(options);
        options.EnsureValid();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(options);

        if (string.IsNullOrWhiteSpace(options.JsonFilePath))
        {
            services.TryAddSingleton<ILinePushLedgerStore, InMemoryLinePushLedgerStore>();
        }
        else
        {
            var filePath = options.JsonFilePath;
            services.TryAddSingleton<ILinePushLedgerStore>(_ => new JsonFileLinePushLedgerStore(filePath));
        }

        services.TryAddSingleton<ILinePushQuotaGuard>(provider =>
            new LinePushQuotaGuard(
                provider.GetRequiredService<ILinePushLedgerStore>(),
                FindMessaging(provider, options.ChannelName ?? string.Empty),
                options,
                provider.GetService<ILinePushRecipientPolicy>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetService<ILogger<LinePushQuotaGuard>>()));

        return services;
    }

    private static ILineMessagingClient? FindMessaging(IServiceProvider provider, string channelName)
    {
        if (channelName.Length == 0 && provider.GetService<ILineMessagingClient>() is { } direct)
        {
            return direct;
        }

        var factory = provider.GetService<ILineMessagingClientFactory>();
        return factory is not null && factory.Contains(channelName) ? factory.Get(channelName) : null;
    }
}
