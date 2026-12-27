#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Static member validation for object nodes during export. Warnings are issued for missing members or
    /// incompatible types only when the connected static type is known. Dynamic object and IGraphObject
    /// values are checked at runtime.
    /// </para>
    /// <para>
    /// オブジェクトモデルノードのエクスポート時検証(警告のみ)。 接続元の静的型が具体型のときだけメンバの存在と型変換可否を検査する。 object ポートや
    /// IGraphObject(サブグラフインスタンス)経由は動的型なので対象外 (TypeScript の any に相当。実行時警告に任せる)。
    /// </para>
    /// </summary>
    public static class ObjectNodeValidation
    {
        internal static bool UsesSchema(Type type)
            => type == typeof(object) || type == typeof(GraphRuntimeAsset) || type == typeof(GraphDefinition)
               || typeof(IGraphObject).IsAssignableFrom(type);

        // Read schema metadata only; never evaluate a host getter while editing.
        public static Type? ResolveMemberType(FlowNodeBase node, string member)
        {
            if (string.IsNullOrEmpty(member)) return null;
            var source = FindInputPort(node, "object")?.FirstConnectedPort;
            var type = source?.DataType;
            if (type == null) return null;
            if (!UsesSchema(type))
                return GraphMemberAccess.TryGetMemberType(type, member, out var result) ? result : null;
            return SchemaMembers(node, source)?.Find(m => m.name == member)?.type;
        }

        // スキーマを特定できない場合は null。読み込めない場合は候補なし。
        static List<GetMembers.MemberPort>? SchemaMembers(FlowNodeBase node, IPort? source)
        {
            var schema = GetMembers.FindSchema(source);
            if (schema == null) return null;
            var members = new List<GetMembers.MemberPort>();
            try { GetMembers.ReadSchema(schema, FlowGraphExporter.TypesFor(node.Graph), members); }
            catch (Exception e) when (e is GraphFormatException or InvalidOperationException)
            {
                members.Clear();
            }
            return members;
        }

        /// <summary>
        /// メンバ選択(Member ▼)の候補。object 入力に繋いだ具体型のメンバ、動的な対象ならサブグラフのスキーマの変数。
        /// 読み方は GetMembers と同じ(public インスタンスのフィールド・getter 付きプロパティ。名前順)。
        /// forWrite なら書き込めるメンバだけ(struct 対象は候補なし)。決められなければ空
        /// </summary>
        internal static List<GetMembers.MemberPort> MemberCandidates(FlowNodeBase node, bool forWrite)
        {
            var source = FindInputPort(node, "object")?.FirstConnectedPort;
            var type = source?.DataType;
            if (type == null) return new();
            if (UsesSchema(type)) return SchemaMembers(node, source) ?? new();

            var members = new List<GetMembers.MemberPort>();
            try { GetMembers.ReadType(type, members); }
            catch (Exception e) when (e is InvalidOperationException or AmbiguousMatchException)
            {
                members.Clear();
            }
            if (forWrite) members.RemoveAll(m => type.IsValueType || !GraphMemberAccess.CanSet(type, m.name));
            return members;
        }

        /// <summary>
        /// Member 欄の名前が、接続した型(またはサブグラフのスキーマ)に無いときの表示文言。
        /// 候補を決められない(未接続・動的 object 等)ときと Member 未指定のときは空。
        /// 名前は勝手に置き換えず、表示して修復を促す
        /// </summary>
        internal static string MemberIssue(FlowNodeBase node, string member, bool forWrite)
        {
            if (string.IsNullOrEmpty(member)) return "";
            var source = FindInputPort(node, "object")?.FirstConnectedPort;
            var type = source?.DataType;
            if (type == null) return "";
            if (UsesSchema(type))
            {
                var members = SchemaMembers(node, source);
                return members == null || members.Exists(m => m.name == member) ? "" : "Unknown member: " + member;
            }
            // C# 型は実行時と同じ名前解決で判定する(候補一覧は曖昧なメンバを除くため使わない)
            if (!GraphMemberAccess.TryGetMemberType(type, member, out _)) return "Unknown member: " + member;
            if (forWrite && (type.IsValueType || !GraphMemberAccess.CanSet(type, member))) return "Member is not writable: " + member;
            return "";
        }

        public static IPort? FindInputPort(FlowNodeBase node, string name)
            => node.GetInputPortByName(name);

        /// <summary>Collects a connected string constant as a graph type name for imports.</summary>
        public static void CollectStringConstant(FlowNodeBase node, string portName, List<string> names)
        {
            if (FindInputPort(node, portName)?.FirstConnectedPort?.GetNode() is IConstantNode constant
                && constant.DataType == typeof(string)
                && constant.TryGetValue<string>(out var value)
                && !string.IsNullOrEmpty(value))
            {
                names.Add(value);
            }
        }

        public static void ValidateMember(FlowNodeBase node, string member, bool forWrite, Type? valuePortType, GraphTypeSystem types, string assetPath)
        {
            string label = node.GetType().Name;
            if (member.Length == 0)
            {
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: Member is not specified ({1})", label, assetPath));
                return;
            }
            var source = FindInputPort(node, "object")?.FirstConnectedPort;
            var sourceType = source?.DataType;
            if (sourceType == null || sourceType == typeof(object) || typeof(IGraphObject).IsAssignableFrom(sourceType)) return;
            // GraphRuntimeAsset 型の Blackboard 変数は、実行時にはサブグラフのインスタンスになる(アセット自体のメンバは見ない)
            if (sourceType == typeof(GraphRuntimeAsset) && source!.GetNode() is IVariableNode) return;
            if (forWrite && sourceType.IsValueType)
            {
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: SetMember cannot write to a struct ({1}); only Get is supported ({2})", label, sourceType.Name, assetPath));
                return;
            }
            if (!GraphMemberAccess.TryGetMemberType(sourceType, member, out var memberType))
            {
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: No public member \"{2}\" found on {1} (checked against the static connection type; works if the runtime type has the member) ({3})", label, sourceType.Name, member, assetPath));
                return;
            }
            if (valuePortType == null || valuePortType == typeof(object)) return;
            if (forWrite)
            {
                if (!types.CanConvert(valuePortType, memberType))
                    Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: Cannot convert {3} to member \"{1}\" ({2}) ({4})", label, member, memberType.Name, valuePortType.Name, assetPath));
            }
            else if (!types.CanConvert(memberType, valuePortType))
            {
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: Cannot convert member \"{1}\" ({2}) to output type {3} ({4})", label, member, memberType.Name, valuePortType.Name, assetPath));
            }
        }
    }

    /// <summary>
    /// <para>
    /// Resolves a graph definition from the asset input (asset or instance) or, if absent, the Name option.
    /// Its GraphRuntimeAsset port also exposes the subgraph asset type to the Blackboard.
    /// </para>
    /// <para>
    /// グラフ型(サブグラフ定義)を取得する。asset 入力(アセット / インスタンスも可)が優先、 未接続なら Name オプション(型名)で解決する。 GraphRuntimeAsset
    /// の型付きポートを持つ唯一のノードで、Blackboard の型リストに GraphRuntimeAsset(サブグラフメンバ用)を載せる役割も兼ねる。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class GraphType : FlowNodeBase
    {
        public override string runtimeType => "GraphType";

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<string>("name").WithDisplayName("Name").Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<GraphRuntimeAsset>("asset").Build();
            context.AddOutputPort<GraphDefinition>("out").Build();
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            parameters["name"] = GetOption("name", "");
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (GetOption("name", "").Length == 0 && ObjectNodeValidation.FindInputPort(this, "asset")?.FirstConnectedPort == null)
                Debug.LogWarning(EditorL10n.Tr("Dynein: GraphType: Neither Name nor asset input is specified ({0})", assetPath));
        }

        public override void CollectGraphTypeNames(List<string> names)
        {
            var name = GetOption("name", "");
            if (name.Length > 0) names.Add(name);
        }
    }

    /// <summary>
    /// <para>
    /// Creates a subgraph instance without running it. Priority: connected type input, Asset option, then
    /// Type name.
    /// </para>
    /// <para>
    /// サブグラフインスタンスを生成する(実行はしない)。指定の優先順: type 入力の接続 > Asset オプション(ピッカー) > Type オプション(型名)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class New : FlowNodeBase
    {
        public override string runtimeType => "New";

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<GraphRuntimeAsset>("asset").WithDisplayName("Asset").Build();
            context.AddOption<string>("type").WithDisplayName("Type").Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<GraphDefinition>("type").Build();
            context.AddOutputPort<GraphObject>("instance").Build();
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            var asset = GetOption<GraphRuntimeAsset?>("asset", null);
            parameters["type"] = asset != null ? asset.name : GetOption("type", "");
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            if (GetOption<GraphRuntimeAsset?>("asset", null) == null
                && GetOption("type", "").Length == 0
                && ObjectNodeValidation.FindInputPort(this, "type")?.FirstConnectedPort == null)
            {
                Debug.LogWarning(EditorL10n.Tr("Dynein: New: No type specified. Set Asset / Type or connect the type input ({0})", assetPath));
            }
        }

        public override void CollectGraphTypeNames(List<string> names)
        {
            if (GetOption<GraphRuntimeAsset?>("asset", null) != null) return; // アセット指定は CollectGraphAssets 側
            var name = GetOption("type", "");
            if (name.Length > 0) names.Add(name);
        }

        public override void CollectGraphAssets(List<GraphRuntimeAsset> assets)
        {
            var asset = GetOption<GraphRuntimeAsset?>("asset", null);
            if (asset != null) assets.Add(asset);
        }
    }

    /// <summary>
    /// <para>
    /// Calls a subgraph or C# object. A graph instance retains its members across calls; a graph definition
    /// or name creates a temporary instance. Reads results from the instance output with GetMember.
    /// </para>
    /// <para>
    /// サブグラフ / C# オブジェクトを実行する。target はインスタンス(状態が持続)・グラフ型または型名文字列 (一時インスタンスで関数呼び出し相当)・IGraphCallable な C#
    /// オブジェクトのいずれか。 実行した対象を instance 出力へ書く(戻り値はメンバを GetMember で読む)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Call : FlowNodeBase
    {
        public override string runtimeType => "Call";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            context.AddOutputPort<GraphObject>("instance").Build();
        }

        public override void CollectGraphTypeNames(List<string> names)
            => ObjectNodeValidation.CollectStringConstant(this, "target", names);
    }

    /// <summary>
    /// <para>
    /// Calls a target after writing arguments to its members. Args defines comma-separated member names;
    /// unconnected argument ports are omitted.
    /// </para>
    /// <para>
    /// 引数付きで呼び出す糖衣(SetMember の連結 + Call と等価)。 Args オプションにカンマ区切りでメンバ名を書くと、その数だけ値ポートが生える(ポートのラベル = メンバ名)。
    /// 未接続の引数ポートはエクスポートから除外される(その引数は渡されない)
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class CallWith : FlowNodeBase
    {
        public override string runtimeType => "CallWith";
        public override string? variadicInputsName => "values";

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<string>("args").WithDisplayName("Args").Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            var names = ParseArgs(GetOption("args", ""));
            for (int i = 0; i < names.Length; i++)
            {
                context.AddInputPort<object>(i.ToString()).WithDisplayName(names[i]).Build();
            }
            context.AddOutputPort<GraphObject>("instance").Build();
        }

        public override void ExportParams(Dictionary<string, object?> parameters)
        {
            // 未接続の引数ポートはエクスポートの values 配列から抜けるため、
            // 名前リストも接続済みポートのものだけを同じ順で書き、位置ずれを防ぐ
            var names = ParseArgs(GetOption("args", ""));
            var kept = new List<object?>();
            for (int i = 0; i < names.Length; i++)
            {
                if (IsArgConnected(i)) kept.Add(names[i]);
            }
            parameters["args"] = kept;
        }

        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            var names = ParseArgs(GetOption("args", ""));
            for (int i = 0; i < names.Length; i++)
            {
                if (!IsArgConnected(i))
                    Debug.LogWarning(EditorL10n.Tr("Dynein: CallWith: The value port for argument \"{0}\" is not connected; the argument will not be passed ({1})", names[i], assetPath));
            }
        }

        public override void CollectGraphTypeNames(List<string> names)
            => ObjectNodeValidation.CollectStringConstant(this, "target", names);

        bool IsArgConnected(int index)
            => ObjectNodeValidation.FindInputPort(this, index.ToString())?.FirstConnectedPort != null;

        static string[] ParseArgs(string args)
        {
            if (string.IsNullOrWhiteSpace(args)) return Array.Empty<string>();
            var result = new List<string>();
            foreach (var part in args.Split(','))
            {
                var trimmed = part.Trim();
                if (trimmed.Length > 0) result.Add(trimmed);
            }
            return result.ToArray();
        }
    }

    /// <summary>
    /// <para>
    /// Starts a target without waiting. The spawned execution can outlive the caller and stops on host
    /// cancellation. Use IsRunning or Join to observe completion.
    /// </para>
    /// <para>
    /// 対象を起動して待たずに進む(アクター起動)。対象の形態は Call と同じ。 起動したフローは呼び出し元グラフが終わっても動き続け、ホストのキャンセルで止まる。 完了の確認・合流は IsRunning
    /// / Join を使う
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Spawn : FlowNodeBase
    {
        public override string runtimeType => "Spawn";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
            context.AddOutputPort<GraphObject>("instance").Build();
        }

        public override void CollectGraphTypeNames(List<string> names)
            => ObjectNodeValidation.CollectStringConstant(this, "target", names);
    }

    /// <summary>
    /// <para>Starts graph targets or waits for existing operation handles; cancels and drains remaining work.</para>
    /// <para>グラフを並行起動するか既存の実行ハンドルを待ち、勝者決定後は残りの処理をキャンセルして後始末を待つ。</para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Race : FlowNodeBase
    {
        public enum ParticipantCount
        {
            [InspectorName("2")] Two = 2, [InspectorName("3")] Three = 3,
            [InspectorName("4")] Four = 4, [InspectorName("5")] Five = 5,
            [InspectorName("6")] Six = 6, [InspectorName("7")] Seven = 7,
            [InspectorName("8")] Eight = 8, [InspectorName("9")] Nine = 9,
            [InspectorName("10")] Ten = 10, [InspectorName("11")] Eleven = 11,
            [InspectorName("12")] Twelve = 12, [InspectorName("13")] Thirteen = 13,
            [InspectorName("14")] Fourteen = 14, [InspectorName("15")] Fifteen = 15,
            [InspectorName("16")] Sixteen = 16
        }
        public override string runtimeType => "Race";
        int Count => Mathf.Clamp((int)GetOption("count", ParticipantCount.Two), 2, 16);
        protected override void OnDefineOptions(IOptionDefinitionContext context)
            => context.AddOption<ParticipantCount>("count").WithDisplayName("Count").WithDefaultValue(ParticipantCount.Two).Build();
        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort("in").AsVertical().WithCapacity(PortCapacity.Multi).Build();
            for (int i = 0; i < Count; i++)
            {
                context.AddInputPort<object>("target" + i).WithDisplayName("Target " + (i + 1)).Build();
                context.AddOutputPort("finished" + i).WithDisplayName("Finished " + (i + 1)).WithCapacity(PortCapacity.Single).Build();
            }
            context.AddOutputPort<object>("winner").Build();
        }
        public override void ExportParams(Dictionary<string, object?> parameters) => parameters["count"] = Count;
        public override void CollectGraphTypeNames(List<string> names)
        {
            for (int i = 0; i < Count; i++) ObjectNodeValidation.CollectStringConstant(this, "target" + i, names);
        }
        public override void ValidateOnExport(GraphTypeSystem types, string assetPath)
        {
            for (int i = 0; i < Count; i++)
                if (ObjectNodeValidation.FindInputPort(this, "target" + i)?.FirstConnectedPort == null)
                    Debug.LogWarning(EditorL10n.Tr("Dynein: Race: Target {0} is not connected ({1})", i + 1, assetPath));
        }
    }

    /// <summary>
    /// <para>
    /// Tests whether a subgraph or execution handle is running.
    /// </para>
    /// <para>
    /// サブグラフまたは実行ハンドルが実行中か。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class IsRunning : FlowNodeBase
    {
        public override string runtimeType => "IsRunning";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort<object>("target").Build();
            context.AddOutputPort<bool>("out").Build();
        }
    }

    /// <summary>
    /// <para>
    /// Waits for all of one to eight subgraphs or execution handles to finish.
    /// </para>
    /// <para>
    /// 1〜8個のサブグラフまたは実行ハンドルの終了を待つ。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Join : FlowNodeBase
    {
        public enum ParticipantCount
        {
            [InspectorName("1")] One = 1, [InspectorName("2")] Two = 2,
            [InspectorName("3")] Three = 3, [InspectorName("4")] Four = 4,
            [InspectorName("5")] Five = 5, [InspectorName("6")] Six = 6,
            [InspectorName("7")] Seven = 7, [InspectorName("8")] Eight = 8
        }
        public override string runtimeType => "Join";
        int Count => Mathf.Clamp((int)GetOption("count", ParticipantCount.One), 1, 8);

        protected override void OnDefineOptions(IOptionDefinitionContext context)
            => context.AddOption<ParticipantCount>("count").WithDisplayName("Count").WithDefaultValue(ParticipantCount.One).Build();

        public override void ExportParams(Dictionary<string, object?> parameters) => parameters["count"] = Count;

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            for (int i = 0; i < Count; i++)
                context.AddInputPort<object>(i == 0 ? "target" : "target" + i)
                    .WithDisplayName("Target " + (i + 1)).Build();
        }
    }

    /// <summary>
    /// <para>
    /// Requests cancellation of a subgraph instance or an execution handle. Members survive cancellation;
    /// the next call starts from the beginning. A target that is not running is ignored.
    /// </para>
    /// <para>
    /// サブグラフインスタンスの実行中フローを停止する(ブランチキャンセル)。 停止されたフローは Cancelled で終了し、待っている側は続行する。 メンバは消えない(再 Call
    /// は最初から)。実行中でなければ素通り 実行ハンドルを渡した場合は、その1回の処理を停止する。
    /// </para>
    /// </summary>
    [Serializable]
    [Node("Core")]
    public class Cancel : FlowNodeBase
    {
        public override string runtimeType => "Cancel";

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            AddExecInputPort(context, "in");
            AddExecOutputPort(context, "out");
            context.AddInputPort<object>("target").Build();
        }
    }
}
