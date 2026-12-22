#nullable enable

namespace Dynein.Unity
{
    /// <summary>
    /// <para>
    /// General-purpose graph runner using the standard and Unity nodes. The component is context.owner for
    /// Self and unconnected target inputs. Derive from GraphComponentBase to supply custom Flow Sets and
    /// bindings.
    /// </para>
    /// <para>
    /// 標準ノードと標準 Unity ノード用の実行コンポーネント。Self や未接続 target の owner はこのコンポーネント。独自の用途セットやバインディングには
    /// GraphComponentBase を派生する。
    /// </para>
    /// </summary>
    public class DyneinFlowRunner : GraphComponentBase
    {
        protected override NodeRegistry registry => UnityFlowSet.registry;
    }
}
