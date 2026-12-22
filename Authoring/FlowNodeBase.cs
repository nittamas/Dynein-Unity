#nullable enable

using System;
using System.Collections.Generic;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace Dynein.Authoring
{
    /// <summary>
    /// <para>
    /// Base class for authoring nodes. runtimeType must match the registered runtime node type.
    /// ExportParams writes static settings; typed input port names become keys in inputs. Specify
    /// variadicInputsName to group numbered ports into an array.
    /// </para>
    /// <para>
    /// 編集ノードの基底。runtimeType はランタイムノードの登録名に対応する。ExportParams は静的設定を、型付き入力ポートの名前は inputs
    /// のキーを表す。variadicInputsName を指定すると番号付きポートを配列にまとめる。
    /// </para>
    /// </summary>
    [Serializable]
    public abstract class FlowNodeBase : Node
    {
        public abstract string runtimeType { get; }

        /// <summary>Name of the array that groups variadic inputs; null if the node has none.</summary>
        public virtual string? variadicInputsName => null;

        public virtual void ExportParams(Dictionary<string, object?> parameters) { }

        /// <summary>
        /// <para>
        /// Override to validate static input types during export. Report warnings only; export continues.
        /// Dynamic object inputs are checked at runtime.
        /// </para>
        /// <para>
        /// エクスポート時の検証(警告のみ・変換は続行する)。 ポート接続の静的型を使った検査を各ノードがオーバーライドして実装する。 object ポート経由(動的型)は検査対象外(実行時警告に任せる)。
        /// </para>
        /// </summary>
        public virtual void ValidateOnExport(GraphTypeSystem types, string assetPath) { }

        /// <summary>Collects referenced graph type names for the exported imports.</summary>
        public virtual void CollectGraphTypeNames(List<string> names) { }

        /// <summary>Collects directly referenced graph assets for precise paths in imports.</summary>
        public virtual void CollectGraphAssets(List<GraphRuntimeAsset> assets) { }

        /// <summary>
        /// <para>
        /// Resolves the effective type from connections. Return true when it changes so the caller can redefine
        /// the ports.
        /// </para>
        /// <para>
        /// 型自動適応: Type オプションが Auto のノードが、接続済み入力の型から自分の型を解決する。 解決結果が変わったら true を返す(呼び出し側が DefineNode
        /// でポートを再定義する)。 グラフ変更後(TypeAutoAdaptation)とエクスポート時に呼ばれる。
        /// </para>
        /// </summary>
        public virtual bool RefreshAutoType() => false;

        // Keep the user's type preference separate from the inferred effective type.
        [SerializeField] string lastTypePreference = "";
        [SerializeField] bool adaptedTypePreference;
        [NonSerialized] string typeIssue = "";
        [NonSerialized] Type? inferenceSource;
        [NonSerialized] string[] inferencePorts = Array.Empty<string>();
        [NonSerialized] bool constantTypeWarning;
        /// <summary>Override to disable widening to a broader connected type when that type is unsupported.</summary>
        protected virtual bool widensOnConnection => true;

        /// <summary>
        /// Type = Auto のノードが、入力 input へ今の型より広い型 source(int ポートへの float)の接続を受け付けるか。
        /// 受け付けた接続は、直後の型自動適応でノード全体を source 型へ広げる
        /// </summary>
        internal bool AcceptsAutoWidening(IPort input, Type source)
            => widensOnConnection && input.DataType != null && IsWidening(source, input.DataType)
               && lastTypePreference.EndsWith(":Auto", StringComparison.Ordinal)
               && (inferencePorts.Length == 0 || Array.IndexOf(inferencePorts, input.Name) >= 0);

        /// <summary>
        /// <para>
        /// Return true only for inputs that can handle dynamic object values by resolving or converting them at
        /// runtime.
        /// </para>
        /// <para>
        /// 型付き入力へ object 型(動的な値)の接続を受け付けるか。実行時に実際の値を変換して使う入力だけ true にする (SetMember.value)
        /// </para>
        /// </summary>
        protected internal virtual bool AcceptsObjectSource(IPort input) => false;

        /// <summary>
        /// <para>
        /// Returns option-row picker buttons. optionLabel identifies the displayed option; show receives the
        /// button bounds in panel coordinates.
        /// </para>
        /// <para>
        /// ノード上 UI: オプション行の右端に置く ▼ ボタン(FlowNodeView)。 optionLabel はオプションの表示名(行の特定に使う)。show
        /// はボタンの位置(パネル座標)を受けて候補を出す
        /// </para>
        /// </summary>
        protected internal virtual IEnumerable<(string optionLabel, string tooltip, Action<Rect> show)> ViewPickers()
            => Array.Empty<(string, string, Action<Rect>)>();

        /// <summary>Returns fixed notes shown beside the specified input ports.</summary>
        protected internal virtual IEnumerable<(string inputPortName, string text)> ViewPortNotes()
            => Array.Empty<(string, string)>();

        /// <summary>Returns a tooltip explaining why the input field is disabled, or an empty string to enable it.</summary>
        protected internal virtual string ViewInputFieldDisabledReason(IPort input) => "";

        /// <summary>Whether the view should monitor connections to update disabled input fields.</summary>
        protected internal virtual bool usesInputFieldDisabling => false;

        /// <summary>
        /// <para>
        /// Called when the user edits an input field, excluding Undo/Redo. The graph is locked: record the edit
        /// here and apply changes in RefreshAutoType.
        /// </para>
        /// <para>
        /// ユーザーが入力ポートの入力欄の値を編集した(Undo / Redo 由来は除く)。 OnGraphChanged 中(グラフ変更ロック中)に呼ばれるので、ここでは記録だけして
        /// RefreshAutoType で反映する
        /// </para>
        /// </summary>
        protected internal virtual void OnInputValueEdited(string portName) { }

        /// <summary>Returns a stable node-specific issue for the subtitle, or an empty string.</summary>
        protected virtual string NodeIssue() => "";

        /// <summary>Whether to display type status in the subtitle.</summary>
        protected virtual bool showsTypeStatus => lastTypePreference.Length != 0;
        internal bool HasTypeStatus => showsTypeStatus || GetNodeOptionByName("type") != null || GetNodeOptionByName("from") != null;

        static Type? KindType<T>(T kind) where T : struct, Enum
            => Enum.TryParse<ValueKind>(kind.ToString(), out var value) ? ValueType(value) : null;

        protected T EffectiveOption<T>(string name, T fallback, T resolved) where T : struct, Enum
        {
            var option = GetOption(name, fallback);
            return option.ToString() == "Auto" || (adaptedTypePreference && lastTypePreference == name + ":" + option)
                ? resolved : option;
        }

        /// <summary>
        /// Checks assignment compatibility, int-to-float conversion, and int/float-to-string conversion. Use
        /// IsInferenceCompatible for type inference.
        /// </summary>
        public static bool IsCompatible(Type? target, Type? source)
        {
            if (target == null || source == null) return true;
            return IsInferenceCompatible(target, source) || IsStringification(target, source);
        }

        /// <summary>
        /// Checks assignment compatibility and int-to-float widening, excluding stringification from type
        /// inference.
        /// </summary>
        public static bool IsInferenceCompatible(Type target, Type source)
            => target.IsAssignableFrom(source) || IsWidening(target, source);

        /// <summary>Whether the types represent the supported numeric widening conversion (int to float).</summary>
        public static bool IsWidening(Type target, Type source)
            => target == typeof(float) && source == typeof(int);

        /// <summary>Whether the types represent supported implicit stringification (int or float to string).</summary>
        public static bool IsStringification(Type target, Type source)
            => target == typeof(string) && (source == typeof(int) || source == typeof(float));

        protected bool RefreshOption<T>(string name, T fallback, ref T resolved, T inferred) where T : struct, Enum
        {
            var option = GetOption(name, fallback);
            string optionName = option.ToString();
            bool auto = optionName == "Auto";
            string preference = name + ":" + optionName;
            bool changed = lastTypePreference != preference;
            if (changed)
            {
                lastTypePreference = preference;
                adaptedTypePreference = false;
                if (!auto) resolved = option;
            }
            if (inferred.ToString() == "Auto")
            {
                if (inferenceSource != null) typeIssue = "Unsupported input type: " + inferenceSource.Name;
                return changed;
            }
            var current = auto || adaptedTypePreference ? resolved : option;
            if (EqualityComparer<T>.Default.Equals(current, inferred)
                || current.ToString() == "Object") return changed;
            // Auto は接続中で最も広い型(inferred)に従う。明示指定は、今の型で受けられる入力
            // (Float に対する int)なら保持する(RefreshValueType と同じ規則)
            if (!auto && KindType(current) is { } currentType && KindType(inferred) is { } inferredType
                && IsInferenceCompatible(currentType, inferredType)) return changed;
            resolved = inferred;
            adaptedTypePreference = !auto;
            // 明示指定が接続に対して成立せず再推論したときは、Type 欄を実効型へ書き戻す。
            // 書き戻せた場合は欄 = 実効型なので、優先指定の記憶も新しい値に揃えてユーザー変更と区別する
            if (adaptedTypePreference && TryWriteOption(name, inferred))
            {
                lastTypePreference = name + ":" + inferred;
                adaptedTypePreference = false;
            }
            return true;
        }

        /// <summary>
        /// <para>
        /// Writes the effective type to an option during type adaptation; leaves Auto untouched and does not
        /// write during export.
        /// </para>
        /// <para>
        /// Type 欄へ実効型を書き戻す。Auto は書き換えない(自動確定を永久固定へ変えない)。 TypeAutoAdaptation の delayCall
        /// 経路でだけ許可される(エクスポート中は読み取り専用)。
        /// </para>
        /// </summary>
        protected bool TryWriteOption<T>(string name, T value)
        {
            if (!TypeAutoAdaptation.optionWriteEnabled || value == null || (value is Enum && value.ToString() == "Auto")) return false;
            try
            {
                var option = GetNodeOptionByName(name);
                if (option == null) return false;
                if (option.TryGetValue<T>(out var current) && EqualityComparer<T>.Default.Equals(current, value)) return true;
                return option.TrySetValue(value);
            }
            catch (Exception e)
            {
                if (optionWriteWarning) return false;
                optionWriteWarning = true;
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: Failed to update Type to the effective type ({1})", GetType().Name, e.GetBaseException().Message));
                return false;
            }
        }

        [NonSerialized] bool optionWriteWarning;

        protected static Type? ValueType(ValueKind kind) => kind switch
        {
            ValueKind.Bool => typeof(bool), ValueKind.Int => typeof(int),
            ValueKind.Float => typeof(float), ValueKind.String => typeof(string),
            ValueKind.Object => typeof(object), _ => null,
        };

        protected Type? EffectiveValueType(string resolvedName, ValueKind legacy = ValueKind.Auto,
            ValueKind fallback = ValueKind.Auto)
            => ResolveValueType(GetOption("type", fallback), resolvedName, legacy);

        Type? ResolveValueType(ValueKind option, string resolvedName, ValueKind legacy)
        {
            if (option != ValueKind.Auto && !(adaptedTypePreference && lastTypePreference == "type:" + option))
                return ValueType(option);
            return string.IsNullOrEmpty(resolvedName) ? ValueType(legacy) : TypeNames.Resolve(resolvedName);
        }

        protected bool RefreshValueType(ref string resolvedName, Type? inferred, ValueKind legacy = ValueKind.Auto,
            ValueKind fallback = ValueKind.Auto)
        {
            var option = GetOption("type", fallback);
            string preference = "type:" + option;
            bool changed = preference != lastTypePreference;
            if (changed)
            {
                lastTypePreference = preference;
                adaptedTypePreference = false;
                if (option != ValueKind.Auto) resolvedName = TypeNames.Of(ValueType(option));
            }
            var current = ResolveValueType(option, resolvedName, legacy);
            if (option == ValueKind.Object && current == typeof(object)) typeIssue = "";
            if (current != null && typeIssue.Length != 0 && InputsAcceptType(current)) typeIssue = "";
            if (inferred == null || inferred == typeof(object)) return changed;
            // Auto は接続中で最も広い型(inferred)に従う(切断で残った入力に合わせて狭まる。全部外せば前回の型を保持)。
            // 明示指定は、今の型で受けられる入力なら保持する(explicit Object は無制限のまま)
            if (current == inferred
                || (option != ValueKind.Auto && current != null && IsInferenceCompatible(current, inferred))) return changed;
            resolvedName = TypeNames.Of(inferred);
            adaptedTypePreference = option != ValueKind.Auto;
            // 欄に対応する選択肢(Bool/Int/Float/String)がある型だけ書き戻す。enum・class 等の具体型は
            // ValueKind に無いので欄は触らず、具体型はポート表示と保存フィールドで保持する(Object へ丸めない)
            var kind = ToValueKindFromType(inferred);
            if (adaptedTypePreference && kind is { } primitive && primitive != ValueKind.Object && TryWriteOption("type", primitive))
            {
                lastTypePreference = "type:" + primitive;
                adaptedTypePreference = false;
            }
            return true;
        }

        public static string TypeLabel(string name, Type? type)
        {
            string label = type == typeof(bool) ? "Bool" : type == typeof(int) ? "Int"
                : type == typeof(float) ? "Float" : type == typeof(string) ? "String"
                : type?.Name ?? EditorL10n.Tr("Unresolved");
            return name + " (" + label + ")";
        }

        /// <summary>Whether the port was defined with an unresolved type.</summary>
        public static bool IsUnresolvedPort(IPort port)
            => portTypes.TryGetValue(port, out var state) && state.unresolved;

        // Build() と GetInputPorts()/GetOutputPorts() は同じ GTK ポートモデルを返す。
        // 再定義でポートが再利用される場合も、毎回状態を更新する。弱参照なので閉じたグラフを保持しない。
        sealed class PortTypeState { public bool unresolved; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IPort, PortTypeState> portTypes = new();

        internal static bool HasTrackedPortType(IPort port) => portTypes.TryGetValue(port, out _);

        /// <summary>
        /// Call after building a typed port. Use null for an unresolved type, or typeof(object) for a resolved dynamic port.
        /// </summary>
        public static void TrackPortType(IPort port, Type? resolvedType)
        {
            portTypes.GetValue(port, _ => new PortTypeState()).unresolved = resolvedType == null;
        }

        public virtual bool ShouldExportInput(IPort port) => true;

        /// <summary>
        /// GTK はポートを object → 具体型へ再定義しても、代入互換を理由に埋め込み定数 Constant&lt;object&gt; を残す
        /// (6.7 でも同じ。TrySetDataType も同じ保持規則を通る)。そこへ入れた boxed 値(int / float / enum 等)は
        /// 保存・再読込で消えるため、型付き定数へ作り直す。
        /// 公開 API に定数を作り直す口がないため、ここだけ GTK 内部へのリフレクションを使う。
        /// 値は新しい型に適合すれば引き継ぐ。TypeAutoAdaptation.Apply の最後に全ノードへ適用する。作り直したら true。
        /// enum ポートの型が別の enum へ変わったときも、GTK は古い enum 型の EnumConstant を残す
        /// (入力欄に古い値が出て、選び直すと型検査の例外になる)。これも新しい enum 型の定数(既定値)へ作り直す
        /// </summary>
        internal bool FixRetainedObjectConstants()
        {
            bool fixedAny = false;
            foreach (var port in GetInputPorts())
            {
                if (port.DataType == null || port.DataType == typeof(object) || port.DataType == typeof(Untyped)) continue;
                try
                {
                    var portClass = port.GetType();
                    var constant = portClass.GetProperty("EmbeddedValue")?.GetValue(port);
                    if (constant == null) continue;
                    // EnumConstant.EnumType(TypeHandle)は書式違いで別物に見えることがあるので、解決した Type で比べる
                    var enumType = constant.GetType().GetProperty("EnumType")?.GetValue(constant);
                    bool staleEnum = port.DataType.IsEnum && enumType != null
                                     && !Equals(enumType.GetType().GetMethod("Resolve", Type.EmptyTypes)?.Invoke(enumType, null), port.DataType);
                    if (!staleEnum && !Equals(constant.GetType().GetProperty("Type")?.GetValue(constant), typeof(object))) continue;
                    port.TryGetValue<object>(out var previous);
                    var nodeModel = portClass.GetProperty("NodeModel")!.GetValue(port)!;
                    var graphModel = nodeModel.GetType().GetProperty("GraphModel")!.GetValue(nodeModel)!;
                    var handle = portClass.GetProperty("DataTypeHandle")!.GetValue(port);
                    var replacement = graphModel.GetType().GetMethod("CreateConstantValue")!.Invoke(graphModel, new[] { handle });
                    // 作り直しても object 定数になる型は対象外(毎回「変更あり」になってビュー通知が繰り返されるのを防ぐ)
                    if (replacement == null || Equals(replacement.GetType().GetProperty("Type")?.GetValue(replacement), typeof(object))) continue;
                    if (previous != null && port.DataType.IsInstanceOfType(previous))
                        replacement.GetType().GetProperty("ObjectValue")!.SetValue(replacement, previous);
                    replacement.GetType().GetProperty("OwnerModel")!.SetValue(replacement, port);
                    var constants = nodeModel.GetType().GetProperty("InputConstantsById")!.GetValue(nodeModel)!;
                    var key = portClass.GetProperty("UniqueName")!.GetValue(port);
                    constants.GetType().GetProperty("Item")!.SetValue(constants, replacement, new[] { key });
                    fixedAny = true;
                }
                catch (Exception e)
                {
                    if (constantTypeWarning) return fixedAny;
                    constantTypeWarning = true;
                    Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: Failed to update the input constant type. Check Graph Toolkit compatibility ({1})", GetType().Name, e.GetBaseException().Message));
                }
            }
            return fixedAny;
        }

        bool InputsAcceptType(Type type)
        {
            foreach (var port in GetInputPorts())
            {
                if (port.DataType == typeof(Untyped)) continue;
                if (inferencePorts.Length != 0 && Array.IndexOf(inferencePorts, port.Name) < 0) continue;
                var source = port.FirstConnectedPort?.DataType;
                if (source != null && source != typeof(object) && !IsCompatible(type, source)) return false;
            }
            return true;
        }

        /// <summary>型の問題をサブタイトルに表示する。表示が変わったら true</summary>
        internal bool UpdateTypeStatus()
        {
            if (!showsTypeStatus) return false;
            string issue = typeIssue;
            foreach (var port in GetInputPorts())
            {
                if (port.DataType == typeof(Untyped)) continue;
                var source = port.FirstConnectedPort?.DataType;
                if (source == null || source == typeof(object) || port.DataType == null || IsCompatible(port.DataType, source)) continue;
                issue = "Type mismatch: " + source.Name + " / " + port.DataType.Name;
                break;
            }
            // 不明なメンバ等を優先して表示する(型不一致はその結果のことが多い)
            if (NodeIssue() is { Length: > 0 } nodeIssue) issue = nodeIssue;
            // GTK の Subtitle は空文字を null で返すことがあるので同一視する(毎回「変更あり」→ビュー通知の繰り返しを防ぐ)
            if ((Subtitle ?? "") == issue) return false;
            Subtitle = issue;
            return true;
        }

        public void ValidatePortTypes(string assetPath)
        {
            if (typeIssue.Length != 0)
                Debug.LogWarning(EditorL10n.Tr("Dynein: {0}: {1} ({2})", GetType().Name, EditorL10n.Status(typeIssue), assetPath));
            foreach (var port in GetInputPorts())
            {
                if (port.DataType == typeof(Untyped)) continue;
                var source = port.FirstConnectedPort?.DataType;
                if (source != null && source != typeof(object) && port.DataType != null && !IsCompatible(port.DataType, source))
                    Debug.LogWarning(EditorL10n.Tr("Dynein: {0}.{1}: Type mismatch between {2} and {3} ({4})", GetType().Name, port.Name, source.Name, port.DataType.Name, assetPath));
            }
        }

        /// <summary>
        /// <para>
        /// Infers a common type from connected typed inputs, ignoring object sources. Uses float for mixed int
        /// and float; returns null for no evidence or incompatible types.
        /// </para>
        /// <para>
        /// 接続済みの型付き入力ポートの接続元が全員一致で指す型を返す(接続なし・不一致は null)。 portNames を指定するとそのポートだけを見る(空なら全型付き入力)。 接続元が object
        /// ポート(動的型)の場合は情報なしとして数えない。 int と float が混在した場合は拡大方向の float に確定する。
        /// </para>
        /// </summary>
        protected Type? InferConnectedInputType(params string[] portNames)
        {
            typeIssue = "";
            inferenceSource = null;
            inferencePorts = portNames;
            Type? found = null;
            foreach (var port in GetInputPorts())
            {
                if (port.DataType == typeof(Untyped)) continue;
                if (portNames.Length > 0 && Array.IndexOf(portNames, port.Name) < 0) continue;
                var sourceType = port.FirstConnectedPort?.DataType;
                if (sourceType == null || sourceType == typeof(object)) continue;
                if (found == null) found = sourceType;
                else if (found != sourceType)
                {
                    if (IsWidening(sourceType, found)) found = sourceType;
                    else if (!IsWidening(found, sourceType))
                    {
                        typeIssue = "Type mismatch: " + found.Name + " / " + sourceType.Name;
                        return null;
                    }
                }
            }
            inferenceSource = found;
            return found;
        }

        /// <summary>Maps a concrete type to ValueKind; object or an unknown source provides no inference.</summary>
        protected static ValueKind? ToValueKindFromType(Type? type)
        {
            if (type == null || type == typeof(object)) return null;
            if (type == typeof(bool)) return ValueKind.Bool;
            if (type == typeof(int)) return ValueKind.Int;
            if (type == typeof(float)) return ValueKind.Float;
            if (type == typeof(string)) return ValueKind.String;
            return ValueKind.Object;
        }

        /// <summary>Maps int or float to NumberType; other types provide no inference.</summary>
        protected static NumberType? ToNumberTypeFromType(Type? type)
        {
            if (type == typeof(int)) return NumberType.Int;
            if (type == typeof(float)) return NumberType.Float;
            return null;
        }

        /// <summary>Adds an execution input that can accept multiple incoming flows.</summary>
        protected static void AddExecInputPort(IPortDefinitionContext context, string name)
            => context.AddInputPort(name).WithCapacity(PortCapacity.Multi).Build();

        /// <summary>Adds a single-connection execution output. A new connection replaces the previous one.</summary>
        protected static void AddExecOutputPort(IPortDefinitionContext context, string name)
            => context.AddOutputPort(name).WithCapacity(PortCapacity.Single).Build();

        protected T GetOption<T>(string name, T defaultValue)
        {
            var option = GetNodeOptionByName(name);
            if (option != null && option.TryGetValue<T>(out var value)) return value;
            return defaultValue;
        }

        /// <summary>Count オプション(enum)を持つか。ノード上の +/- ボタンの表示判定(FlowNodeView)</summary>
        internal bool HasCountOption => GetNodeOptionByName("count")?.DataType.IsEnum == true;

        /// <summary>
        /// Count を enum の定義値で1段増減する(+/- ボタン)。範囲は enum の定義値そのもの。
        /// 端では何もしない。未設定(0 など定義外)は最小値として扱う(GetOption の既定値と同じ結果になる)
        /// </summary>
        internal void StepCount(int delta)
        {
            var option = GetNodeOptionByName("count");
            if (option == null || !option.DataType.IsEnum) return;
            var values = new List<int>();
            foreach (var value in Enum.GetValues(option.DataType)) values.Add(Convert.ToInt32(value));
            values.Sort();
            if (values.Count == 0) return;
            int current = option.TryGetValue<object>(out var boxed) && boxed != null ? Convert.ToInt32(boxed) : values[0];
            current = Math.Max(current, values[0]);
            int index = delta > 0 ? values.FindIndex(v => v > current) : values.FindLastIndex(v => v < current);
            if (index >= 0) SetOptionFromView("count", Enum.ToObject(option.DataType, values[index]), EditorL10n.Tr("Change Count"));
        }

        /// <summary>Changes a node option and redefines its ports as a single Undo operation.</summary>
        protected internal void SetOptionFromView<T>(string name, T value, string action)
        {
            var option = GetNodeOptionByName(name);
            if (option == null) return;
            Graph.UndoBeginRecordGraph("Dynein: " + action, this);
            try
            {
                if (!option.TrySetValue(value)) return;
                RefreshAutoType();
                DefineNode();
            }
            finally
            {
                Graph.UndoEndRecordGraph();
            }
        }

        // 接続は object のままにし、ラベルと色だけを推論した型に合わせる。
        internal static void AddObjectInputPort(IPortDefinitionContext context, string name, Type? type)
            => TrackPortType(context.AddInputPort<object>(name).WithDisplayName(TypeLabel(name, type)).Build(), type);

        protected static void AddValueInputPort(IPortDefinitionContext context, string name, ValueKind kind)
        {
            var type = ValueType(kind);
            TrackPortType(context.AddInputPort(name).WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel(name, type)).Build(), type);
        }

        protected static void AddValueOutputPort(IPortDefinitionContext context, string name, ValueKind kind)
        {
            var type = ValueType(kind);
            TrackPortType(context.AddOutputPort(name).WithDataType(type ?? typeof(object)).WithDisplayName(TypeLabel(name, type)).Build(), type);
        }

        protected static ValueKind ToValueKind(NumberType type)
            => type == NumberType.Int ? ValueKind.Int : ValueKind.Float;
    }
}
