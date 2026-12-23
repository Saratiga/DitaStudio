using Avalonia;
using Avalonia.Controls;

namespace DitaStudio.Desktop.Authoring;

/// <summary>
/// Область отрисовки содержимого ячейки таблицы «Автора»: обрезает все слои редактора
/// (текст, фразовые плашки, фон маркера, выделение и пометки атрибутов) по внутренней области
/// своей ячейки. Желаемая ширина не больше доступной, чтобы длинное слово без пробелов не
/// раздвигало звёздную колонку и не сдвигало соседей.
/// </summary>
internal sealed class CellViewport : Decorator
{
    public CellViewport()
    {
        ClipToBounds = true;
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is not { } child)
        {
            return default;
        }

        child.Measure(constraint);
        var desired = child.DesiredSize;
        return new Size(
            double.IsInfinity(constraint.Width) ? desired.Width : Math.Min(desired.Width, constraint.Width),
            desired.Height);
    }
}
