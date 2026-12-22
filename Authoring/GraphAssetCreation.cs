#nullable enable

using System;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEditor.ProjectWindowCallback;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Helper for creating authoring graph assets and adding their Start node. Supply a factory for the
    /// Start node subclass from the graph's own assembly.
    /// </para>
    /// <para>
    /// 新規編集アセットを作成し、Start ノードを配置する。用途セットでは対象グラフと同じアセンブリの Start ノード派生の生成関数を渡すこと。
    /// </para>
    /// </summary>
    public static class GraphAssetCreation
    {
        public static void Prompt<TGraph>(string defaultFileName, Func<Node> createStartNode) where TGraph : Graph, new()
        {
            var action = ScriptableObject.CreateInstance<CreateGraphAssetAction>();
            action.createGraph = path => GraphDatabase.CreateGraph<TGraph>(path);
            action.createStartNode = createStartNode;
            ProjectWindowUtil.StartNameEditingIfProjectWindowExists(
                EntityId.None,
                action,
                defaultFileName,
                null,
                null);
        }
    }

    /// <summary>
    /// 命名確定後にグラフアセットを生成する。
    /// 命名中にドメインリロードが発生すると生成関数が失われるため、作成を中止する。
    /// </summary>
    class CreateGraphAssetAction : AssetCreationEndAction
    {
        [NonSerialized] public Func<string, Graph?>? createGraph;
        [NonSerialized] public Func<Node>? createStartNode;

        public override void Action(EntityId entityId, string pathName, string resourceFile)
        {
            if (createGraph == null) return;
            var graph = createGraph(pathName);
            if (graph == null)
            {
                Debug.LogError(EditorL10n.Tr("Dynein: Failed to create graph asset: {0}", pathName));
                return;
            }

            if (createStartNode != null) TryAddStartNode(graph, createStartNode());
            GraphDatabase.SaveGraph(graph);
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(pathName);
        }

        // 失敗しても空のグラフが作られるだけで、アセット作成自体は成功させる。
        static void TryAddStartNode(Graph graph, Node startNode)
        {
            try
            {
                graph.AddNode(startNode);
            }
            catch (Exception e)
            {
                Debug.LogWarning(EditorL10n.Tr("Dynein: Failed to place the Start node automatically ({0}). Add a Start node manually", e.Message));
            }
        }
    }
}
