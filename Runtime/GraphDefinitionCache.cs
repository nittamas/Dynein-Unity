#nullable enable

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityEngine;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Shared cache of compiled GraphDefinitions keyed by asset and registry. Builds the import resolver
    /// from asset references. In the editor, each Get recompiles to reflect edits. Compilation failures
    /// throw GraphFormatException; callers must handle it.
    /// </para>
    /// <para>
    /// アセットとレジストリをキーとするコンパイル済み定義の共有キャッシュ。アセットの imports への解決先も構築する。エディタでは編集を反映するため毎回コンパイルする。失敗時の
    /// GraphFormatException は呼び出し側で処理すること。
    /// </para>
    /// </summary>
    public static class GraphDefinitionCache
    {
        public static GraphDefinition Get(GraphRuntimeAsset asset, NodeRegistry registry)
        {
#if UNITY_EDITOR
            return CompileWithImports(asset, registry);
#else
            var key = (asset, registry);
            if (!cache.TryGetValue(key, out var definition))
            {
                definition = CompileWithImports(asset, registry);
                cache.Add(key, definition);
            }
            return definition;
#endif
        }

        static GraphDefinition CompileWithImports(GraphRuntimeAsset asset, NodeRegistry registry)
        {
            var definition = GraphDefinition.Compile(asset.json, registry, asset.name);
            definition.imports = GraphImportsResolver.Create(asset.imports, registry);
            // 編集アセットの逆引き用。アセット経由のコンパイルはすべてここを通る
            definition.sourceAsset = asset;
            return definition;
        }

#if !UNITY_EDITOR
        static readonly Dictionary<(GraphRuntimeAsset, NodeRegistry), GraphDefinition> cache = new();
#endif
    }

    /// <summary>
    /// アセットの imports(サブグラフ参照)による型名解決。サブグラフのコンパイルは初回解決時に
    /// GraphDefinitionCache を通して行う(コンパイルは imports へ再帰しないので相互参照・自己再帰も可)。
    /// 解決結果はこのインスタンスが保持する。エディタでは親の Get のたびに作り直されるため、
    /// サブグラフの編集は次の実行から反映される。
    /// </summary>
    sealed class GraphImportsResolver : IGraphTypeResolver
    {
        public static GraphImportsResolver? Create(GraphImport[]? imports, NodeRegistry registry)
            => imports != null && imports.Length > 0 ? new GraphImportsResolver(imports, registry) : null;

        GraphImportsResolver(GraphImport[] imports, NodeRegistry registry)
        {
            this.imports = imports;
            this.registry = registry;
        }

        public bool TryResolve(string name, [NotNullWhen(true)] out GraphDefinition? definition)
        {
            if (resolved != null && resolved.TryGetValue(name, out var cached))
            {
                definition = cached;
                return cached != null;
            }
            foreach (var import in imports)
            {
                if (import.name != name) continue;
                var asset = Live(import.asset);
                if (asset == null) continue;
                resolved ??= new Dictionary<string, GraphDefinition?>();
                try
                {
                    definition = GraphDefinitionCache.Get(asset, registry);
                    resolved[name] = definition;
                    return true;
                }
                catch (GraphFormatException e)
                {
                    Debug.LogError($"Dynein: Failed to compile imported subgraph \"{name}\": {e.Message}");
                    resolved[name] = null; // エラーログの連打を避ける
                    definition = null;
                    return false;
                }
            }
            definition = null;
            return false;
        }

        /// <summary>
        /// エディタでサブグラフが再インポートされると、親がメモリ上に持つ参照が破棄済みのまま残ることがある
        /// (保存データは正しく、親を読み直せば直る)。ID は有効なので、現在のアセットを引き直す
        /// </summary>
        static GraphRuntimeAsset? Live(GraphRuntimeAsset? asset)
        {
#if UNITY_EDITOR
            if (asset is not null && asset == null) return Resources.EntityIdToObject(asset.GetEntityId()) as GraphRuntimeAsset;
#endif
            return asset;
        }

        readonly GraphImport[] imports;
        readonly NodeRegistry registry;
        Dictionary<string, GraphDefinition?>? resolved;
    }
}
