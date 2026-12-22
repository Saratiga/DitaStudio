using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Core.Editing;

/// <summary>
/// Абзацное оформление Word переносится на существующий p только целиком и без остатка текста вне вставки.
/// Фразовое оформление уже находится на вставляемых прогонах и от этого решения не зависит.
/// </summary>
public static class LeadingFormatTransfer
{
    public static bool TryApply(DitaNode target, IReadOnlyList<DitaNode> leading, bool hasTextOutsideSelection)
    {
        if (target.Name != "p" || leading.Count == 0 ||
            leading.Any(p => p.Kind != NodeKind.Element || p.Name != "p"))
        {
            return false;
        }

        var tokens = leading.Select(p => TextFormatting.Token(p, TextFormatting.AlignPrefix)).ToList();
        var token = tokens[0];
        if (token is null || tokens.Any(t => t != token) ||
            !TextFormatting.Alignments.Any(a => a.Token == token))
        {
            return false;
        }

        if (hasTextOutsideSelection &&
            TextFormatting.Token(target, TextFormatting.AlignPrefix) != token)
        {
            return false;
        }

        return TextFormatting.SetToken(target, TextFormatting.AlignPrefix, token);
    }
}
