// 保存先を運ぶ間の門（StoreWriteGate）はプロセスに1つ。門を閉じる試験と重なると、ほかの試験の書き込みが 503 storeBusy で断られる。
// 前は全部を並べずに走らせていた（2026-10-13、34件・数秒だったので代償は小さかった）。323件で約90秒になったので、
// 門を閉じる試験だけを並べない組（StoreWriteGateCollection）に入れ、ほかは並べる（2026-11-29、plan 61）。
// 並べない組は、xUnit が並べる組を全部終えてから1つずつ走らせる。

namespace Chmonos.Api.Tests;

/// <summary>門を閉じる試験の組。xUnit はこの組を、ほかの組と重ねずに走らせる。</summary>
[CollectionDefinition(nameof(StoreWriteGateCollection), DisableParallelization = true)]
public sealed class StoreWriteGateCollection;
