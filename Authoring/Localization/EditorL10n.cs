#nullable enable

using UnityEditor;

[assembly: UnityEditor.Localization]

namespace Dynein.Authoring
{
    // 明示したグループの翻訳だけを使う。未登録の言語・文言は英語原文に戻る。
    internal static class EditorL10n
    {
        const string group = "Dynein.Authoring";

        internal static string Tr(string text) => L10n.Tr(text, group);
        internal static string Tr(string format, params object?[] args)
            => string.Format(L10n.Tr(format, group), args);

        internal static string Status(string text)
        {
            foreach (var prefix in statusPrefixes)
                if (text.StartsWith(prefix, System.StringComparison.Ordinal))
                    return Tr(prefix) + text.Substring(prefix.Length);

            const string suffix = "\" is not a registered value type";
            if (text.StartsWith("\"", System.StringComparison.Ordinal)
                && text.EndsWith(suffix, System.StringComparison.Ordinal))
                return Tr("\"{0}\" is not a registered value type", text.Substring(1, text.Length - suffix.Length - 1));

            return text == "Type is not specified" ? Tr(text) : text;
        }

        static readonly string[] statusPrefixes =
        {
            "Unsupported input type: ", "Type mismatch: ",
            "Unknown member: ", "Member is not writable: ",
        };
    }
}
