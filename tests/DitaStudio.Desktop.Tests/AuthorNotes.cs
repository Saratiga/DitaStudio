using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;

namespace DitaStudio.Desktop.Tests;

/// <summary>
/// Пометка у блока в «Авторе» — <see cref="TextBlock"/> с частями-прогонами (у каждой свой цвет: правки — своим статусом,
/// остальные атрибуты — серым). <see cref="TextBlock.Text"/> у такой пометки пуст, поэтому текст собирается из прогонов.
/// </summary>
internal static class AuthorNotes
{
    /// <summary>Текст пометки.</summary>
    public static string Of(TextBlock note) =>
        string.Concat(note.Inlines!.OfType<Run>().Select(run => run.Text ?? string.Empty));

    /// <summary>Тексты всех пометок в поддереве — в порядке появления.</summary>
    public static List<string> In(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => Equals(t.Tag, "attribute-note")).Select(Of).ToList();
}
