#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Reads an object's named member. Auto infers the output type from the member; Type can provide a hint
    /// for dynamic targets, but does not cast the runtime value.
    /// </para>
    /// <para>
    /// オブジェクトのメンバを名前で読む。Auto は接続元のメンバ型から out の具体型を解決する。 動的な対象には Type を補助指定できる。型指定は実行時のキャストではない。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class GetMember : FlowNodeBase
    {
        [SerializeField] string resolvedValueTypeName = "";
        public override string runtimeType => "GetMember";

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<string>("member").WithDisplayName("Member").Build();
            context.AddOption<ValueKind>("type").WithDisplayName("Type").WithDefaultValue(ValueKind.Auto).Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<object>("object").Build();
            var type = EffectiveValueType(resolvedValueTypeName);
            TrackPortType(context.AddOutputPort("out").WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel("out", type)).Build(), type);
        }

        public override bool RefreshAutoType()
            => RefreshValueType(ref resolvedValueTypeName, ObjectNodeValidation.ResolveMemberType(this, GetOption("member", "")));

        protected override string NodeIssue() => ObjectNodeValidation.MemberIssue(this, GetOption("member", ""), forWrite: false);

        protected internal override IEnumerable<(string optionLabel, string tooltip, Action<Rect> show)> ViewPickers()
        {
            yield return ("Member", EditorL10n.Tr("Select a member of the type connected to object"), _ => FlowNodeView.ShowMemberMenu(this, forWrite: false));
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            parameters["member"] = GetOption("member", "");
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            Type? outType = null;
            foreach (var port in GetOutputPorts())
            {
                if (port.DataType == typeof(Untyped)) continue;
                outType = port.DataType;
                break;
            }
            ObjectNodeValidation.ValidateMember(this, GetOption("member", ""), forWrite: false, outType, types, assetPath);
        }
    }

    /// <summary>
    /// <para>
    /// Expands readable members into output ports in the editor. Each output is exported as a GetMember
    /// runtime node.
    /// </para>
    /// <para>
    /// 編集時にメンバを展開する。保存時は各出力を既存の GetMember に変換する(format 1)。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class GetMembers : FlowNodeBase
    {
        [Serializable]
        internal sealed class MemberPort
        {
            public string name = "";
            public string typeName = "";
            public bool available;
            [NonSerialized] public Type? type; // 発見したメンバの型(保存済みスロットでは未設定)
        }

        // Append-only slots: name/type changes never recycle another member's port ID.
        [SerializeField] List<MemberPort> members = new();
        [NonSerialized] string? resolutionError;
        public override string runtimeType => "GetMembers"; // Authoring only; never written to .flow.
        internal int expandedNodeCount => Math.Max(1, members.Count);
        internal string MemberName(int index) => index < members.Count ? members[index].name : "";
        internal bool CanRead(int index)
            => resolutionError == "" && index < members.Count && members[index].available;

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<GraphRuntimeAsset>("schema")
                .WithDisplayName("Subgraph Schema (optional)")
                .WithTooltip(EditorL10n.Tr("Specify when connections alone cannot identify the subgraph type, such as a Race winner"))
                .Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<object>("object").Build();
            for (int i = 0; i < members.Count; i++)
            {
                var member = members[i];
                var type = TypeNames.Resolve(member.typeName);
                var label = member.available && type != null ? member.name : member.name + EditorL10n.Tr(" [Missing / Changed]");
                context.AddOutputPort("member" + i).WithDataType(type ?? typeof(object))
                    .WithDisplayName(label).WithTooltip(member.name + " : " + member.typeName).Build();
            }
        }

        public override bool RefreshAutoType()
        {
            var discovered = Discover(out resolutionError);
            return discovered != null && Reconcile(discovered);
        }

        /// <summary>接続・スキーマから現在のメンバを読む(グラフは変更しない)。読めなければ null と理由</summary>
        List<MemberPort>? Discover(out string error)
        {
            var discovered = new List<MemberPort>();
            try
            {
                var types = FlowGraphExporter.TypesFor(Graph);
                var source = ObjectNodeValidation.FindInputPort(this, "object")?.FirstConnectedPort;
                // Blackboard GraphRuntimeAsset variables export as instances; literal assets and
                // GraphDefinition values do not. A schema describes an instance, never constructs it.
                if (source?.DataType == typeof(GraphDefinition)
                    || (source?.DataType == typeof(GraphRuntimeAsset) && source.GetNode() is not IVariableNode))
                    throw new InvalidOperationException(EditorL10n.Tr("Connect an instance to object, not a graph definition or asset"));
                var connectedSchema = FindSchema(source);
                if (connectedSchema != null)
                {
                    ReadSchema(connectedSchema, types, discovered);
                }
                else if (source?.DataType != null && !ObjectNodeValidation.UsesSchema(source.DataType))
                {
                    // A concrete connected C# type is authoritative. The optional subgraph schema
                    // must not silently replace its ports when both are present.
                    ReadType(source.DataType, discovered);
                }
                else
                {
                    var fallbackSchema = GetOption<GraphRuntimeAsset?>("schema", null);
                    if (fallbackSchema != null) ReadSchema(fallbackSchema, types, discovered);
                    else throw new InvalidOperationException(EditorL10n.Tr("Connect a concrete type. Specify Subgraph Schema only when the subgraph type cannot be inferred"));
                }
                error = "";
                return discovered;
            }
            catch (Exception e) when (e is GraphFormatException || e is InvalidOperationException || e is AmbiguousMatchException)
            {
                // Keep the last layout when a wire is temporarily removed or a schema cannot be loaded.
                // Export disables these reads until the schema resolves again.
                error = e.Message;
                return null;
            }
        }

        /// <summary>
        /// 保存済みスロットと発見したメンバの対応付け(グラフは変更しない)。
        /// match はスロットごとの対応先(discovered の添字。なければ -1)、claimed は対応済みの発見メンバ。
        /// 1. 同名・同型 → そのスロットを使う(同じものが複数あれば先頭)
        /// 2. 旧型が解決不能(移動・改名で [MovedFrom] なし)→ 同名メンバへその場で追従し、接続を保つ
        /// 3. 旧型が解決できて型が違う → 対応なし(旧スロットは Missing のまま残り、新スロットが末尾に追加される)
        /// </summary>
        (int[] match, bool[] claimed) Match(List<MemberPort> discovered)
        {
            var claimed = new bool[discovered.Count];
            var match = new int[members.Count];
            for (int i = 0; i < members.Count; i++)
            {
                var type = TypeNames.Resolve(members[i].typeName);
                match[i] = type == null ? -1 : Claim(members[i].name, type);
            }
            for (int i = 0; i < members.Count; i++)
                if (match[i] < 0 && TypeNames.Resolve(members[i].typeName) == null) match[i] = Claim(members[i].name, null);
            return (match, claimed);

            // まだ対応付いていない同名の発見メンバを確保する(type が null なら型を問わない)
            int Claim(string name, Type? type)
            {
                for (int j = 0; j < discovered.Count; j++)
                    if (!claimed[j] && discovered[j].name == name && (type == null || discovered[j].type == type))
                    {
                        claimed[j] = true;
                        return j;
                    }
                return -1;
            }
        }

        /// <summary>Match の結果をスロットへ反映する。保存名は移行なしで解決できないときだけ書き直す</summary>
        bool Reconcile(List<MemberPort> discovered)
        {
            bool changed = false;
            var (match, claimed) = Match(discovered);
            for (int i = 0; i < members.Count; i++)
            {
                var old = members[i];
                int j = match[i];
                if (j >= 0 && !TypeNames.IsCurrent(old.typeName))
                {
                    if (TypeNames.Resolve(old.typeName) == null)
                        Debug.Log(EditorL10n.Tr("Dynein: GetMembers: Updated the unresolved type {1} of {0} to {2}", old.name, old.typeName, discovered[j].typeName));
                    old.typeName = discovered[j].typeName;
                    changed = true;
                }
                bool available = j >= 0;
                if (old.available == available) continue;
                old.available = available;
                changed = true;
            }
            for (int j = 0; j < discovered.Count; j++)
            {
                if (claimed[j]) continue;
                members.Add(discovered[j]);
                changed = true;
            }
            return changed;
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            // 接続済みの Missing スロットはエクスポートエラー(FlowGraphDiagnostics)。一時的な未解決は従来どおり警告
            if (resolutionError != "")
                Debug.LogWarning(EditorL10n.Tr("Dynein: GetMembers: {0}. Existing ports are retained and outputs will be null ({1})", resolutionError ?? EditorL10n.Tr("Type is unresolved"), assetPath));
        }

        /// <summary>
        /// 接続済みで対応するメンバがないスロット(削除・型変更されたメンバ)をエラーにする。
        /// 同名のメンバが現在あれば、接続を付け替える修正ボタンを付ける。
        /// OnGraphChanged の時点ではまだ Reconcile 前のことがある(遅延 Apply の変更では OnGraphChanged が
        /// 再度呼ばれない)ため、保存済みの available ではなく、その場で Match した結果で判定する
        /// </summary>
        internal void CollectErrors(List<FlowGraphDiagnostics.Error> errors)
        {
            var discovered = Discover(out _);
            if (discovered == null) return;
            var match = Match(discovered).match;
            for (int i = 0; i < members.Count; i++)
            {
                var port = GetOutputPortByName("member" + i);
                if (port == null || !port.IsConnected || match[i] >= 0) continue;
                int from = i;
                bool current = discovered.Exists(m => m.name == members[from].name);
                var action = current ? new GraphLogAction(EditorL10n.Tr("Rewire to the current {0} port", members[i].name), _ => Rewire(from)) : null;
                errors.Add(new FlowGraphDiagnostics.Error(
                    EditorL10n.Tr("GetMembers: {0} ({1}) was removed or its type changed. ", members[i].name, members[i].typeName)
                    + (current ? EditorL10n.Tr("Use the fix button to rewire to the current port") : EditorL10n.Tr("Disconnect the port")), port, action));
            }
        }

        /// <summary>from スロットの接続を、同名で現在使えるスロットへ移す(押した時点では Apply 済み)</summary>
        void Rewire(int from)
        {
            int to = members.FindIndex(m => m.available && m.name == members[from].name);
            var source = GetOutputPortByName("member" + from);
            var target = to < 0 ? null : GetOutputPortByName("member" + to);
            if (source == null || target == null) return;
            var inputs = new List<IPort>();
            source.GetConnectedPorts(inputs);
            Graph.UndoBeginRecordGraph(EditorL10n.Tr("Dynein: Rewire GetMembers"));
            try
            {
                foreach (var input in inputs)
                {
                    Graph.Disconnect(source, input);
                    Graph.Connect(target, input);
                }
            }
            finally
            {
                Graph.UndoEndRecordGraph();
            }
        }

        static MemberPort Description(string name, Type type) => new()
        {
            name = name,
            typeName = TypeNames.Of(type),
            available = true,
            type = type,
        };

        static bool Supported(Type type)
            => !type.IsByRef && !type.IsPointer && !type.IsByRefLike && !type.ContainsGenericParameters;

        internal static void ReadType(Type type, List<MemberPort> result)
        {
            var candidates = new SortedDictionary<string, Type>(StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            void Collect(Type current)
            {
                foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public))
                    if (Supported(field.FieldType)) candidates[field.Name] = field.FieldType;
                foreach (var property in current.GetProperties(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (property.GetGetMethod() == null || property.GetIndexParameters().Length != 0 || !Supported(property.PropertyType)) continue;
                    // Match the runtime's field-first, name-based resolution; skip ambiguous properties.
                    if (current.GetField(property.Name, BindingFlags.Instance | BindingFlags.Public) != null) continue;
                    try { current.GetProperty(property.Name, BindingFlags.Instance | BindingFlags.Public); }
                    catch (AmbiguousMatchException) { ambiguous.Add(property.Name); continue; }
                    if (candidates.TryGetValue(property.Name, out var previous) && previous != property.PropertyType)
                        ambiguous.Add(property.Name);
                    candidates[property.Name] = property.PropertyType;
                }
            }
            Collect(type);
            if (type.IsInterface) foreach (var parent in type.GetInterfaces()) Collect(parent);
            foreach (var pair in candidates)
                if (!ambiguous.Contains(pair.Key)) result.Add(Description(pair.Key, pair.Value));
        }

        internal static void ReadSchema(GraphRuntimeAsset schema, GraphTypeSystem types, List<MemberPort> result)
        {
            if (GraphJson.Deserialize(schema.json) is not Dictionary<string, object?> root)
                throw new InvalidOperationException(EditorL10n.Tr("Invalid schema root"));
            if (!root.TryGetValue("variables", out var value)) return; // Empty graph is a valid schema.
            if (value is not List<object?> variables) throw new InvalidOperationException(EditorL10n.Tr("Invalid schema variables"));
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in variables)
            {
                if (entry is not Dictionary<string, object?> variable
                    || !variable.TryGetValue("name", out var n) || n is not string name || name.Length == 0 || !names.Add(name)
                    || !variable.TryGetValue("type", out var t) || t is not string typeName)
                    throw new InvalidOperationException(EditorL10n.Tr("Invalid or duplicate schema member declaration"));
                if (!types.TryGetType(typeName, out var type))
                    throw new InvalidOperationException(EditorL10n.Tr("Schema type {0} is not registered in this Flow Set", typeName));
                result.Add(Description(name, type));
            }
        }

        internal static GraphRuntimeAsset? FindSchema(IPort? port)
        {
            // 接続先が未確定の編集途中でも、循環するワイヤーで探索を続けない。
            HashSet<INode>? visited = null;
            while (port?.GetNode() is { } node)
            {
                if (node is IVariableNode variable && variable.Variable?.DataType == typeof(GraphRuntimeAsset)
                    && variable.Variable.TryGetDefaultValue(out GraphRuntimeAsset asset)) return asset;
                if (node is IConstantNode constant && constant.TryGetValue<GraphRuntimeAsset>(out var literal)) return literal;
                if (node is not (New or Call or CallWith or Spawn or GraphType)) return null;

                visited ??= new HashSet<INode>();
                if (!visited.Add(node)) return null;
                string input = node switch { New => "type", GraphType => "asset", _ => "target" };
                port = node.GetInputPortByName(input)?.FirstConnectedPort;
                if (port == null && node is New create && create.GetNodeOptionByName("asset") is { } option
                    && option.TryGetValue<GraphRuntimeAsset>(out var selected)) return selected;
            }
            return null;
        }
    }

    /// <summary>
    /// <para>
    /// Writes a named member of an object. The value port follows the resolved member type and accepts
    /// dynamic object inputs for runtime conversion. When the member type is unknown, the connected value
    /// type is retained for display and validation. Struct targets are read-only.
    /// </para>
    /// <para>
    /// オブジェクトのメンバへ名前で書き込む。 value の型は、選んだメンバの型に合わせる。メンバの型が分かれば、その型の入力になり (bool / int / float / string / enum
    /// は直接入力も可)、object 型(動的な値)の接続も受ける(実行時に変換)。 メンバの型が分からない間は object 入力で、接続値の具体型を表示・検証用に保持する。
    /// struct(値型)対象への書き込みは不可(Get のみ)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class SetMember : FlowNodeBase
    {
        [SerializeField] string connectedValueTypeName = "";
        /// <summary>最後に解決したメンバの型(object の切断中・メンバ不明の間も保持する)</summary>
        [SerializeField] string memberValueTypeName = "";

        public override string runtimeType => "SetMember";

        protected override bool showsTypeStatus => true;

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<string>("member").WithDisplayName("Member").Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("object").Build();
            if (TypeNames.Resolve(memberValueTypeName) is { } memberType)
                TrackPortType(context.AddInputPort("value").WithDataType(memberType).WithDisplayName(TypeLabel("value", memberType)).Build(), memberType);
            else
                AddObjectInputPort(context, "value", TypeNames.Resolve(connectedValueTypeName));
        }

        public override bool RefreshAutoType()
        {
            bool changed = false;
            var memberType = ObjectNodeValidation.ResolveMemberType(this, GetOption("member", ""));
            if (memberType != null && TypeNames.Resolve(memberValueTypeName) != memberType)
            {
                memberValueTypeName = TypeNames.Of(memberType);
                changed = true;
            }
            var source = ObjectNodeValidation.FindInputPort(this, "value")?.FirstConnectedPort;
            if (source != null && TypeNames.Resolve(connectedValueTypeName) != source.DataType)
            {
                connectedValueTypeName = TypeNames.Of(source.DataType);
                changed = true;
            }
            return changed;
        }

        protected internal override bool AcceptsObjectSource(IPort input) => input.Name == "value";

        protected override string NodeIssue() => ObjectNodeValidation.MemberIssue(this, GetOption("member", ""), forWrite: true);

        protected internal override IEnumerable<(string optionLabel, string tooltip, Action<Rect> show)> ViewPickers()
        {
            yield return ("Member", EditorL10n.Tr("Select a writable member of the type connected to object"), _ => FlowNodeView.ShowMemberMenu(this, forWrite: true));
        }

        /// <summary>Exports an unconnected value only when its member type supports embedded literals.</summary>
        public override bool ShouldExportInput(IPort port)
            => port.Name != "value" || port.FirstConnectedPort != null
               || FlowGraphExporter.IsEmbeddableType(port.DataType, FlowGraphExporter.TypesFor(Graph));

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            parameters["member"] = GetOption("member", "");
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            var valuePort = ObjectNodeValidation.FindInputPort(this, "value");
            var valueType = valuePort?.FirstConnectedPort?.DataType;
            if (valueType == null && !FlowGraphExporter.IsEmbeddableType(valuePort?.DataType, types))
                Debug.LogWarning(EditorL10n.Tr("Dynein: SetMember: value is not connected. Connect a constant or data output ({0})", assetPath));
            ObjectNodeValidation.ValidateMember(this, GetOption("member", ""), forWrite: true, valueType, types, assetPath);
        }
    }

    /// <summary>
    /// <para>
    /// Constructs a registered value type from its data members. With base connected, copies the base value
    /// and overrides only connected members; without base, uses each member input or embedded value. The
    /// original value is never modified.
    /// </para>
    /// <para>
    /// 登録済みの値型をデータメンバから作る。base 接続時はそのコピーに接続したメンバだけを上書きし、未接続時は各入力・入力欄の値から作る。元の値は変更しない。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Make : FlowNodeBase
    {
        /// <summary>最後に解決した値型(型システムは Graph から引くため、ポート定義用に保持する)</summary>
        [SerializeField] string resolvedTypeName = "";

        public override string runtimeType => "Make";

        protected override bool showsTypeStatus => true;

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<string>("type").WithDisplayName("Type").Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            var type = TypeNames.Resolve(resolvedTypeName);
            TrackPortType(context.AddInputPort<object>("base").WithDisplayName(TypeLabel("base", type))
                .WithTooltip(EditorL10n.Tr("When connected, only connected members are overwritten in a copy of this value")).Build(), type);
            if (type != null)
            {
                foreach (var (name, memberType) in GraphMemberAccess.DataMembers(type))
                    context.AddInputPort(name).WithDataType(memberType).Build();
            }
            TrackPortType(context.AddOutputPort("out").WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel("out", type)).Build(), type);
        }

        Type? ResolveOption(string name)
            => name.Length != 0 && FlowGraphExporter.TypesFor(Graph).TryGetType(name, out var type) && IsMakeable(type) ? type : null;

        /// <summary>Make の対象: 値型で、プリミティブ・enum 以外</summary>
        static bool IsMakeable(Type type) => type.IsValueType && !type.IsPrimitive && !type.IsEnum;

        /// <summary>
        /// Infers and sets Type from a connected registered value type when Type is empty; retains the previous
        /// ports while the type is unresolved.
        /// </summary>
        public override bool RefreshAutoType()
        {
            var name = GetOption("type", "");
            var type = ResolveOption(name);
            if (name.Length == 0
                && ObjectNodeValidation.FindInputPort(this, "base")?.FirstConnectedPort?.DataType is { } baseType && IsMakeable(baseType)
                && FlowGraphExporter.TypesFor(Graph).TryGetName(baseType, out var baseName) && TryWriteOption("type", baseName))
                type = baseType;
            if (type == null || TypeNames.Resolve(resolvedTypeName) == type) return false;
            resolvedTypeName = TypeNames.Of(type);
            return true;
        }

        protected override string NodeIssue()
        {
            var name = GetOption("type", "");
            if (name.Length == 0) return "Type is not specified";
            return ResolveOption(name) == null ? $"\"{name}\" is not a registered value type" : "";
        }

        protected internal override IEnumerable<(string optionLabel, string tooltip, Action<Rect> show)> ViewPickers()
        {
            yield return ("Type", EditorL10n.Tr("Select a value type registered in the type system"), _ =>
            {
                var types = FlowGraphExporter.TypesFor(Graph);
                var current = GetOption("type", "");
                var candidates = new List<(string name, Type type)>();
                foreach (var type in types.registeredTypes)
                    if (IsMakeable(type) && types.TryGetName(type, out var name)) candidates.Add((name, type));
                candidates.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                var menu = new GenericMenu();
                foreach (var (name, type) in candidates)
                    menu.AddItem(new GUIContent($"{name} ({type.Name})"), name == current, () => SetOptionFromView("type", name, EditorL10n.Tr("Select Make type")));
                if (candidates.Count == 0) menu.AddDisabledItem(new GUIContent(EditorL10n.Tr("No candidates. Register value types in the Flow Set with RegisterType")));
                menu.ShowAsContext();
            });
        }

        protected internal override bool usesInputFieldDisabling => true;

        /// <summary>
        /// Disables unconnected member input fields when base is connected, since their values are not
        /// exported.
        /// </summary>
        protected internal override string ViewInputFieldDisabledReason(IPort input)
            => input.Name != "base" && ObjectNodeValidation.FindInputPort(this, "base")?.FirstConnectedPort != null
                ? EditorL10n.Tr("Not used while base is connected. Connect only the members to change; the others retain their base values") : "";

        /// <summary>With base connected, exports only connected members; all others retain their base values.</summary>
        public override bool ShouldExportInput(IPort port)
        {
            if (port.Name == "base" || port.FirstConnectedPort != null) return true;
            return ObjectNodeValidation.FindInputPort(this, "base")?.FirstConnectedPort == null;
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            parameters["type"] = GetOption("type", "");
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (NodeIssue() is { Length: > 0 } issue)
            {
                Debug.LogWarning(EditorL10n.Tr("Dynein: Make: {0} ({1})", EditorL10n.Status(issue), assetPath));
                return;
            }
            var type = ResolveOption(GetOption("type", ""));
            var baseType = ObjectNodeValidation.FindInputPort(this, "base")?.FirstConnectedPort?.DataType;
            if (baseType != null && baseType != typeof(object) && baseType != type)
                Debug.LogWarning(EditorL10n.Tr("Dynein: Make({0}): base is connected to {1}; connect {2} instead ({3})", GetOption("type", ""), baseType.Name, type!.Name, assetPath));
        }
    }
}
