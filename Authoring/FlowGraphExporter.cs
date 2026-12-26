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
    /// Converts authoring assets into .flow runtime data on save or by menu command. Register custom Flow
    /// Set graph types with Register from their editor assembly. Untyped output ports become ordered next
    /// entries; typed inputs become inputs entries. Variables and constants are inlined as references or
    /// literals. Supported literals include primitive types, enums and registered value types; other
    /// unconnected inputs are omitted.
    /// </para>
    /// <para>
    /// 編集アセットを保存時またはメニューから .flow へ変換する。用途セットはエディタアセンブリで Register を呼ぶ。型なし出力は定義順の next、型付き入力は inputs
    /// へ書き出す。変数・定数ノードは参照やリテラルとしてインライン化する。プリミティブ、enum、リテラル登録済みの値型は埋め込み可能で、それ以外の未接続入力は省略する。
    /// </para>
    /// </summary>
    public static class FlowGraphExporter
    {
        const string menuPath = "Assets/Dynein/Convert To Runtime Data";

        sealed class Registration
        {
            public readonly Type graphType;
            public readonly string extension;
            public readonly Func<string, Graph?> load;
            public readonly GraphTypeSystem types;

            public Registration(Type graphType, string extension, Func<string, Graph?> load, GraphTypeSystem types)
            {
                this.graphType = graphType;
                this.extension = "." + extension;
                this.load = load;
                this.types = types;
            }
        }

        static readonly List<Registration> registrations = new();
        static readonly List<WeakReference<Graph>> enabledGraphs = new();

        static FlowGraphExporter()
        {
            Register<FlowGraph>(FlowGraph.assetExtension, GraphTypeSystem.Default);
        }

        /// <summary>
        /// <para>
        /// Registers a Flow Set graph type for automatic and manual export. Supply the same type system as its
        /// runtime NodeRegistry.
        /// </para>
        /// <para>
        /// 用途セットのグラフ型を自動・手動変換の対象に登録する。型システムはランタイムの NodeRegistry と共有すること。
        /// </para>
        /// </summary>
        public static void Register<TGraph>(string assetExtension, GraphTypeSystem types) where TGraph : Graph
        {
            registrations.Add(new Registration(typeof(TGraph), assetExtension, path => GraphDatabase.LoadGraph<TGraph>(path), types));
            // OnEnable が InitializeOnLoadMethod より先に呼ばれるドメインリロードにも対応する。
            for (int i = enabledGraphs.Count - 1; i >= 0; i--)
            {
                if (enabledGraphs[i].TryGetTarget(out var graph)) TypeAutoAdaptation.Schedule(graph);
                else enabledGraphs.RemoveAt(i);
            }
        }

        /// <summary>
        /// Adds registered enums and literal-enabled value types to the editor's available variable or constant
        /// types. Call from the corresponding custom graph override.
        /// </summary>
        public static IEnumerable<Type> WithEditorTypes(Graph graph, IReadOnlyCollection<Type> baseSupportedTypes)
        {
            var result = new List<Type>(baseSupportedTypes);
            var registration = registrations.FindLast(r => r.graphType == graph.GetType());
            if (registration == null) return result;
            foreach (var type in registration.types.registeredTypes)
                if ((type.IsEnum || registration.types.HasLiteral(type)) && !result.Contains(type)) result.Add(type);
            return result;
        }

        /// <summary>Call from Graph.OnEnable to register the authoring graph and schedule automatic type adaptation.</summary>
        public static void RegisterEditorTypes(Graph graph)
        {
            bool found = false;
            for (int i = enabledGraphs.Count - 1; i >= 0; i--)
            {
                if (!enabledGraphs[i].TryGetTarget(out var existing)) enabledGraphs.RemoveAt(i);
                else if (ReferenceEquals(existing, graph)) found = true;
            }
            if (!found) enabledGraphs.Add(new WeakReference<Graph>(graph));
            TypeAutoAdaptation.Schedule(graph);
        }

        internal static GraphTypeSystem TypesFor(Graph? graph)
            => registrations.FindLast(r => r.graphType == graph?.GetType())?.types ?? GraphTypeSystem.Default;

        internal static void RefreshEnabledGraphs()
        {
            foreach (var weak in enabledGraphs)
                if (weak.TryGetTarget(out var graph)) TypeAutoAdaptation.Schedule(graph);
        }

        internal static bool IsRegisteredPath(string path) => FindRegistration(path) != null;

        static Registration? FindRegistration(string path)
        {
            foreach (var registration in registrations)
            {
                if (path.EndsWith(registration.extension, StringComparison.OrdinalIgnoreCase)) return registration;
            }
            return null;
        }

        [MenuItem(menuPath, true)]
        static bool ValidateConvertSelected()
        {
            foreach (var guid in Selection.assetGUIDs)
            {
                if (IsRegisteredPath(AssetDatabase.GUIDToAssetPath(guid))) return true;
            }
            return false;
        }

        [MenuItem(menuPath)]
        static void ConvertSelected()
        {
            foreach (var guid in Selection.assetGUIDs)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (IsRegisteredPath(path)) Export(path);
            }
        }

        public static void Export(string assetPath)
        {
            var registration = FindRegistration(assetPath);
            if (registration == null)
            {
                Debug.LogError(EditorL10n.Tr("Dynein: Unregistered graph extension: {0}", assetPath));
                return;
            }

            var graph = registration.load(assetPath);
            if (graph == null)
            {
                Debug.LogError(EditorL10n.Tr("Dynein: Cannot load graph: {0}", assetPath));
                return;
            }

            var types = registration.types;

            // 変換対象ノードを収集(インデックスがランタイムのノード番号になる)。
            // 変数ノード・定数ノードは参照へインライン化するので対象外
            var flowNodes = CollectFlowNodes(graph, assetPath);

            // Auto 型オプションを接続から解決してポート・runtimeType を確定させる
            // (エディタ側の解決結果が未保存でも、接続が同じなら同じ結果になる)
            TypeAutoAdaptation.Apply(graph);

            // エラーがあれば既存の .flow を上書きしない(壊れた出力で動き続けるより、止めて直してもらう)
            var initializers = VariableInitializers.Collect(graph);
            if (FlowGraphDiagnostics.ReportForExport(graph, assetPath, AssetDatabase.LoadMainAssetAtPath(assetPath), initializers)) return;

            var indexByNode = BuildNodeIndices(flowNodes, out int nodeCount);

            int entry = flowNodes.FindIndex(n => n.runtimeType == "Start");
            if (entry < 0)
            {
                Debug.LogError(EditorL10n.Tr("Dynein: Cannot convert a graph without a Start node: {0}", assetPath));
                return;
            }

            var nodeDataList = new List<object?>(nodeCount);
            foreach (var node in flowNodes)
            {
                if (node is GetMembers members) ExportMembers(members, indexByNode, types, assetPath, nodeDataList);
                else nodeDataList.Add(ExportNode(node, indexByNode, types, assetPath));
            }

            var root = new Dictionary<string, object?>
            {
                ["format"] = (long)GraphDefinition.formatVersion,
                ["name"] = Path.GetFileNameWithoutExtension(assetPath),
                ["entry"] = (long)indexByNode[flowNodes[entry]],
            };
            // imports: 変数(サブグラフメンバ)とノードのアセット参照は正確なパス、
            // 型名文字列は名前からの検索でパスを解決する
            var importsByName = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var variables = ExportVariables(graph, types, assetPath, importsByName, indexByNode, initializers);
            if (variables.Count > 0) root["variables"] = variables;
            CollectNodeImports(flowNodes, importsByName, assetPath);
            if (importsByName.Count > 0)
            {
                var importList = new List<object?>();
                foreach (var pair in importsByName)
                {
                    var import = new Dictionary<string, object?> { ["name"] = pair.Key, ["path"] = ToImportPath(pair.Value, assetPath) };
                    // 子だけを移動・リネームしたとき、インポータが探し直すための手掛かり
                    var guid = AssetDatabase.AssetPathToGUID(pair.Value, AssetPathToGUIDOptions.OnlyExistingAssets);
                    if (guid.Length > 0) import["guid"] = guid;
                    importList.Add(import);
                }
                root["imports"] = importList;
            }
            root["nodes"] = nodeDataList;

            var outputPath = Path.ChangeExtension(assetPath, "." + GraphRuntimeAssetImporter.extension);
            File.WriteAllText(outputPath, GraphJson.Serialize(root, pretty: true) + "\n");
            AssetDatabase.ImportAsset(outputPath);
            Debug.Log(EditorL10n.Tr("Dynein: Converted: {0}", outputPath));
        }

        /// <summary>
        /// ノードが参照するサブグラフを imports へ集める。
        /// アセット直接参照(New の Asset オプション等)は正確なパス、
        /// 型名文字列(GraphType / New のオプション、Call 系 target の文字列定数)は名前検索でパスを解決する。
        /// インポータがこれをアセット参照へ解決し、実行時の型名解決とビルド包含が自動化される
        /// (ホストへの手動登録は不要になる)。名前は「.flow のファイル名(拡張子なし)」と一致させる規約。
        /// </summary>
        static void CollectNodeImports(List<FlowNodeBase> nodes, IDictionary<string, string> imports, string assetPath)
        {
            var names = new List<string>();
            var assets = new List<GraphRuntimeAsset>();
            foreach (var node in nodes)
            {
                node.CollectGraphTypeNames(names);
                node.CollectGraphAssets(assets);
            }
            foreach (var asset in assets)
            {
                if (asset != null) imports[asset.name] = AssetDatabase.GetAssetPath(asset);
            }
            foreach (var name in names)
            {
                if (name.Length == 0 || imports.ContainsKey(name)) continue;
                var path = FindFlowAssetPath(name, assetPath);
                if (path == null)
                {
                    Debug.LogWarning(EditorL10n.Tr("Dynein: Cannot find the .flow asset for subgraph \"{0}\". Convert the subgraph first; until then, runtime resolution depends on the host's graphTypes ({1})", name, assetPath));
                    continue;
                }
                imports[name] = path;
            }
        }

        /// <summary>
        /// imports に書き出すパス。変換元 .flow からの相対パスにする
        /// (親子を含むフォルダごと移動しても、再インポート時のパス解決が保たれる)。
        /// インポータは相対パスに加え、旧形式の "Assets/" 始まりも受理する
        /// </summary>
        static string ToImportPath(string targetPath, string assetPath)
        {
            var baseDirectory = (Path.GetDirectoryName(assetPath) ?? "").Replace('\\', '/');
            if (baseDirectory.Length == 0) return targetPath;
            return Path.GetRelativePath(baseDirectory, targetPath).Replace('\\', '/');
        }

        /// <summary>型名に対応する .flow アセットのパスを探す。複数該当は変換元と同じフォルダを優先</summary>
        static string? FindFlowAssetPath(string name, string assetPath)
        {
            var candidates = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets($"t:{nameof(GraphRuntimeAsset)} {name}"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == name) candidates.Add(path);
            }
            if (candidates.Count == 0)
            {
                // まだインポートされていない可能性(同時変換など): 同じフォルダの想定パスがディスクにあればそれを使う
                var sibling = Path.Combine(Path.GetDirectoryName(assetPath) ?? "", name + "." + GraphRuntimeAssetImporter.extension).Replace('\\', '/');
                return File.Exists(sibling) ? sibling : null;
            }
            if (candidates.Count == 1) return candidates[0];

            candidates.Sort(StringComparer.Ordinal);
            var directory = (Path.GetDirectoryName(assetPath) ?? "").Replace('\\', '/');
            foreach (var candidate in candidates)
            {
                if ((Path.GetDirectoryName(candidate) ?? "").Replace('\\', '/') == directory) return candidate;
            }
            Debug.LogWarning(EditorL10n.Tr("Dynein: Multiple .flow assets match subgraph \"{0}\"; using {1} ({2})", name, candidates[0], assetPath));
            return candidates[0];
        }

        /// <summary>
        /// 変換対象ノードを収集する(順序 = ランタイムのノード番号の並び)。
        /// assetPath が null なら未対応ノードの警告を出さない(追従表示など読み取り用途)
        /// </summary>
        static List<FlowNodeBase> CollectFlowNodes(Graph graph, string? assetPath)
        {
            var flowNodes = new List<FlowNodeBase>();
            foreach (var node in graph.GetNodes())
            {
                switch (node)
                {
                    case FlowNodeBase flowNode:
                        flowNodes.Add(flowNode);
                        break;
                    case IVariableNode _:
                    case IConstantNode _:
                        break; // 接続先の入力側でインライン化される
                    default:
                        if (assetPath != null) Debug.LogWarning(EditorL10n.Tr("Dynein: Skipped unsupported node {0} ({1})", node.GetType().Name, assetPath));
                        break;
                }
            }
            return flowNodes;
        }

        /// <summary>
        /// 編集グラフのノード → ランタイムのノード番号。Export と実行中ノード表示で共有する。
        /// totalNodeCount は展開後の総数で、`.flow` の nodeCount と一致するべき値
        /// (一致しないときは編集後に未変換なので、呼び出し側が表示を諦める)
        /// </summary>
        internal static Dictionary<INode, int> BuildNodeIndices(Graph graph, out int totalNodeCount)
            => BuildNodeIndices(CollectFlowNodes(graph, null), out totalNodeCount);

        static Dictionary<INode, int> BuildNodeIndices(List<FlowNodeBase> nodes, out int totalNodeCount)
        {
            var result = new Dictionary<INode, int>(nodes.Count);
            totalNodeCount = 0;
            foreach (var node in nodes)
            {
                result[node] = totalNodeCount;
                totalNodeCount += node is GetMembers members ? members.expandedNodeCount : 1;
            }
            return result;
        }

        /// <summary>登録済みの編集グラフ拡張子(".flowgraph" 等)。隣の編集アセット探索に使う</summary>
        internal static IEnumerable<string> RegisteredExtensions
        {
            get
            {
                foreach (var registration in registrations) yield return registration.extension;
            }
        }

        /// <summary>登録済み拡張子の編集グラフを読み込む。未登録・読み込み失敗なら null</summary>
        internal static Graph? LoadRegistered(string path)
        {
            var registration = FindRegistration(path);
            return registration?.load(path);
        }

        /// <summary>そのグラフ型が Register 済みか(ツールバー要素の表示判定)</summary>
        internal static bool IsRegisteredGraphType(Type? graphType)
        {
            if (graphType == null) return false;
            foreach (var registration in registrations)
            {
                if (registration.graphType.IsAssignableFrom(graphType)) return true;
            }
            return false;
        }

        static void ExportMembers(GetMembers node, Dictionary<INode, int> indexByNode, GraphTypeSystem types, string assetPath, List<object?> result)
        {
            node.ValidateOnExport(types, assetPath);
            var input = ObjectNodeValidation.FindInputPort(node, "object");
            var source = input == null ? null : ExportInput(input, indexByNode, types, assetPath);
            for (int i = 0; i < node.expandedNodeCount; i++)
            {
                result.Add(ExportMemberRead(node, i, source));
            }
        }

        static Dictionary<string, object?> ExportMemberRead(GetMembers node, int index, Dictionary<string, object?>? source)
        {
            var data = new Dictionary<string, object?>
            {
                ["type"] = "GetMember",
                ["params"] = new Dictionary<string, object?> { ["member"] = node.MemberName(index) },
            };
            // Obsolete slots remain addressable but cannot read a changed member through an old typed wire.
            if (node.CanRead(index) && source != null)
                data["inputs"] = new Dictionary<string, object?> { ["object"] = source };
            return data;
        }

        static Dictionary<string, object?> ExportNode(FlowNodeBase node, Dictionary<INode, int> indexByNode, GraphTypeSystem types, string assetPath)
        {
            node.ValidateOnExport(types, assetPath); // 警告のみ(変換は続行)
            node.ValidatePortTypes(assetPath);

            var data = new Dictionary<string, object?> { ["type"] = node.runtimeType };

            var parameters = new Dictionary<string, object?>();
            node.ExportParams(parameters);
            if (parameters.Count > 0) data["params"] = parameters;

            // 型付き入力ポート → inputs。可変個ポート(名前が数字)は配列にまとめる
            var inputs = new Dictionary<string, object?>();
            var variadicName = node.variadicInputsName;
            SortedDictionary<int, object?>? variadic = null;
            foreach (var port in node.GetInputPorts())
            {
                if (port.DataType == typeof(Untyped)) continue;
                if (!node.ShouldExportInput(port)) continue;
                var entry = ExportInput(port, indexByNode, types, assetPath);
                if (entry == null) continue; // 埋め込み不可の型の未接続ポート(入力なし扱い)
                if (variadicName != null && int.TryParse(port.Name, out var variadicIndex))
                {
                    variadic ??= new SortedDictionary<int, object?>();
                    variadic[variadicIndex] = entry;
                }
                else
                {
                    inputs[port.Name] = entry;
                }
            }
            if (variadic != null) inputs[variadicName!] = new List<object?>(variadic.Values);
            if (inputs.Count > 0) data["inputs"] = inputs;

            // 型なし出力ポート = 実行接続 → next
            var next = new List<object?>();
            foreach (var port in node.GetOutputPorts())
            {
                if (port.DataType != typeof(Untyped)) continue;
                next.Add((long)ResolveExecTarget(port, indexByNode, assetPath));
            }
            if (next.Count > 0) data["next"] = next;

            return data;
        }

        static Dictionary<string, object?>? ExportInput(IPort port, Dictionary<INode, int> indexByNode, GraphTypeSystem types, string assetPath)
        {
            var connected = port.FirstConnectedPort;
            if (connected != null)
            {
                var sourceNode = connected.GetNode();
                switch (sourceNode)
                {
                    case IVariableNode variableNode when variableNode.Variable != null:
                        return new Dictionary<string, object?> { ["var"] = variableNode.Variable.Name };

                    case IConstantNode constantNode:
                        return ConstData(ReadConstantValue(constantNode), constantNode.DataType, types, port.Name, assetPath);

                    case FlowNodeBase source when indexByNode.TryGetValue(source, out var sourceIndex):
                        int output = TypedOutputIndex(source, connected);
                        return new Dictionary<string, object?>
                        {
                            ["node"] = (long)(sourceIndex + (source is GetMembers ? output : 0)),
                            ["port"] = (long)(source is GetMembers ? 0 : output),
                        };

                    default:
                        Debug.LogWarning(EditorL10n.Tr("Dynein: Cannot resolve the connection to input \"{0}\"; using its embedded value ({1})", port.Name, assetPath));
                        break;
                }
            }

            // 未接続: ポートに埋め込まれたリテラルを使う(埋め込み不可の型なら入力なし扱い)
            return ConstData(ReadPortValue(port), port.DataType, types, port.Name, assetPath);
        }

        /// <summary>接続元ノードの「型付き出力ポート」の中でのインデックス(= ランタイムの出力ポート番号)</summary>
        static int TypedOutputIndex(INode source, IPort target)
        {
            int index = 0;
            foreach (var port in source.GetOutputPorts())
            {
                if (port.DataType == typeof(Untyped)) continue;
                if (port.Name == target.Name) return index;
                index++;
            }
            Debug.LogWarning(EditorL10n.Tr("Dynein: Cannot resolve output port index for \"{0}\"", target.Name));
            return 0;
        }

        static int ResolveExecTarget(IPort port, Dictionary<INode, int> indexByNode, string assetPath)
        {
            var connected = port.FirstConnectedPort;
            if (connected == null) return -1;

            var targetNode = connected.GetNode();
            if (targetNode != null && indexByNode.TryGetValue(targetNode, out var index)) return index;

            Debug.LogWarning(EditorL10n.Tr("Dynein: Execution port \"{0}\" connects to a node that is not exported; treating it as disconnected ({1})", port.Name, assetPath));
            return -1;
        }

        /// <summary>
        /// 埋め込みリテラル。bool/int/float/string・enum・リテラル登録済みの値型以外は null を返す
        /// (呼び出し側で「入力なし」としてスキップする)。
        /// リテラル未登録の値型にゼロ以外の値が入っていたら、捨てることを警告する(実行時はゼロになる)
        /// </summary>
        static Dictionary<string, object?>? ConstData(object? value, Type? type, GraphTypeSystem types, string portName, string assetPath)
        {
            // GTK の enum 定数ノードは DataType に内部の EnumValueReference を返す場合がある。
            // 公開 TryGetValue が復元した実際の enum 型を使用する。
            if (value is Enum) type = value.GetType();
            if (type == null || !IsEmbeddableType(type, types))
            {
                WarnIfDropped(value, type, EditorL10n.Tr("input \"{0}\"", portName), assetPath);
                return null;
            }
            if (!types.TryGetName(type, out var typeName))
            {
                Debug.LogWarning(EditorL10n.Tr("Dynein: Input \"{0}\" has type {1}, which is not registered in the type system ({2})", portName, type.Name, assetPath));
                return null;
            }
            return new Dictionary<string, object?>
            {
                ["const"] = type.IsEnum ? Enum.Format(type, value ?? Enum.ToObject(type, 0), "G")
                    : types.HasLiteral(type) ? WriteLiteral(value, type, types) : value,
                ["type"] = typeName,
            };
        }

        /// <summary>リテラル登録済みの値型の値を JSON 値にする(値が読めなければゼロ値)</summary>
        static object? WriteLiteral(object? value, Type type, GraphTypeSystem types)
        {
            if (value == null || !type.IsInstanceOfType(value)) value = Activator.CreateInstance(type);
            types.TryWriteLiteral(value, out var json);
            return json;
        }

        /// <summary>書き出せない値型の値がゼロ以外なら警告する(.flow では宣言のみ / 入力なし = ゼロ開始になる)</summary>
        static void WarnIfDropped(object? value, Type? type, string what, string assetPath)
        {
            if (type == null || !type.IsValueType || value == null || !type.IsInstanceOfType(value)) return;
            if (Equals(value, Activator.CreateInstance(type))) return;
            Debug.LogWarning(EditorL10n.Tr("Dynein: Cannot export the value of {0} ({1}). Type {2} has no registered literal and will start at zero (register it with GraphTypeSystem.RegisterLiteral or construct it with Make) ({3})", what, value, type.Name, assetPath));
        }

        /// <summary>未接続の入力を定数として書き出せる型(直接入力できる型 + types を渡せばリテラル登録済みの値型)か</summary>
        internal static bool IsEmbeddableType(Type? type, GraphTypeSystem? types = null)
            => type != null && type != typeof(object)
               && (type == typeof(bool) || type == typeof(int) || type == typeof(float) || type == typeof(string) || type.IsEnum
                   || types?.HasLiteral(type) == true);

        static object? ReadPortValue(IPort port)
        {
            var type = port.DataType;
            if (type == typeof(bool)) { port.TryGetValue<bool>(out var v); return v; }
            if (type == typeof(int)) { port.TryGetValue<int>(out var v); return (long)v; }
            if (type == typeof(float)) { port.TryGetValue<float>(out var v); return v; }
            if (type == typeof(string)) { port.TryGetValue<string>(out var v); return v ?? ""; }
            // enum と値型(リテラル登録済みは書き出し、未登録はゼロ以外なら警告に使う)
            if (type != null && (type.IsEnum || type.IsValueType) && port.TryGetValue<object>(out var value)) return value;
            return null;
        }

        static object? ReadConstantValue(IConstantNode constant)
        {
            if (constant.TryGetValue<object>(out var enumValue) && enumValue is Enum) return enumValue;
            var type = constant.DataType;
            if (type == typeof(bool)) { constant.TryGetValue<bool>(out var v); return v; }
            if (type == typeof(int)) { constant.TryGetValue<int>(out var v); return (long)v; }
            if (type == typeof(float)) { constant.TryGetValue<float>(out var v); return v; }
            if (type == typeof(string)) { constant.TryGetValue<string>(out var v); return v ?? ""; }
            if (type != null && type.IsValueType && constant.TryGetValue<object>(out var value)) return value;
            return null;
        }

        /// <summary>
        /// Blackboard の変数定義を書き出す。型名は GraphTypeSystem の登録名。
        /// bool/int/float/string・enum・リテラル登録済みの値型はデフォルト値付き、それ以外の登録型は宣言のみ
        /// (値型はゼロ値、参照型は null で始まり、ホストの SetVariable 注入を前提とする)。
        /// GraphRuntimeAsset 型の変数は「サブグラフメンバ」: 実行開始時に自動 New される
        /// インスタンス変数(type=instance, value=型名)として書き出し、アセットを imports に加える。
        /// 並びは Blackboard の表示順(= 初期化式の評価順。ドラッグで並べ替えられる)。
        /// Set モードは On Enter を "init"、On Exit を "exit" に書く(定数も代入式として保持する)。
        /// </summary>
        static List<object?> ExportVariables(Graph graph, GraphTypeSystem types, string assetPath, IDictionary<string, string> imports,
            Dictionary<INode, int> indexByNode, Dictionary<string, List<IVariableNode>> initializers)
        {
            var list = new List<object?>();
            foreach (var variable in graph.GetVariables(SortMethod.Display))
            {
                var data = ExportVariable(variable, types, assetPath, imports);
                if (data == null) continue;
                if (initializers.TryGetValue(variable.Name, out var setNodes))
                    foreach (var setNode in setNodes)
                        ExportInitializer(setNode, data, indexByNode, types, assetPath);
                list.Add(data);
            }
            return list;
        }

        static Dictionary<string, object?>? ExportVariable(IVariable variable, GraphTypeSystem types, string assetPath, IDictionary<string, string> imports)
        {
            var type = variable.DataType;
            if (type == typeof(GraphRuntimeAsset))
            {
                variable.TryGetDefaultValue(out GraphRuntimeAsset asset);
                if (asset == null)
                {
                    Debug.LogWarning(EditorL10n.Tr("Dynein: Variable \"{0}\" has no subgraph asset (Default Value); exporting only its declaration, initially null ({1})", variable.Name, assetPath));
                    return VariableData(variable.Name, "instance");
                }
                imports[asset.name] = AssetDatabase.GetAssetPath(asset);
                return VariableData(variable.Name, "instance", asset.name);
            }
            if (type == typeof(bool))
            {
                variable.TryGetDefaultValue(out bool v);
                return VariableData(variable.Name, "bool", v);
            }
            if (type == typeof(int))
            {
                variable.TryGetDefaultValue(out int v);
                return VariableData(variable.Name, "int", (long)v);
            }
            if (type == typeof(float))
            {
                variable.TryGetDefaultValue(out float v);
                return VariableData(variable.Name, "float", v);
            }
            if (type == typeof(string))
            {
                variable.TryGetDefaultValue(out string v);
                return VariableData(variable.Name, "string", v ?? "");
            }
            if (type != null && types.TryGetName(type, out var typeName))
            {
                if (type.IsEnum)
                {
                    variable.TryGetDefaultValue<object>(out var enumValue);
                    return VariableData(variable.Name, typeName, Enum.Format(type, enumValue ?? Enum.ToObject(type, 0), "G"));
                }
                if (type.IsValueType)
                {
                    variable.TryGetDefaultValue<object>(out var value);
                    if (types.HasLiteral(type)) return VariableData(variable.Name, typeName, WriteLiteral(value, type, types));
                    // リテラル未登録の値型は宣言のみ(実行時はゼロ値)
                    WarnIfDropped(value, type, EditorL10n.Tr("variable \"{0}\"", variable.Name), assetPath);
                }
                // 参照型等はデフォルト値なしで宣言のみ
                return VariableData(variable.Name, typeName);
            }
            Debug.LogWarning(EditorL10n.Tr("Dynein: Skipped variable \"{0}\" because type {1} is not registered in the type system ({2})", variable.Name, type?.Name, assetPath));
            return null;
        }

        /// <summary>
        /// 開始・終了時の代入式を変数宣言へ書き込む。未接続の参照型は明示的な null。
        /// </summary>
        static void ExportInitializer(IVariableNode setNode, Dictionary<string, object?> data,
            Dictionary<INode, int> indexByNode, GraphTypeSystem types, string assetPath)
        {
            var port = VariableInitializers.ValuePort(setNode);
            if (port == null) return;
            var entry = ExportInput(port, indexByNode, types, assetPath);
            if (entry == null)
            {
                if (port.FirstConnectedPort != null) return; // 解決できない接続を null 代入にはしない
                entry = new Dictionary<string, object?> { ["const"] = null };
                if (port.DataType.IsValueType) entry["type"] = data["type"]; // 値型はゼロ値
            }
            data[VariableInitializers.IsOnExit(setNode) ? "exit" : "init"] = entry;
        }

        static Dictionary<string, object?> VariableData(string name, string type) => new()
        {
            ["name"] = name,
            ["type"] = type,
        };

        static Dictionary<string, object?> VariableData(string name, string type, object? value) => new()
        {
            ["name"] = name,
            ["type"] = type,
            ["value"] = value,
        };
    }

    /// <summary>登録済みグラフアセットの保存(インポート)を検知して自動変換する</summary>
    class FlowGraphPostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            // Refresh displayed schemas after a .flow is replaced, removed or moved. Do not save parent graphs.
            foreach (var paths in new[] { importedAssets, deletedAssets, movedAssets, movedFromAssetPaths })
                if (Array.Exists(paths, p => p.EndsWith(".flow", StringComparison.OrdinalIgnoreCase)))
                { FlowGraphExporter.RefreshEnabledGraphs(); break; }
            foreach (var path in importedAssets)
            {
                if (!FlowGraphExporter.IsRegisteredPath(path)) continue;
                var captured = path;
                // インポート処理中のアセット操作を避けるため、1フレーム遅らせて変換する
                EditorApplication.delayCall += () =>
                {
                    if (File.Exists(captured)) FlowGraphExporter.Export(captured);
                };
            }
        }
    }
}
