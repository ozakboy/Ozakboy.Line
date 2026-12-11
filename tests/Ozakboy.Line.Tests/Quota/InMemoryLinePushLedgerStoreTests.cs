using Ozakboy.Line.Messaging.Quota;

namespace Ozakboy.Line.Tests.Quota;

/// <summary>
/// 記憶體帳本的契約測試。
/// The contract tests for the in-memory ledger.
/// </summary>
[TestClass]
public sealed class InMemoryLinePushLedgerStoreTests : LinePushLedgerStoreContractTests
{
    protected override ILinePushLedgerStore CreateStore() => new InMemoryLinePushLedgerStore();
}
