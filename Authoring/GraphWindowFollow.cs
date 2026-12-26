#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Follows the selected GameObject's running graph in an existing graph window during Play mode.
    /// Register an owner resolver for non-Component owners and a provider for candidate graphs when nothing
    /// is running. No window is created automatically, and Edit mode is unaffected.
    /// </para>
    /// <para>
    /// Play 中、選択 GameObject が実行しているグラフを既存のウィンドウで表示する。Component 以外の owner は解決関数を、実行が無いときの候補はプロバイダを登録する。Edit
    /// モードでは追従せず、自動でウィンドウを作らない。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public static class GraphWindowFollow
    {
        const string enabledKey = "Dynein.GraphWindowFollow.enabled";

        /// <summary>Whether selection following is enabled; persisted per editor user and enabled by default.</summary>
        public static bool enabled
        {
            get => enabledCache ??= EditorPrefs.GetBool(enabledKey, true);
            set
            {
                if (enabled == value) return;
                enabledCache = value;
                EditorPrefs.SetBool(enabledKey, value);
                GraphTrace.enabled = value && EditorApplication.isPlaying;
                if (value) UpdateSelection();
                else ClearTracking();
            }
        }

        /// <summary>
        /// <para>
        /// Registers a resolver from execution owner to GameObject. Later registrations take priority; null
        /// tries the next resolver.
        /// </para>
        /// <para>
        /// 実行の owner から GameObject を解決する関数を登録する。 後から登録したものが優先。null を返したら次の候補を試す
        /// </para>
        /// </summary>
        public static void RegisterOwnerResolver(Func<object, GameObject?> resolver)
        {
            if (resolver != null) ownerResolvers.Add(resolver);
        }

        /// <summary>
        /// <para>
        /// Registers a provider of candidate graph assets for a component on the selected GameObject when no
        /// graph is running.
        /// </para>
        /// <para>
        /// 実行が無いときの候補グラフを提供するコンポーネントを登録する (そのコンポーネントが選択 GameObject に付いていれば、返したアセットを候補にする)
        /// </para>
        /// </summary>
        public static void RegisterProvider<T>(Func<T, IEnumerable<GraphRuntimeAsset>> provider) where T : Component
        {
            if (provider == null) return;
            providers.Add((typeof(T), component => provider((T)component)));
        }

        static GraphWindowFollow()
        {
            RegisterOwnerResolver(owner => owner switch
            {
                Component component => component != null ? component.gameObject : null,
                GameObject gameObject => gameObject != null ? gameObject : null,
                _ => null,
            });
            RegisterProvider<GraphComponentBase>(component =>
            {
                var assets = new List<GraphRuntimeAsset>();
                foreach (var slot in component.slots)
                {
                    if (slot?.graph != null) assets.Add(slot.graph);
                }
                return assets;
            });

            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            Selection.selectionChanged += UpdateSelection;
            GraphTrace.started += OnStarted;
            GraphTrace.nodeEntered += OnNodeEntered;
            GraphTrace.ended += OnEnded;
            GraphTrace.enabled = enabled && EditorApplication.isPlaying;
        }

        static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                // ドメインリロード無効時はシーンの OnEnable が EnteredPlayMode より先に走り得るため、
                // ExitingEditMode の時点で有効にしておく(リロード有効時は静的コンストラクタが isPlaying で再設定する)
                case PlayModeStateChange.ExitingEditMode:
                case PlayModeStateChange.EnteredPlayMode:
                    GraphTrace.enabled = enabled;
                    break;
                case PlayModeStateChange.ExitingPlayMode:
                    GraphTrace.enabled = false;
                    live.Clear();
                    ClearTracking();
                    break;
            }
        }

        static void ClearTracking()
        {
            roots.Clear();
            authoringPaths.Clear();
            GraphRunVisualizer.Clear();
        }

        static void OnStarted(GraphExecution execution)
        {
            live.Add(execution);
            // 選択より後に始まる実行を追跡対象へ加える。
            // root は選択 GameObject のもの(C# から繰り返し実行するグラフの2回目以降など)、それ以外は追跡中の実行の子孫
            if (execution.parent == null)
            {
                var selected = Selection.activeGameObject;
                if (!enabled || selected == null || ResolveOwner(execution.context.owner) != selected) return;
                roots.Add(execution);
            }
            else if (!IsDescendantOfTrackedRoot(execution)) return;
            GraphRunVisualizer.Track(execution);
        }

        static void OnNodeEntered(GraphExecution execution) => GraphRunVisualizer.OnNodeEntered(execution);

        static void OnEnded(GraphExecution execution)
        {
            live.Remove(execution);
            roots.Remove(execution);
            GraphRunVisualizer.OnEnded(execution);
        }

        static bool IsDescendantOfTrackedRoot(GraphExecution execution)
        {
            for (var parent = execution.parent; parent != null; parent = parent.parent)
            {
                if (roots.Contains(parent) || GraphRunVisualizer.IsTracked(parent)) return true;
            }
            return false;
        }

        /// <summary>選択変更。Play 中・有効時だけ、選択 GameObject の実行へ表示を合わせる</summary>
        static void UpdateSelection()
        {
            if (!EditorApplication.isPlaying || !enabled)
            {
                ClearTracking();
                return;
            }
            roots.Clear();
            GraphRunVisualizer.Clear();

            var selected = Selection.activeGameObject;
            if (selected == null) return;

            // 選択 GameObject に属する root 実行(parent == null)を集める
            live.RemoveAll(e => !e.isRunning);
            foreach (var execution in live)
            {
                if (execution.parent != null) continue;
                if (ResolveOwner(execution.context?.owner) != selected) continue;
                roots.Add(execution);
            }
            foreach (var execution in roots) GraphRunVisualizer.Track(execution);
            // 子孫(選択時点で既に走っているもの)も追跡する
            foreach (var execution in live)
            {
                if (execution.parent != null && IsDescendantOfTrackedRoot(execution)) GraphRunVisualizer.Track(execution);
            }

            var target = ChooseTargetAsset(selected);
            if (target != null) ShowGraph(target);
        }

        static GameObject? ResolveOwner(object? owner)
        {
            if (owner == null) return null;
            for (int i = ownerResolvers.Count - 1; i >= 0; i--)
            {
                try
                {
                    var gameObject = ownerResolvers[i](owner);
                    if (gameObject != null) return gameObject;
                }
                catch (Exception e)
                {
                    Warn(EditorL10n.Tr("Failed to resolve owner"), e);
                }
            }
            return null;
        }

        /// <summary>表示対象アセットを決める(実行中の root を優先し、無ければ登録プロバイダの候補の先頭)</summary>
        static GraphRuntimeAsset? ChooseTargetAsset(GameObject selected)
        {
            foreach (var execution in roots)
            {
                var asset = execution.definition?.sourceAsset;
                if (asset != null) return asset;
            }
            foreach (var pair in providers)
            {
                foreach (var component in selected.GetComponents(pair.type))
                {
                    if (component == null) continue;
                    IEnumerable<GraphRuntimeAsset>? assets = null;
                    try
                    {
                        assets = pair.provider(component);
                    }
                    catch (Exception e)
                    {
                        Warn(EditorL10n.Tr("Failed to retrieve candidate graphs"), e);
                    }
                    if (assets == null) continue;
                    foreach (var asset in assets)
                    {
                        if (asset != null) return asset;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// 対象の編集アセットを既存のグラフウィンドウで開く。
        /// ウィンドウが無ければ何もしない。表示中グラフが同じなら OpenAsset も呼ばない
        /// </summary>
        static void ShowGraph(GraphRuntimeAsset target)
        {
            var authoringPath = FindAuthoringPath(target);
            if (authoringPath == null) return;

            var guid = AssetDatabase.GUIDFromAssetPath(authoringPath);
            bool anyWindow = false;
            foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (window is not IGraphWindow graphWindow) continue;
                anyWindow = true;
                var graph = graphWindow.Graph;
                if (graph != null && graph.AssetGuid == guid) return; // 既に表示中
            }
            if (!anyWindow) return;

            var asset = AssetDatabase.LoadMainAssetAtPath(authoringPath);
            if (asset != null) AssetDatabase.OpenAsset(asset);
        }

        /// <summary>
        /// `.flow` と同名・同フォルダに置かれる編集アセットを探す。
        /// 見つからなければ null
        /// </summary>
        internal static string? FindAuthoringPath(GraphRuntimeAsset asset)
        {
            var runtimePath = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(runtimePath)) return null;
            if (authoringPaths.TryGetValue(runtimePath, out var cached)) return cached;

            string? found = null;
            foreach (var extension in FlowGraphExporter.RegisteredExtensions)
            {
                var candidate = Path.ChangeExtension(runtimePath, extension).Replace('\\', '/');
                if (AssetDatabase.LoadMainAssetAtPath(candidate) == null) continue;
                found = candidate;
                break;
            }
            authoringPaths[runtimePath] = found;
            return found;
        }

        static void Warn(string message, Exception e)
        {
            if (warned) return;
            warned = true;
            Debug.LogWarning(EditorL10n.Tr("Dynein: {0} (this warning will not be repeated): {1}", message, e.GetBaseException().Message));
        }

        static readonly List<Func<object, GameObject?>> ownerResolvers = new();
        static readonly List<(Type type, Func<Component, IEnumerable<GraphRuntimeAsset>> provider)> providers = new();
        static readonly List<GraphExecution> live = new();
        static readonly List<GraphExecution> roots = new();
        static readonly Dictionary<string, string?> authoringPaths = new();
        static bool? enabledCache;
        static bool warned;
    }
}
