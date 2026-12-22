#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace Dynein
{
    /// <summary>変数デフォルト値の特殊解決(値がグラフ型名の文字列で、実行開始時に解決される)</summary>
    enum GraphVariableBinding
    {
        None,
        /// <summary>インスタンス変数(型 instance)。実行開始時に型を解決して自動 New する</summary>
        NewInstance,
        /// <summary>グラフ型変数(型 graph)。実行開始時に型を解決して GraphDefinition を格納する</summary>
        GraphType,
    }

    /// <summary>
    /// <para>
    /// Compiled executable graph definition. It is immutable and can be shared across executions. Parsing,
    /// type resolution, parameter conversion and data-cycle validation are performed at compilation; each
    /// run creates independent node instances.
    /// </para>
    /// <para>
    /// ランタイムフォーマット(JSONテキスト)をコンパイルした、実行可能なグラフ定義。 イミュータブルで、複数の実行(GraphRunner.Run)から共有できる。
    /// テキスト解析・型名解決・パラメータ/リテラルの型変換・入力バインディングの構築・ データノードの循環検出はコンパイル時に一度だけ行い、実行時はインスタンス生成のみになる。  フォーマット仕様は
    /// Documentation~/core-spec.ja.html §5 を参照。
    /// </para>
    /// </summary>
    public sealed class GraphDefinition
    {
        public string name { get; private set; } = "";
        public int entryIndex { get; private set; }
        public int nodeCount => nodes.Length;

        /// <summary>Type system of the registry used at compilation.</summary>
        public GraphTypeSystem types => registry.types;

        /// <summary>
        /// <para>
        /// Resolver for imported subgraphs, populated by GraphDefinitionCache rather than direct Compile calls.
        /// Resolution checks imports before context.graphTypes.
        /// </para>
        /// <para>
        /// この定義の imports(アセットが参照するサブグラフ)の解決先。GraphDefinitionCache が構築する (GraphDefinition.Compile
        /// を直接呼んだ場合は付かない)。 型名解決はまずここを見て、なければ context.graphTypes(ホスト提供)へフォールバックする。
        /// </para>
        /// </summary>
        public IGraphTypeResolver? imports { get; internal set; }

        /// <summary>Asset from which the definition was compiled, or null for directly compiled JSON.</summary>
        public GraphRuntimeAsset? sourceAsset { get; internal set; }

        /// <summary>コンパイルに使ったレジストリ。GraphRuntimeAsset 値からのグラフ型解決に使う</summary>
        internal NodeRegistry registry { get; }

        public const int formatVersion = 1;

        internal struct FieldValue
        {
            public FieldInfo field;
            public object? value;
        }

        internal struct CompiledNode
        {
            public NodeRegistry.Entry entry;
            public FieldValue[] fieldValues;
            public int[] next;
            public CompiledInputs inputs;
            public bool isData;
        }

        internal struct VariableDefault
        {
            public string name;
            public object? value;
            /// <summary>None 以外なら value はグラフ型名の文字列で、実行開始時に解決される</summary>
            public GraphVariableBinding binding;
            /// <summary>
            /// 実行開始時の代入式。毎回、宣言順に評価する。
            /// </summary>
            public InputSource? init;
            public InputSource? exit;
        }

        CompiledNode[] nodes = Array.Empty<CompiledNode>();
        internal VariableDefault[] variables = Array.Empty<VariableDefault>();

        readonly Dictionary<string, Type> declaredTypes = new();
        internal IReadOnlyDictionary<string, Type> variableTypes => declaredTypes;

        GraphDefinition(NodeRegistry registry) => this.registry = registry;

        public static GraphDefinition Compile(string jsonText, NodeRegistry registry, string fallbackName = "")
        {
            if (GraphJson.Deserialize(jsonText) is not Dictionary<string, object?> root)
                throw new GraphFormatException("The root is not an object");

            var version = GetLong(root, "format", -1);
            if (version != formatVersion)
                throw new GraphFormatException($"Unsupported format version {version} (supported: {formatVersion})");

            var definition = new GraphDefinition(registry);
            definition.name = root.TryGetValue("name", out var n) && n is string s && s.Length > 0 ? s : fallbackName;

            if (!root.TryGetValue("nodes", out var nodesValue) || nodesValue is not List<object?> nodeList)
                throw new GraphFormatException("Missing \"nodes\" array");

            definition.variables = definition.CompileVariables(root, nodeList.Count);

            var compiled = new CompiledNode[nodeList.Count];
            for (int i = 0; i < nodeList.Count; i++)
            {
                if (nodeList[i] is not Dictionary<string, object?> nodeDict)
                    throw new GraphFormatException($"nodes[{i}] is not an object");
                compiled[i] = CompileNode(nodeDict, i, nodeList.Count, registry);
            }

            ValidateExecTargets(compiled);
            DetectDataCycles(compiled);
            ValidateAssignments(definition.variables, compiled);
            definition.nodes = compiled;

            var entry = (int)GetLong(root, "entry", -1);
            if (entry < 0) entry = FindEntry(compiled);
            if (entry < 0 || entry >= compiled.Length)
                throw new GraphFormatException($"Entry node not found (entry={entry})");
            if (compiled[entry].isData)
                throw new GraphFormatException($"The entry node (nodes[{entry}]) is a data node. Specify a flow node");
            definition.entryIndex = entry;

            return definition;
        }

        VariableDefault[] CompileVariables(Dictionary<string, object?> root, int nodeCount)
        {
            if (!root.TryGetValue("variables", out var value) || value is not List<object?> list || list.Count == 0)
                return Array.Empty<VariableDefault>();

            var result = new VariableDefault[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is not Dictionary<string, object?> dict)
                    throw new GraphFormatException($"variables[{i}] is not an object");
                if (!dict.TryGetValue("name", out var nameValue) || nameValue is not string name || name.Length == 0)
                    throw new GraphFormatException($"variables[{i}] is missing \"name\"");
                if (!dict.TryGetValue("type", out var typeValue) || typeValue is not string typeName)
                    throw new GraphFormatException($"variables[{i}] ({name}) is missing \"type\"");
                if (!types.TryGetType(typeName, out var type))
                    throw new GraphFormatException($"variables[{i}] ({name}): Unregistered type \"{typeName}\". Register it with GraphTypeSystem.RegisterType");

                object? defaultValue;
                var binding = GraphVariableBinding.None;
                if (dict.TryGetValue("value", out var v) && v != null)
                {
                    // インスタンス / グラフ型変数の文字列値はグラフ型名。実行開始時に解決される
                    // (instance は自動 New、graph は GraphDefinition の格納)
                    if (v is string graphTypeName && (type == typeof(GraphObject) || type == typeof(GraphDefinition)))
                    {
                        defaultValue = graphTypeName;
                        binding = type == typeof(GraphObject) ? GraphVariableBinding.NewInstance : GraphVariableBinding.GraphType;
                    }
                    else
                    {
                        try
                        {
                            defaultValue = ConvertValue(v, type, types);
                        }
                        catch (Exception e) when (e is not GraphFormatException)
                        {
                            throw new GraphFormatException($"variables[{i}] ({name}): Cannot convert the default value to {typeName}: {e.Message}");
                        }
                    }
                }
                else
                {
                    defaultValue = DefaultFor(type);
                }
                // 開始・終了式: 入力と同じ 3 形態(const / var / node)。node はデータノードだけ(ValidateAssignments)
                InputSource? init = null;
                if (dict.TryGetValue("init", out var initValue) && initValue != null)
                    init = CompileInputSource(initValue, $"variables[{i}] ({name})", "init", nodeCount, types);
                InputSource? exit = null;
                if (dict.TryGetValue("exit", out var exitValue) && exitValue != null)
                    exit = CompileInputSource(exitValue, $"variables[{i}] ({name})", "exit", nodeCount, types);

                declaredTypes[name] = type;
                result[i] = new VariableDefault { name = name, value = defaultValue, binding = binding, init = init, exit = exit };
            }
            return result;
        }

        /// <summary>
        /// 開始・終了式が参照するノードがすべてデータノードか検証する(フローの実行経路に依存させない)。
        /// 参照先の入力もたどる(データノード同士の循環は DetectDataCycles で拒否済み)
        /// </summary>
        static void ValidateAssignments(VariableDefault[] variables, CompiledNode[] compiled)
        {
            // 開始・終了式から共有されるデータノードは一度だけ検証する。
            bool[]? visited = null;
            void Visit(int nodeIndex, int variableIndex)
            {
                visited ??= new bool[compiled.Length];
                if (visited[nodeIndex]) return;
                visited[nodeIndex] = true;
                if (!compiled[nodeIndex].isData)
                    throw new GraphFormatException($"variables[{variableIndex}] ({variables[variableIndex].name}): An entry or exit assignment expression references a flow node (nodes[{nodeIndex}]). Only data nodes are allowed");
                foreach (var source in compiled[nodeIndex].inputs.All())
                {
                    if (source is NodeOutputSource nodeOutput) Visit(nodeOutput.nodeIndex, variableIndex);
                }
            }

            for (int i = 0; i < variables.Length; i++)
            {
                if (variables[i].init is NodeOutputSource nodeOutput) Visit(nodeOutput.nodeIndex, i);
                if (variables[i].exit is NodeOutputSource exitOutput) Visit(exitOutput.nodeIndex, i);
            }
        }

        static object? DefaultFor(Type type)
        {
            if (type == typeof(bool)) return false;
            if (type == typeof(int)) return 0;
            if (type == typeof(float)) return 0f;
            if (type == typeof(string)) return "";
            if (type.IsEnum) return Enum.ToObject(type, 0);
            // 値型はゼロ値。参照型はデフォルト値なし(ホストが実行前に注入する前提)
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }

        static CompiledNode CompileNode(Dictionary<string, object?> nodeDict, int index, int totalCount, NodeRegistry registry)
        {
            if (!nodeDict.TryGetValue("type", out var typeValue) || typeValue is not string typeName)
                throw new GraphFormatException($"nodes[{index}] is missing \"type\"");

            var entry = registry.Get(typeName);
            bool isData = typeof(GraphDataNode).IsAssignableFrom(entry.type);

            // パラメータ: params のキーを public フィールドに対応させ、値の型変換までここで済ませる
            var fieldValues = Array.Empty<FieldValue>();
            if (nodeDict.TryGetValue("params", out var paramsValue) && paramsValue is Dictionary<string, object?> paramDict && paramDict.Count > 0)
            {
                fieldValues = new FieldValue[paramDict.Count];
                int fi = 0;
                foreach (var pair in paramDict)
                {
                    if (!entry.fields.TryGetValue(pair.Key, out var field))
                        throw new GraphFormatException($"nodes[{index}] ({typeName}): Unknown parameter \"{pair.Key}\"");
                    object? converted;
                    try
                    {
                        converted = ConvertValue(pair.Value, field.FieldType);
                    }
                    catch (Exception e) when (e is not GraphFormatException)
                    {
                        throw new GraphFormatException($"nodes[{index}] ({typeName}): Cannot convert parameter \"{pair.Key}\" to {field.FieldType.Name}: {e.Message}");
                    }
                    fieldValues[fi++] = new FieldValue { field = field, value = converted };
                }
            }

            var inputs = CompileInputs(nodeDict, index, typeName, totalCount, registry.types);

            // 実行接続: 実行出力ポート番号 → 遷移先ノードインデックス(-1 = 終了)
            var next = Array.Empty<int>();
            if (nodeDict.TryGetValue("next", out var nextValue) && nextValue is List<object?> nextList && nextList.Count > 0)
            {
                if (isData)
                    throw new GraphFormatException($"nodes[{index}] ({typeName}): A data node cannot have \"next\"");
                next = new int[nextList.Count];
                for (int i = 0; i < nextList.Count; i++)
                {
                    if (nextList[i] is not long target)
                        throw new GraphFormatException($"nodes[{index}] ({typeName}): next[{i}] is not an integer");
                    if (target < -1 || target >= totalCount)
                        throw new GraphFormatException($"nodes[{index}] ({typeName}): next[{i}]={target} is out of range");
                    next[i] = (int)target;
                }
            }

            return new CompiledNode { entry = entry, fieldValues = fieldValues, next = next, inputs = inputs, isData = isData };
        }

        static CompiledInputs CompileInputs(Dictionary<string, object?> nodeDict, int index, string typeName, int totalCount, GraphTypeSystem types)
        {
            if (!nodeDict.TryGetValue("inputs", out var value) || value is not Dictionary<string, object?> dict || dict.Count == 0)
                return CompiledInputs.empty;

            var result = new CompiledInputs();
            foreach (var pair in dict)
            {
                if (pair.Value is List<object?> list)
                {
                    var sources = new InputSource[list.Count];
                    for (int i = 0; i < list.Count; i++)
                    {
                        sources[i] = CompileInputSource(list[i], $"nodes[{index}] ({typeName})", $"{pair.Key}[{i}]", totalCount, types);
                    }
                    result.SetArray(pair.Key, sources);
                }
                else
                {
                    result.SetSingle(pair.Key, CompileInputSource(pair.Value, $"nodes[{index}] ({typeName})", pair.Key, totalCount, types));
                }
            }
            return result;
        }

        static InputSource CompileInputSource(object? value, string owner, string inputName, int totalCount, GraphTypeSystem types)
        {
            if (value is not Dictionary<string, object?> dict)
                throw new GraphFormatException($"{owner}: Input \"{inputName}\" is not an object");

            if (dict.TryGetValue("var", out var varName))
            {
                if (varName is not string variableName || variableName.Length == 0)
                    throw new GraphFormatException($"{owner}: Invalid \"var\" in input \"{inputName}\"");
                return new VariableSource(variableName);
            }

            if (dict.TryGetValue("node", out var nodeRef))
            {
                if (nodeRef is not long target || target < 0 || target >= totalCount)
                    throw new GraphFormatException($"{owner}: \"node\" in input \"{inputName}\" is out of range");
                int port = (int)GetLong(dict, "port", 0);
                return new NodeOutputSource((int)target, port);
            }

            if (dict.TryGetValue("const", out var constValue))
            {
                if (dict.TryGetValue("type", out var t) && t is string constTypeName)
                {
                    if (!types.TryGetType(constTypeName, out var type))
                        throw new GraphFormatException($"{owner}: Type \"{constTypeName}\" of input \"{inputName}\" is not registered");
                    try
                    {
                        constValue = constValue == null ? DefaultFor(type) : ConvertValue(constValue, type, types);
                    }
                    catch (Exception e) when (e is not GraphFormatException)
                    {
                        throw new GraphFormatException($"{owner}: Cannot convert the literal in input \"{inputName}\" to {constTypeName}: {e.Message}");
                    }
                }
                return new ConstSource(constValue);
            }

            throw new GraphFormatException($"{owner}: Input \"{inputName}\" has none of const / var / node");
        }

        /// <summary>実行遷移先がデータノードを指していないか検証</summary>
        static void ValidateExecTargets(CompiledNode[] compiled)
        {
            for (int i = 0; i < compiled.Length; i++)
            {
                foreach (var target in compiled[i].next)
                {
                    if (target >= 0 && compiled[target].isData)
                        throw new GraphFormatException($"Execution connection from nodes[{i}] points to a data node (nodes[{target}])");
                }
            }
        }

        /// <summary>データノード同士の参照サイクルを検出(pull 評価が無限再帰しないように)</summary>
        static void DetectDataCycles(CompiledNode[] compiled)
        {
            var state = new byte[compiled.Length]; // 0=未訪問 1=探索中 2=完了

            void Visit(int i)
            {
                if (state[i] == 2) return;
                if (state[i] == 1)
                    throw new GraphFormatException($"Circular data node reference (near nodes[{i}])");
                state[i] = 1;
                foreach (var source in compiled[i].inputs.All())
                {
                    if (source is NodeOutputSource nodeOutput && compiled[nodeOutput.nodeIndex].isData)
                    {
                        Visit(nodeOutput.nodeIndex);
                    }
                }
                state[i] = 2;
            }

            for (int i = 0; i < compiled.Length; i++)
            {
                if (compiled[i].isData) Visit(i);
            }
        }

        static int FindEntry(CompiledNode[] compiled)
        {
            for (int i = 0; i < compiled.Length; i++)
            {
                if (compiled[i].entry.typeName == "Start") return i;
            }
            return -1;
        }

        static long GetLong(Dictionary<string, object?> dict, string key, long defaultValue)
            => dict.TryGetValue(key, out var v) && v is long l ? l : defaultValue;

        /// <summary>JSON 値を targetType へ変換する。types を渡すと、リテラル登録済みの値型も読む</summary>
        internal static object? ConvertValue(object? value, Type targetType, GraphTypeSystem? types = null)
        {
            if (value == null) return null;
            if (targetType.IsInstanceOfType(value)) return value;
            if (types != null && types.TryReadLiteral(value, targetType, out var literal)) return literal;
            if (targetType.IsArray && value is List<object?> list)
            {
                var elementType = targetType.GetElementType()!;
                var array = Array.CreateInstance(elementType, list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    array.SetValue(ConvertValue(list[i], elementType), i);
                }
                return array;
            }
            if (targetType == typeof(float)) return Convert.ToSingle(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(double)) return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(int)) return checked((int)Convert.ToInt64(value, CultureInfo.InvariantCulture));
            if (targetType == typeof(long)) return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(bool)) return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(string)) return Convert.ToString(value, CultureInfo.InvariantCulture);
            if (targetType.IsEnum && value is string enumName) return Enum.Parse(targetType, enumName);
            return Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
        }

        /// <summary>実行1回分のノードインスタンス群を生成し、パラメータと入力バインディングを注入する</summary>
        internal GraphNodeCore[] CreateNodes(GraphInstance instance)
        {
            var result = new GraphNodeCore[nodes.Length];
            for (int i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i].entry.Create();
                foreach (var fv in nodes[i].fieldValues)
                {
                    fv.field.SetValue(node, fv.value);
                }
                node.instance = instance;
                node.inputs = nodes[i].inputs;
                result[i] = node;
            }
            return result;
        }

        /// <summary>実行出力ポート番号から遷移先ノードインデックスを返す(-1 = 終了)</summary>
        internal int NextIndex(int nodeIndex, int port)
        {
            if (port < 0) return -1;
            var next = nodes[nodeIndex].next;
            return port < next.Length ? next[port] : -1;
        }
    }
}
