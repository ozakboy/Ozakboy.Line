namespace Ozakboy.Line.Mcp.Outbox;

/// <summary>
/// 支援「同一把鎖內讀、改、寫」的待發佇列儲存體(選用)。
/// An outbox store that can read, change and write within a single lock (optional).
/// </summary>
/// <remarks>
/// <para>
/// 核准的原子佔用、取消與退回的條件轉移、以及抹除收件人(<see cref="ILineMcpOutboxService.RedactRecipientAsync"/>)
/// 都建立在這個介面上。<b>沒有實作它的自訂 store 仍然可用</b>:核准、退回、取消退回 0.6.0 的行為
/// (讀出、檢查、寫回,沒有並發保證),抹除則回
/// <see cref="LineErrorCodes.McpOutboxRedactUnsupported"/>。要有並發保證,就實作這個介面。
/// Atomically claiming an item on approval, conditionally moving it on cancel and reject, and erasing a
/// recipient (<see cref="ILineMcpOutboxService.RedactRecipientAsync"/>) are all built on this interface.
/// <b>A custom store that does not implement it keeps working</b>: approve, reject and cancel fall back to the
/// 0.6.0 behaviour (read, check, write back, with no concurrency guarantee), and erasing answers
/// <see cref="LineErrorCodes.McpOutboxRedactUnsupported"/>. Implement this interface to get the guarantees.
/// </para>
/// <para>
/// <b>鎖定順序</b>:服務層的讀寫鎖永遠在前、store 自己的鎖在後。<see cref="UpdateManyAsync{TResult}"/> 的
/// <c>mutate</c> 委派跑在 store 的鎖裡,裡面<b>不得</b>再呼叫服務或同一個 store 的其他方法(會死結)。
/// <b>Lock order</b>: the service's read-write lock is always taken first and the store's own lock second. The
/// <c>mutate</c> delegate of <see cref="UpdateManyAsync{TResult}"/> runs inside the store's lock and must
/// <b>not</b> call the service or any other method of the same store (that would deadlock).
/// </para>
/// </remarks>
public interface ILineMcpOutboxAtomicStore : ILineMcpOutboxStore
{
    /// <summary>
    /// 在一次鎖內讀出全部項目、交給 <paramref name="mutate"/> 修改,需要時寫回。
    /// Reads every item within one lock, hands them to <paramref name="mutate"/> to change, and writes them back
    /// when needed.
    /// </summary>
    /// <typeparam name="TResult">修改動作的回傳型別。The mutation's return type.</typeparam>
    /// <param name="mutate">
    /// 收到的清單是可變的完整清單(可修改項目、新增或移除),並回報「結果」與「是否真的改了」。
    /// <c>Changed</c> 為 <see langword="false"/> 時不寫檔;<paramref name="mutate"/> 擲出例外時<b>也不寫入</b>。
    /// 整個委派必須是同步的,而且不能呼叫這個 store 的其他方法。
    /// <b>實作者可以重跑 <paramref name="mutate"/></b>(例如樂觀並發重試),所以它<b>必須沒有副作用</b>(只准改收到的清單與自己的
    /// 區域變數;若在委派外有旗標,要用「只增不減」的寫法,例如 <c>flag |= …</c>);<b>不得回傳 <see cref="Task"/></b>
    /// (一律同步完成);也<b>不得在委派之外保留清單裡項目的參考</b>(重跑時會是另一批物件,委派外的參考會指到過期的那一批)。
    /// Receives the complete, mutable list (items may be changed, added or removed) and reports its result and
    /// whether anything changed. Nothing is written when <c>Changed</c> is <see langword="false"/>, and
    /// <b>nothing is written either</b> when <paramref name="mutate"/> throws. It must be synchronous and must
    /// not call another method of this store. <b>An implementation may run <paramref name="mutate"/> more than
    /// once</b> (an optimistic-concurrency retry, say), so it <b>must be free of side effects</b>: it may change only
    /// the list it is given and its own locals, and any flag kept outside the delegate must only ever move one way
    /// (<c>flag |= …</c>). It <b>must not return a <see cref="Task"/></b> (it completes synchronously), and it
    /// <b>must not keep a reference to an item from the list beyond the delegate</b> (a rerun works on a different
    /// set of objects, so such a reference would point at a stale one).
    /// </param>
    /// <param name="cancellationToken">取消權杖。The cancellation token.</param>
    /// <returns>修改動作的結果。The mutation's result.</returns>
    /// <remarks>
    /// 實作者保證:整個「讀、<paramref name="mutate"/>、寫」在同一把鎖內完成,而且一次呼叫最多寫入一次。
    /// Implementers guarantee that the whole of read, <paramref name="mutate"/> and write happens inside one lock,
    /// and that one call writes at most once.
    /// </remarks>
    Task<TResult> UpdateManyAsync<TResult>(
        Func<IList<LineMcpOutboxItem>, (TResult Result, bool Changed)> mutate,
        CancellationToken cancellationToken = default);
}
