#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Dynein.Unity
{
    /// <summary>
    /// <para>
    /// Shared target resolution for Unity nodes. Resolves GameObject, Transform and Component values;
    /// destroyed objects are treated as null. Each node supplies owner only where the unconnected-target
    /// rule applies.
    /// </para>
    /// <para>
    /// 標準 Unity ノード共通の対象解決。 - GameObject / Transform / Component のどれが流れてきても目的の型へ解決する - Destroy
    /// 済みオブジェクト(fake null)は null として扱う - 「target 未接続は owner(自分)」の規約は各ノードが owner を渡して実現する
    /// </para>
    /// </summary>
    public static class UnityNodeUtility
    {
        public static GameObject? GameObjectOf(object? value)
        {
            switch (value)
            {
                case GameObject go: return go ? go : null;
                case Component c: return c ? c.gameObject : null;
                default: return null;
            }
        }

        public static Transform? TransformOf(object? value)
        {
            switch (value)
            {
                case Transform t: return t ? t : null;
                case GameObject go: return go ? go.transform : null;
                case Component c: return c ? c.transform : null;
                default: return null;
            }
        }
    }

    /// <summary>
    /// <para>
    /// Resolves component type names, preferring fully qualified names and otherwise the first matching
    /// short name. Results, including failures, are cached.
    /// </para>
    /// <para>
    /// コンポーネント型名 → Type の解決(GetComponent ノード用)。 FullName 完全一致を優先し、なければ短い名前の一致(最初に見つかったもの)。
    /// 結果は成功・失敗ともキャッシュされる。エクスポート時検証もこれを使う。
    /// </para>
    /// </summary>
    public static class UnityComponentType
    {
        public static Type? Resolve(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (cache.TryGetValue(name, out var cached)) return cached;
            var resolved = Find(name);
            cache[name] = resolved;
            return resolved;
        }

        static Type? Find(string name)
        {
            var direct = Type.GetType(name);
            if (direct != null && typeof(Component).IsAssignableFrom(direct)) return direct;

            Type? byShortName = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch { continue; }
                foreach (var type in types)
                {
                    if (!typeof(Component).IsAssignableFrom(type)) continue;
                    if (type.FullName == name) return type;
                    if (byShortName == null && type.Name == name) byShortName = type;
                }
            }
            return byShortName;
        }

        static readonly Dictionary<string, Type?> cache = new();
    }

    // ============================================================
    // GameObject / Component
    // ============================================================

    /// <summary>
    /// <para>
    /// Outputs the owner as a GameObject and Transform.
    /// </para>
    /// <para>
    /// 実行元(context.owner)を GameObject / Transform として出力する
    /// </para>
    /// </summary>
    [GraphNodeType("Self")]
    public sealed class SelfNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            var gameObject = UnityNodeUtility.GameObjectOf(context.owner);
            if (gameObject == null) WarnOnce("Dynein: Self: Cannot resolve a GameObject from owner");
            SetOutput(0, gameObject);
            SetOutput(1, gameObject ? gameObject!.transform : null);
        }
    }

    /// <summary>
    /// <para>Component lookup scope; Children and Parent include the target itself.</para>
    /// <para>コンポーネントの検索範囲。Children / Parent は対象自身も含む。</para>
    /// </summary>
    public enum ComponentSearchScope
    {
        Self,
        Children,
        Parent,
    }

    /// <summary>
    /// <para>
    /// Gets a component by type name in the selected scope; falls back to owner when target cannot be resolved.
    /// </para>
    /// <para>
    /// 指定範囲からコンポーネントを型名で取得する(対象を解決できなければ owner)。見つからなければ null
    /// </para>
    /// </summary>
    [GraphNodeType("GetComponent")]
    public sealed class GetComponentNode : GraphDataNode
    {
        public string type = "";
        public ComponentSearchScope scope;
        public bool includeInactive;

        public override void Evaluate(GraphContext context)
        {
            var componentType = UnityComponentType.Resolve(type);
            if (componentType == null)
            {
                WarnOnce($"Dynein: GetComponent: Cannot resolve component type \"{type}\"");
                SetOutput(0, null);
                return;
            }
            var target = UnityNodeUtility.GameObjectOf(GetInputRaw("target")) ?? UnityNodeUtility.GameObjectOf(context.owner);
            SetOutput(0, target == null ? null : scope switch
            {
                ComponentSearchScope.Children => target.GetComponentInChildren(componentType, includeInactive),
                ComponentSearchScope.Parent => target.GetComponentInParent(componentType, includeInactive),
                _ => target.GetComponent(componentType),
            });
        }
    }

    /// <summary>
    /// <para>Tests whether a value is non-null, including Unity's destroyed-object null semantics.</para>
    /// <para>値の存在を確認する。Unity の破棄済みオブジェクトも無効とする。</para>
    /// </summary>
    [GraphNodeType("IsValid")]
    public sealed class IsValidNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            var value = GetInputRaw("value");
            SetOutput(0, value is UnityEngine.Object obj ? obj != null : value != null);
        }
    }

    /// <summary>
    /// <para>
    /// Gets the target Transform, falling back to owner if it cannot be resolved.
    /// </para>
    /// <para>
    /// 対象の Transform を取得する。対象を解決できなければ owner を使う。
    /// </para>
    /// </summary>
    [GraphNodeType("GetTransform")]
    public sealed class GetTransformNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            var transform = UnityNodeUtility.TransformOf(GetInputRaw("target")) ?? UnityNodeUtility.TransformOf(context.owner);
            SetOutput(0, transform);
        }
    }

    /// <summary>
    /// <para>
    /// Behavior for an unresolved target. Error throws and faults the current flow.
    /// </para>
    /// <para>
    /// 対象を解決できなかった場合の処理。Error は例外により現在のフローを Faulted にする。
    /// </para>
    /// </summary>
    public enum NullTargetBehavior
    {
        Skip,
        Error,
    }

    /// <summary>
    /// <para>
    /// Sets a GameObject's active state. Custom Flow Sets may subclass this node.
    /// </para>
    /// <para>
    /// GameObject のアクティブ状態を切り替える。用途別にはこのクラスを直接継承する。
    /// </para>
    /// </summary>
    [GraphNodeType("SetActive")]
    public class SetActiveNode : GraphNode
    {
        /// <summary>
        /// <para>
        /// Resolves owner only when target is absent. Overrides must use HasInput to distinguish absence from a
        /// connected null; do not substitute a target for the latter.
        /// </para>
        /// <para>
        /// 標準は未接続時だけ owner。未接続を null と扱うなら GetInputRaw("target") だけを返す。 独自解決でも HasInput で未接続を判定し、接続済み null
        /// には代替対象を使わないこと。
        /// </para>
        /// </summary>
        protected virtual object? ResolveTarget(GraphContext context)
            => HasInput("target") ? GetInputRaw("target") : context.owner;

        protected virtual NullTargetBehavior nullTargetBehavior => NullTargetBehavior.Error;

        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var target = UnityNodeUtility.GameObjectOf(ResolveTarget(context));
            if (target != null) target.SetActive(GetInput("active", true));
            else if (nullTargetBehavior == NullTargetBehavior.Error)
                throw new InvalidOperationException($"Dynein: {GetType().Name}: Cannot resolve target as a GameObject");
            return UniTask.FromResult(0);
        }
    }

    /// <summary>
    /// <para>
    /// Destroys a UnityEngine.Object. Passing a Component destroys only the component, not its GameObject.
    /// Custom Flow Sets may subclass this node.
    /// </para>
    /// <para>
    /// UnityEngine.Object を破棄する。用途別にはこのクラスを直接継承する。 Component を渡すとそのコンポーネントだけを破棄する。GameObject への自動変換はしない。
    /// </para>
    /// </summary>
    [GraphNodeType("Destroy")]
    public class DestroyNode : GraphNode
    {
        /// <summary>
        /// <para>
        /// Returns the target or null. Overrides can use HasInput to distinguish absence from an explicit null.
        /// </para>
        /// <para>
        /// 標準は未接続も null。独自解決を行う場合は HasInput で未接続を判定する。
        /// </para>
        /// </summary>
        protected virtual object? ResolveTarget(GraphContext context) => GetInputRaw("target");

        protected virtual NullTargetBehavior nullTargetBehavior => NullTargetBehavior.Error;

        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            // Unity fake null も対象なしとして扱う。
            if (ResolveTarget(context) is UnityEngine.Object target && target)
                UnityEngine.Object.Destroy(target);
            else if (nullTargetBehavior == NullTargetBehavior.Error)
                throw new InvalidOperationException($"Dynein: {GetType().Name}: Cannot resolve target as a UnityEngine.Object");
            return UniTask.FromResult(0);
        }
    }

    /// <summary>
    /// <para>
    /// Instantiates a GameObject, retaining the source position and rotation when inputs are absent.
    /// Outputs the new object as instance.
    /// </para>
    /// <para>
    /// GameObject を複製する。position / rotation 未接続時は元の位置・回転のまま複製する。 複製した GameObject を instance 出力へ書く
    /// </para>
    /// </summary>
    [GraphNodeType("Instantiate")]
    public sealed class InstantiateNode : GraphNode
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var original = UnityNodeUtility.GameObjectOf(GetInputRaw("original"));
            if (original == null)
            {
                WarnOnce("Dynein: Instantiate: original is not connected or is not a GameObject");
                SetOutput(0, null);
                return UniTask.FromResult(0);
            }

            GameObject instance;
            if (GetInputRaw("position") is Vector3 position)
            {
                var rotation = GetInputRaw("rotation") is Quaternion q ? q : original.transform.rotation;
                instance = UnityEngine.Object.Instantiate(original, position, rotation);
            }
            else
            {
                instance = UnityEngine.Object.Instantiate(original);
            }
            SetOutput(0, instance);
            return UniTask.FromResult(0);
        }
    }

    // ============================================================
    // Transform
    // target 未接続は owner(自分)。GameObject / Component どちらを繋いでも Transform へ解決される。
    // local パラメータ(エディタの Space オプション)でローカル/ワールドを切り替える。
    // ============================================================

    /// <summary>
    /// <para>Changes the target's parent. An absent target uses owner; a null parent detaches it.</para>
    /// <para>親 Transform を変更する。target 未接続は owner、parent が null なら親から切り離す。</para>
    /// </summary>
    [GraphNodeType("SetParent")]
    public sealed class SetParentNode : GraphNode
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var target = UnityNodeUtility.TransformOf(HasInput("target") ? GetInputRaw("target") : context.owner);
            if (target == null)
                throw new InvalidOperationException("Dynein: SetParent: Cannot resolve target Transform");

            var rawParent = GetInputRaw("parent");
            var parent = UnityNodeUtility.TransformOf(rawParent);
            if (rawParent != null && parent == null)
                throw new InvalidOperationException("Dynein: SetParent: Cannot resolve parent Transform");

            target.SetParent(parent, GetInput("worldPositionStays", true));
            return UniTask.FromResult(0);
        }
    }

    public abstract class TransformFlowNodeBase : GraphNode
    {
        public bool local;

        protected Transform? ResolveTarget(GraphContext context)
        {
            var transform = UnityNodeUtility.TransformOf(GetInputRaw("target")) ?? UnityNodeUtility.TransformOf(context.owner);
            if (transform == null) WarnOnce($"Dynein: {GetType().Name}: Cannot resolve target Transform (uses owner if target is not connected)");
            return transform;
        }

        protected bool TryGetVector(GraphContext context, string name, out Vector3 value)
        {
            var raw = GetInputRaw(name);
            if (raw is Vector3 v)
            {
                value = v;
                return true;
            }
            if (context.types.TryConvert(raw, typeof(Vector3), out var converted) && converted is Vector3 cv)
            {
                value = cv;
                return true;
            }
            value = default;
            return false;
        }
    }

    public abstract class TransformDataNodeBase : GraphDataNode
    {
        public bool local;

        protected Transform? ResolveTarget(GraphContext context)
        {
            var transform = UnityNodeUtility.TransformOf(GetInputRaw("target")) ?? UnityNodeUtility.TransformOf(context.owner);
            if (transform == null) WarnOnce($"Dynein: {GetType().Name}: Cannot resolve target Transform (uses owner if target is not connected)");
            return transform;
        }
    }

    /// <summary>
    /// <para>
    /// Reads position, returning a zero vector if unresolved.
    /// </para>
    /// <para>
    /// 位置を読む(未解決時はゼロベクトル)
    /// </para>
    /// </summary>
    [GraphNodeType("GetPosition")]
    public sealed class GetPositionNode : TransformDataNodeBase
    {
        public override void Evaluate(GraphContext context)
        {
            var transform = ResolveTarget(context);
            SetOutput(0, transform == null ? Vector3.zero : local ? transform.localPosition : transform.position);
        }
    }

    /// <summary>
    /// <para>
    /// Sets position.
    /// </para>
    /// <para>
    /// 位置を設定する
    /// </para>
    /// </summary>
    [GraphNodeType("SetPosition")]
    public sealed class SetPositionNode : TransformFlowNodeBase
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var transform = ResolveTarget(context);
            if (transform != null)
            {
                if (TryGetVector(context, "position", out var position))
                {
                    if (local) transform.localPosition = position;
                    else transform.position = position;
                }
                else
                {
                    WarnOnce("Dynein: SetPosition: position is missing. Export the input field value or connect a Vector3");
                }
            }
            return UniTask.FromResult(0);
        }
    }

    /// <summary>
    /// <para>
    /// Reads rotation as both a Quaternion and Euler angles.
    /// </para>
    /// <para>
    /// 回転を読む。rotation(Quaternion)と euler(Vector3)の両方を出力する
    /// </para>
    /// </summary>
    [GraphNodeType("GetRotation")]
    public sealed class GetRotationNode : TransformDataNodeBase
    {
        public override void Evaluate(GraphContext context)
        {
            var transform = ResolveTarget(context);
            var rotation = transform == null ? Quaternion.identity : local ? transform.localRotation : transform.rotation;
            SetOutput(0, rotation);
            SetOutput(1, rotation.eulerAngles);
        }
    }

    /// <summary>
    /// <para>
    /// Sets rotation; a connected quaternion takes priority over Euler angles.
    /// </para>
    /// <para>
    /// 回転を設定する。rotation(Quaternion)接続を優先し、なければ euler(Vector3)を使う
    /// </para>
    /// </summary>
    [GraphNodeType("SetRotation")]
    public sealed class SetRotationNode : TransformFlowNodeBase
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var transform = ResolveTarget(context);
            if (transform != null)
            {
                Quaternion rotation;
                if (GetInputRaw("rotation") is Quaternion q) rotation = q;
                else if (TryGetVector(context, "euler", out var euler)) rotation = Quaternion.Euler(euler);
                else
                {
                    WarnOnce("Dynein: SetRotation: Connect either rotation or euler");
                    return UniTask.FromResult(0);
                }
                if (local) transform.localRotation = rotation;
                else transform.rotation = rotation;
            }
            return UniTask.FromResult(0);
        }
    }

    /// <summary>
    /// <para>
    /// Translates by delta in local or world space.
    /// </para>
    /// <para>
    /// 平行移動する(delta を加算)。Space オプションで自分基準/ワールド基準を切り替える
    /// </para>
    /// </summary>
    [GraphNodeType("Translate")]
    public sealed class TranslateNode : TransformFlowNodeBase
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var transform = ResolveTarget(context);
            if (transform != null)
            {
                if (TryGetVector(context, "delta", out var delta)) transform.Translate(delta, local ? Space.Self : Space.World);
                else WarnOnce("Dynein: Translate: delta is not connected");
            }
            return UniTask.FromResult(0);
        }
    }

    /// <summary>
    /// <para>
    /// Adds Euler rotation in local or world space.
    /// </para>
    /// <para>
    /// 回転を加える(オイラー角)。Space オプションで自分基準/ワールド基準を切り替える
    /// </para>
    /// </summary>
    [GraphNodeType("Rotate")]
    public sealed class RotateNode : TransformFlowNodeBase
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var transform = ResolveTarget(context);
            if (transform != null)
            {
                if (TryGetVector(context, "euler", out var euler)) transform.Rotate(euler, local ? Space.Self : Space.World);
                else WarnOnce("Dynein: Rotate: euler is not connected");
            }
            return UniTask.FromResult(0);
        }
    }

    /// <summary>
    /// <para>
    /// Faces the connected at object or, if absent, the point position.
    /// </para>
    /// <para>
    /// 指定方向へ向ける。at(オブジェクト)接続を優先し、なければ point(Vector3)を見る
    /// </para>
    /// </summary>
    [GraphNodeType("LookAt")]
    public sealed class LookAtNode : TransformFlowNodeBase
    {
        public override UniTask<int> ExecuteAsync(GraphContext context, CancellationToken cancel)
        {
            var transform = ResolveTarget(context);
            if (transform != null)
            {
                var at = UnityNodeUtility.TransformOf(GetInputRaw("at"));
                if (at != null) transform.LookAt(at);
                else if (TryGetVector(context, "point", out var point)) transform.LookAt(point);
                else WarnOnce("Dynein: LookAt: Connect either at or point");
            }
            return UniTask.FromResult(0);
        }
    }

    // ============================================================
    // ベクトル(データノード)
    // Vector2 / Vector3 はエディタの Type オプションで切り替わる(ランタイムは別ノード)。
    // 値の生成はコアの Make、成分の読み出しは GetMember / GetMembers
    // ============================================================

    public abstract class Vector2FoldNode : GraphDataNode
    {
        protected abstract Vector2 Fold(Vector2 accumulator, Vector2 value);

        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            var accumulator = operands.Get(0, Vector2.zero);
            for (int i = 1; i < count; i++)
            {
                accumulator = Fold(accumulator, operands.Get(i, Vector2.zero));
            }
            SetOutput(0, accumulator);
        }
    }

    public abstract class Vector3FoldNode : GraphDataNode
    {
        protected abstract Vector3 Fold(Vector3 accumulator, Vector3 value);

        public override void Evaluate(GraphContext context)
        {
            var operands = GetInputs("operands");
            int count = operands.Count;
            var accumulator = operands.Get(0, Vector3.zero);
            for (int i = 1; i < count; i++)
            {
                accumulator = Fold(accumulator, operands.Get(i, Vector3.zero));
            }
            SetOutput(0, accumulator);
        }
    }

    [GraphNodeType("AddVector2")]
    public sealed class AddVector2Node : Vector2FoldNode
    {
        protected override Vector2 Fold(Vector2 accumulator, Vector2 value) => accumulator + value;
    }

    [GraphNodeType("AddVector3")]
    public sealed class AddVector3Node : Vector3FoldNode
    {
        protected override Vector3 Fold(Vector3 accumulator, Vector3 value) => accumulator + value;
    }

    [GraphNodeType("SubtractVector2")]
    public sealed class SubtractVector2Node : Vector2FoldNode
    {
        protected override Vector2 Fold(Vector2 accumulator, Vector2 value) => accumulator - value;
    }

    [GraphNodeType("SubtractVector3")]
    public sealed class SubtractVector3Node : Vector3FoldNode
    {
        protected override Vector3 Fold(Vector3 accumulator, Vector3 value) => accumulator - value;
    }

    /// <summary>
    /// <para>
    /// Scales a vector by a float; a negative factor reverses its direction.
    /// </para>
    /// <para>
    /// ベクトルの float 倍(向きはそのまま長さを変える。-1 で反転)
    /// </para>
    /// </summary>
    [GraphNodeType("ScaleVector2")]
    public sealed class ScaleVector2Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, GetInput("value", Vector2.zero) * GetInput("scale", 1f));
    }

    [GraphNodeType("ScaleVector3")]
    public sealed class ScaleVector3Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, GetInput("value", Vector3.zero) * GetInput("scale", 1f));
    }

    /// <summary>
    /// <para>
    /// Normalizes a vector; zero remains zero.
    /// </para>
    /// <para>
    /// 正規化(長さ1)。ゼロベクトルはゼロベクトルのまま
    /// </para>
    /// </summary>
    [GraphNodeType("NormalizeVector2")]
    public sealed class NormalizeVector2Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, GetInput("value", Vector2.zero).normalized);
    }

    [GraphNodeType("NormalizeVector3")]
    public sealed class NormalizeVector3Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, GetInput("value", Vector3.zero).normalized);
    }

    /// <summary>
    /// <para>
    /// Returns vector length.
    /// </para>
    /// <para>
    /// ベクトルの長さ
    /// </para>
    /// </summary>
    [GraphNodeType("LengthVector2")]
    public sealed class LengthVector2Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, GetInput("value", Vector2.zero).magnitude);
    }

    [GraphNodeType("LengthVector3")]
    public sealed class LengthVector3Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, GetInput("value", Vector3.zero).magnitude);
    }

    /// <summary>
    /// <para>
    /// Returns the dot product of two vectors.
    /// </para>
    /// <para>
    /// 2つのベクトルの内積。
    /// </para>
    /// </summary>
    [GraphNodeType("DotVector2")]
    public sealed class DotVector2Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Vector2.Dot(GetInput("a", Vector2.zero), GetInput("b", Vector2.zero)));
    }

    [GraphNodeType("DotVector3")]
    public sealed class DotVector3Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Vector3.Dot(GetInput("a", Vector3.zero), GetInput("b", Vector3.zero)));
    }

    /// <summary>
    /// <para>
    /// Returns the distance between two points.
    /// </para>
    /// <para>
    /// 2点間の距離
    /// </para>
    /// </summary>
    [GraphNodeType("DistanceVector2")]
    public sealed class DistanceVector2Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Vector2.Distance(GetInput("a", Vector2.zero), GetInput("b", Vector2.zero)));
    }

    [GraphNodeType("DistanceVector3")]
    public sealed class DistanceVector3Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Vector3.Distance(GetInput("a", Vector3.zero), GetInput("b", Vector3.zero)));
    }

    /// <summary>
    /// <para>
    /// Linearly interpolates with t clamped to 0–1.
    /// </para>
    /// <para>
    /// 線形補間(t は 0〜1 にクランプ)
    /// </para>
    /// </summary>
    [GraphNodeType("LerpFloat")]
    public sealed class LerpFloatNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Mathf.Lerp(GetInput("a", 0f), GetInput("b", 0f), GetInput("t", 0f)));
    }

    [GraphNodeType("LerpVector2")]
    public sealed class LerpVector2Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Vector2.Lerp(GetInput("a", Vector2.zero), GetInput("b", Vector2.zero), GetInput("t", 0f)));
    }

    [GraphNodeType("LerpVector3")]
    public sealed class LerpVector3Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Vector3.Lerp(GetInput("a", Vector3.zero), GetInput("b", Vector3.zero), GetInput("t", 0f)));
    }

    [GraphNodeType("LerpColor")]
    public sealed class LerpColorNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Color.Lerp(GetInput("a", Color.white), GetInput("b", Color.white), GetInput("t", 0f)));
    }

    [GraphNodeType("MoveTowardsFloat")]
    public sealed class MoveTowardsFloatNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Mathf.MoveTowards(GetInput("current", 0f), GetInput("target", 0f), GetInput("maxDelta", 0f)));
    }

    [GraphNodeType("MoveTowardsVector2")]
    public sealed class MoveTowardsVector2Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Vector2.MoveTowards(GetInput("current", Vector2.zero), GetInput("target", Vector2.zero), GetInput("maxDelta", 0f)));
    }

    [GraphNodeType("MoveTowardsVector3")]
    public sealed class MoveTowardsVector3Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Vector3.MoveTowards(GetInput("current", Vector3.zero), GetInput("target", Vector3.zero), GetInput("maxDelta", 0f)));
    }

    /// <summary>
    /// <para>Spherically interpolates two rotations with t clamped to 0–1.</para>
    /// <para>2つの回転を球面線形補間する。t は 0〜1 にクランプ。</para>
    /// </summary>
    [GraphNodeType("Slerp")]
    public sealed class SlerpNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Quaternion.Slerp(GetInput("a", Quaternion.identity), GetInput("b", Quaternion.identity), GetInput("t", 0f)));
    }

    // 型変換ノード(GraphTypeSystem の登録変換と1:1)
    [GraphNodeType("Vector2ToVector3")]
    public sealed class Vector2ToVector3Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, GetInput("value", Vector3.zero));
    }

    [GraphNodeType("Vector3ToVector2")]
    public sealed class Vector3ToVector2Node : GraphDataNode
    {
        public override void Evaluate(GraphContext context) => SetOutput(0, GetInput("value", Vector2.zero));
    }

    // ============================================================
    // Quaternion / 時間 / 乱数(データノード)
    // ============================================================

    /// <summary>
    /// <para>
    /// Creates a quaternion from Euler angles in degrees.
    /// </para>
    /// <para>
    /// オイラー角(度)から Quaternion を作る
    /// </para>
    /// </summary>
    [GraphNodeType("Euler")]
    public sealed class EulerNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, Quaternion.Euler(GetInput("x", 0f), GetInput("y", 0f), GetInput("z", 0f)));
    }

    /// <summary>
    /// <para>
    /// Outputs time, deltaTime and unscaledDeltaTime; combine with WaitFrame for frame-rate-independent
    /// updates.
    /// </para>
    /// <para>
    /// 時間(time / deltaTime / unscaledDeltaTime)。WaitFrame ループと組み合わせてフレームレート非依存の移動に使う
    /// </para>
    /// </summary>
    [GraphNodeType("Time")]
    public sealed class TimeNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
        {
            SetOutput(0, UnityEngine.Time.time);
            SetOutput(1, UnityEngine.Time.deltaTime);
            SetOutput(2, UnityEngine.Time.unscaledDeltaTime);
        }
    }

    /// <summary>
    /// <para>
    /// Samples an integer in [min, max). Every pull reevaluates and samples again; use Set to retain a
    /// sample.
    /// </para>
    /// <para>
    /// 乱数(min 以上 max 未満)。注意: データノードなので pull されるたびに再抽選される。 同じ値を使い回すときは Set で変数に格納する
    /// </para>
    /// </summary>
    [GraphNodeType("RandomInt")]
    public sealed class RandomIntNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, UnityEngine.Random.Range(GetInput("min", 0), GetInput("max", 0)));
    }

    /// <summary>
    /// <para>
    /// Samples a float in [min, max]. Every pull samples again; use Set to retain a sample.
    /// </para>
    /// <para>
    /// 乱数(min 以上 max 以下)。pull されるたびに再抽選される点は RandomInt と同じ
    /// </para>
    /// </summary>
    [GraphNodeType("RandomFloat")]
    public sealed class RandomFloatNode : GraphDataNode
    {
        public override void Evaluate(GraphContext context)
            => SetOutput(0, UnityEngine.Random.Range(GetInput("min", 0f), GetInput("max", 0f)));
    }
}
