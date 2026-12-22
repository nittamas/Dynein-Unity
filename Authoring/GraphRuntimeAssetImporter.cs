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
    /// Imported references survive move/rename and are included in builds; paths are resolved again on
    /// reimport.
    /// </para>
    /// <para>
    /// .flow(ランタイムフォーマットの JSON テキスト)を GraphRuntimeAsset として取り込む。 JSON の imports([{name,
    /// path}])はここでアセット参照へ解決して保持する。 以降は GUID ベースの参照になるため、サブグラフの移動・リネームに耐え、 ビルドにも通常のアセット依存として含まれる(JSON
    /// 中のパスは再インポート時にだけ使われる)。
    /// </para>
    /// </summary>
    [ScriptedImporter(2, GraphRuntimeAssetImporter.extension)]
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

                ctx.DependsOnArtifact(path); // インポート順序の保証(相手の取り込み完了後に自分が動く)
                var sub = AssetDatabase.LoadAssetAtPath<GraphRuntimeAsset>(path);
                if (sub == null)
                {
                    ctx.LogImportWarning(EditorL10n.Tr("Dynein: Cannot find imported subgraph \"{0}\" ({1}). If it was moved or renamed, reconvert the original graph", name, path));
                    continue;
                }
                result.Add(new GraphImport { name = name, asset = sub });
            }
            return result.ToArray();
        }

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
