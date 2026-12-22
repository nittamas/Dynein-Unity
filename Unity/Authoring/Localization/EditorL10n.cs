#nullable enable

using UnityEditor;

[assembly: UnityEditor.Localization]

namespace Dynein.Unity.Authoring
{
    // 明示したグループの翻訳だけを使う。未登録の言語・文言は英語原文に戻る。
    internal static class EditorL10n
    {
        const string group = "Dynein.Unity.Authoring";

        internal static string Tr(string text) => L10n.Tr(text, group);
        internal static string Tr(string format, params object?[] args)
            => string.Format(L10n.Tr(format, group), args);
    }
}
