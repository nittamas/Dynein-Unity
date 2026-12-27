#nullable enable

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine.Scripting.APIUpdating;

namespace Dynein.Authoring
{
    /// <summary>
    /// 編集アセットに保存する CLR 型名の共通処理。
    /// - 保存は正規化形(バージョン・Culture・PublicKeyToken なし、corlib は mscorlib)。
    ///   Unity 6.7 の GTK 起動時移行が corlib 名を短縮形へ書き換えるのと同じ形にそろえる
    /// - 比較は文字列ではなく解決後の Type で行う(保存形式の違いで別の型と誤判定しない)
    /// - 解決できない名前は [MovedFrom] の移動元(トップレベル型のみ)から引く
    /// </summary>
    internal static class TypeNames
    {
        static readonly Regex assemblyDetails = new(@", (?:Version|Culture|PublicKeyToken)=[^,\]]*", RegexOptions.Compiled);
        static readonly Dictionary<string, Type?> cache = new(StringComparer.Ordinal);
        static Dictionary<string, Type>? movedFrom;

        /// <summary>型 → 保存用の正規化名(null は空文字)</summary>
        public static string Of(Type? type) => type == null ? "" : Normalize(type.AssemblyQualifiedName ?? type.FullName ?? "");

        public static string Normalize(string name)
            => assemblyDetails.Replace(name, "").Replace(", System.Private.CoreLib", ", mscorlib");

        /// <summary>保存名 → 型。そのまま解決できなければ正規化・[MovedFrom] の順に試す</summary>
        public static Type? Resolve(string? name)
        {
            if (name == null || name.Length == 0) return null;
            if (cache.TryGetValue(name, out var cached)) return cached;
            var type = Type.GetType(name, false);
            if (type == null)
            {
                var normalized = Normalize(name);
                if (normalized != name) type = Type.GetType(normalized, false);
                if (type == null) MovedFromMap().TryGetValue(normalized, out type);
            }
            cache[name] = type;
            return type;
        }

        /// <summary>保存名が移行(正規化・[MovedFrom])なしで解決できるか。false なら書き直す対象</summary>
        public static bool IsCurrent(string name) => !string.IsNullOrEmpty(name) && Type.GetType(name, false) != null;

        /// <summary>移動元名 "旧Namespace.旧Class, 旧Assembly" → 現在の型</summary>
        static Dictionary<string, Type> MovedFromMap()
        {
            if (movedFrom != null) return movedFrom;
            movedFrom = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (var type in TypeCache.GetTypesWithAttribute<MovedFromAttribute>())
            {
                if (type.IsNested || type.IsGenericTypeDefinition) continue; // トップレベル型のみ
                foreach (var data in type.GetCustomAttributesData())
                {
                    if (data.AttributeType != typeof(MovedFromAttribute)) continue;
                    // 属性の値は非公開フィールドにしかないため、コンストラクタ引数を名前で読む
                    string ns = type.Namespace ?? "", className = type.Name, assembly = type.Assembly.GetName().Name;
                    var parameters = data.Constructor.GetParameters();
                    for (int i = 0; i < parameters.Length && i < data.ConstructorArguments.Count; i++)
                    {
                        if (data.ConstructorArguments[i].Value is not string value || value.Length == 0) continue;
                        switch (parameters[i].Name)
                        {
                            case "sourceNamespace": ns = value; break;
                            case "sourceClassName": className = value; break;
                            case "sourceAssembly": assembly = value; break;
                        }
                    }
                    movedFrom[(ns.Length == 0 ? "" : ns + ".") + className + ", " + assembly] = type;
                }
            }
            return movedFrom;
        }
    }
}
