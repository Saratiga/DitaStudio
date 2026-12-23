using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace DitaStudio.Desktop.Authoring;

/// <summary>Невидимый отступ первой строки: визуальная ширина без единого символа документа.</summary>
internal sealed class FirstLineIndentElementGenerator : VisualLineElementGenerator
{
    private double _width;
    public double Width
    {
        get => _width;
        set => _width = Math.Max(0, value);
    }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        if (_width <= 0 || startOffset != 0)
        {
            return -1;
        }

        var line = CurrentContext.VisualLine.FirstDocumentLine;
        return line.Offset == 0 && line.Length > 0 ? 0 : -1;
    }

    public override VisualLineElement ConstructElement(int offset) => new FirstLineIndentElement(_width);
}

internal sealed class FirstLineIndentElement : VisualLineElement
{
    public FirstLineIndentElement(double width) : base(1, 0)
    {
        Width = width;
    }

    public double Width { get; }

    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) =>
        new FirstLineIndentRun(Width, TextRunProperties);

    public override bool HandlesLineBorders => true;

    public override int GetVisualColumn(int relativeTextOffset) => VisualColumn + VisualLength;

    public override int GetRelativeOffset(int visualColumn) => RelativeTextOffset;

    public override int GetNextCaretPosition(int visualColumn, AvaloniaEdit.Document.LogicalDirection direction, CaretPositioningMode mode) =>
        VisualColumn + VisualLength;
}

internal sealed class FirstLineIndentRun : DrawableTextRun
{
    private readonly TextRunProperties _properties;
    public FirstLineIndentRun(double width, TextRunProperties properties)
    {
        Width = width;
        _properties = properties;
    }

    public double Width { get; }
    public override int Length => 1;
    public override TextRunProperties Properties => _properties;
    public override Size Size => new(Width, 0);
    public override double Baseline => 0;
    public override void Draw(DrawingContext drawingContext, Point origin)
    {
    }
}
