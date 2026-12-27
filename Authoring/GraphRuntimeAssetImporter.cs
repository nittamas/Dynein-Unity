#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Imports .flow JSON as a GraphRuntimeAsset, resolving imports to GUID-based asset references.
    /// Subgraphs are referenced without being loaded, so graphs may import each other. On reimport the path
    /// is tried first, then the optional guid, so references survive moving or renaming a subgraph. They are
    /// included in builds as regular asset dependencies.
    /// </para>
    /// <para>
    /// .flow(ランタイムフォーマットの JSON テキスト)を GraphRuntimeAsset として取り込む。 JSON の imports([{name,
    /// path, guid}])はここでアセット参照へ解決して保持する。サブグラフを読み込まずに参照するので、相互に参照するグラフも取り込める。 再インポートのたびにパス、なければ guid(省略可)の順で探すため、
    /// サブグラフの移動・リネームに耐える。ビルドにも通常のアセット依存として含まれる。
    /// </para>
    /// </summary>
    [ScriptedImporter(1, GraphRuntimeAssetImporter.extension)]
    public sealed class GraphRuntimeAssetImporter : ScriptedImporter
    {
        public const string extension = "flow";

        public override void OnImportAsset(AssetImportContext ctx)
        {
            var asset = ScriptableObject.CreateInstance<GraphRuntimeAsset>();
            asset.json = File.ReadAllText(ctx.assetPath);
            asset.imports = ResolveImports(ctx, asset);
            ctx.AddObjectToAsset("main", asset);
            ctx.SetMainObject(asset);
        }

        static GraphImport[] ResolveImports(AssetImportContext ctx, GraphRuntimeAsset asset)
        {
            List<object?>? importList = null;
            try
            {
                if (GraphJson.Deserialize(asset.json) is Dictionary<string, object?> root
                    && root.TryGetValue("imports", out var value) && value is List<object?> list && list.Count > 0)
                {
                    importList = list;
                }
            }
            catch
            {
                // JSON の不備はコンパイル時(GraphDefinition.Compile)に報告される
            }
            if (importList == null) return Array.Empty<GraphImport>();

            var result = new List<GraphImport>(importList.Count);
            foreach (var entry in importList)
            {
                if (entry is not Dictionary<string, object?> dict) continue;
                if (!dict.TryGetValue("name", out var n) || n is not string name || name.Length == 0) continue;
                if (!dict.TryGetValue("path", out var p) || p is not string path || path.Length == 0) continue;

                path = ResolvePath(path, ctx.assetPath);

                // 自己再帰(自分自身を型として参照)はインポート中の自アセットを直接指す
                if (path == ctx.assetPath)
                {
                    result.Add(new GraphImport { name = name, asset = asset });
                    continue;
                }

                // 相手の追加・移動・差し替えで再インポートする。取り込み結果には依存しない(相互参照で循環しない)
                ctx.DependsOnSourceAsset(path);
                var guid = FindGuid(path, dict);
                if (guid.Length == 0)
                {
                    ctx.LogImportWarning(EditorL10n.Tr("Dynein: Cannot find imported subgraph \"{0}\" ({1}). If it was moved or renamed, reconvert the original graph", name, path));
                    continue;
                }
                result.Add(new GraphImport { name = name, asset = ReferenceByGuid(guid) });
            }
            return result.ToArray();
        }

        /// <summary>
        /// 参照先の GUID。パスを優先し(フォルダごと複製したとき、複製側の子を指すため)、
        /// なければ JSON の guid で探す(子だけを移動・リネームした場合)。見つからなければ空
        /// </summary>
        static string FindGuid(string path, Dictionary<string, object?> import)
        {
            if (IsFlowFile(path)) return AssetDatabase.AssetPathToGUID(path);
            return import.TryGetValue("guid", out var value) && value is string guid && IsFlowFile(AssetDatabase.GUIDToAssetPath(guid))
                ? guid : "";
        }

        static bool IsFlowFile(string path)
            => path.EndsWith("." + extension, StringComparison.OrdinalIgnoreCase) && File.Exists(path);

        /// <summary>
        /// 相手を読み込まずにアセット参照を作る。読み込むと取り込み順の指定が必要になり、相互参照が循環エラーになる。
        /// まだ取り込まれていない相手でもよい(この時点では null に見えるが、参照は保存され、取り込み後に解決される)
        /// </summary>
        static GraphRuntimeAsset ReferenceByGuid(string guid)
        {
            var holder = ScriptableObject.CreateInstance<ReferenceHolder>();
            try
            {
                EditorJsonUtility.FromJsonOverwrite(
                    $"{{\"MonoBehaviour\":{{\"asset\":{{\"fileID\":{mainObjectFileId},\"guid\":\"{guid}\",\"type\":3}}}}}}", holder);
                return holder.asset!;
            }
            finally
            {
                DestroyImmediate(holder);
            }
        }

        sealed class ReferenceHolder : ScriptableObject
        {
            public GraphRuntimeAsset? asset;
        }

        // .flow のメインオブジェクトのローカル ID。AddObjectToAsset の識別子 "main" と型で決まり、全 .flow で共通
        // (シーンやグラフに保存される参照と同じ値。識別子や型名を変えると変わる)
        const long mainObjectFileId = -6750239444755058063;

        /// <summary>
        /// imports のパスをアセットパスへ解決する。相対パス(推奨。この .flow からの相対)と、
        /// 旧形式の "Assets/" / "Packages/" 始まり(プロジェクトルートから)の両方を受理する。
        /// 相対パスなら、親子を含むフォルダごと移動しても再インポートで解決できる
        /// </summary>
        static string ResolvePath(string path, string importerAssetPath)
        {
            path = path.Replace('\\', '/');
            if (path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            var directory = Path.GetDirectoryName(importerAssetPath)?.Replace('\\', '/') ?? "";
            var segments = directory.Length == 0 ? new List<string>() : new List<string>(directory.Split('/'));
            foreach (var part in path.Split('/'))
            {
                if (part.Length == 0 || part == ".") continue;
                if (part == "..")
                {
                    if (segments.Count > 0) segments.RemoveAt(segments.Count - 1);
                    continue;
                }
                segments.Add(part);
            }
            return string.Join("/", segments);
        }
    }
}
