#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Named access to public instance fields and properties of C# objects. GetMember and SetMember use
    /// this for non-IGraphObject targets. Reading boxed structs is supported; the nodes prohibit writing to
    /// structs.
    /// </para>
    /// <para>
    /// C# オブジェクトの public インスタンスメンバ(フィールド・プロパティ)への名前アクセス。 GetMember / SetMember ノードが IGraphObject
    /// 以外の対象に使う。リフレクション情報はキャッシュする。 boxed struct への Get は可(コピー読み)。Set の可否判断はノード側の規約 (struct 対象への SetMember
    /// 禁止)で行う。
    /// </para>
    /// </summary>
    public static class GraphMemberAccess
    {
        public static bool TryGetMemberType(Type type, string name, [NotNullWhen(true)] out Type? memberType)
        {
            memberType = GetMember(type, name).valueType;
            return memberType != null;
        }

        /// <summary>Whether a member is writable; requires a non-readonly public field or a public setter.</summary>
        public static bool CanSet(Type type, string name) => GetMember(type, name).canWrite;

        public static bool TryGet(object target, string name, out object? value)
        {
            var member = GetMember(target.GetType(), name);
            if (member.field != null)
            {
                value = member.field.GetValue(target);
                return true;
            }
            if (member.property != null && member.property.CanRead)
            {
                value = member.property.GetValue(target);
                return true;
            }
            value = null;
            return false;
        }

        /// <summary>
        /// <para>
        /// Writes a value after applying a registered conversion if needed. Returns false for incompatible
        /// values, including null for nonnullable value members.
        /// </para>
        /// <para>
        /// 型を合わせてから書き込む。値がメンバ型に代入できなければ GraphTypeSystem の登録変換を試し、 それでも合わなければ書かずに false(値型メンバへの null も false)。
        /// </para>
        /// </summary>
        public static bool TrySetConverted(GraphTypeSystem types, object target, string name, object? value)
        {
            var member = GetMember(target.GetType(), name);
            if (!member.canWrite || member.valueType is not { } memberType) return false;
            if (value == null)
            {
                if (memberType.IsValueType && Nullable.GetUnderlyingType(memberType) == null) return false;
            }
            else if (!memberType.IsInstanceOfType(value))
            {
                if (!types.TryConvert(value, memberType, out var converted)) return false;
                value = converted;
            }
            return TrySet(target, member, value);
        }

        /// <summary>
        /// <para>
        /// Writes a value whose type the caller has already matched to the member; mismatches can throw
        /// reflection exceptions.
        /// </para>
        /// <para>
        /// 値の型は呼び出し側で合わせておくこと(型不一致はリフレクション例外になる)
        /// </para>
        /// </summary>
        public static bool TrySet(object target, string name, object? value)
            => TrySet(target, GetMember(target.GetType(), name), value);

        static bool TrySet(object target, Member member, object? value)
        {
            if (!member.canWrite) return false;
            if (member.field != null)
            {
                member.field.SetValue(target, value);
                return true;
            }
            if (member.property != null)
            {
                member.property.SetValue(target, value);
                return true;
            }
            return false;
        }

        /// <summary>
        /// <para>
        /// Enumerates writable public fields and auto-properties of a value type, in declaration order with
        /// fields first. Computed properties are excluded. Used by Make and registered literals.
        /// </para>
        /// <para>
        /// 値型のデータメンバを列挙する。public で readonly でないフィールドと、setter のある自動実装プロパティを、フィールドから順に宣言順で返す。計算プロパティは除く。Make
        /// と値型リテラルで使う。
        /// </para>
        /// </summary>
        public static IReadOnlyList<(string name, Type type)> DataMembers(Type type)
        {
            if (dataMemberCache.TryGetValue(type, out var cached)) return cached;
            var result = new List<(string, Type)>();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            var fields = type.GetFields(flags);
            Array.Sort(fields, (a, b) => a.MetadataToken.CompareTo(b.MetadataToken));
            foreach (var field in fields)
                if (!field.IsInitOnly) result.Add((field.Name, field.FieldType));
            var properties = type.GetProperties(flags);
            Array.Sort(properties, (a, b) => a.MetadataToken.CompareTo(b.MetadataToken));
            foreach (var property in properties)
            {
                if (property.GetSetMethod() == null || property.GetIndexParameters().Length != 0) continue;
                // 自動実装プロパティはコンパイラ生成のバッキングフィールドを持つ
                if (type.GetField($"<{property.Name}>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance) == null) continue;
                result.Add((property.Name, property.PropertyType));
            }
            dataMemberCache[type] = result;
            return result;
        }

        struct Member
        {
            public FieldInfo? field;
            public PropertyInfo? property;
            public Type? valueType;
            public bool canWrite;
        }

        static Member GetMember(Type type, string name)
        {
            var key = (type, name);
            if (cache.TryGetValue(key, out var member)) return member;

            var field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field != null)
            {
                member = new Member { field = field, valueType = field.FieldType, canWrite = !field.IsInitOnly };
            }
            else
            {
                var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (property != null) member = new Member
                {
                    property = property,
                    valueType = property.PropertyType,
                    canWrite = property.GetSetMethod() != null,
                };
            }
            cache[key] = member;
            return member;
        }

        static readonly Dictionary<(Type, string), Member> cache = new();
        static readonly Dictionary<Type, IReadOnlyList<(string name, Type type)>> dataMemberCache = new();
    }
}
