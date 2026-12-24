using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Publishing;
using DitaStudio.Desktop.Authoring;
using DitaStudio.Presentation.Authoring;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Desktop.Services;

public sealed partial class AvaloniaDialogService
{
    public async Task<bool> EditFootnoteAsync(FootnoteDialogRequest request)
    {
        var editor = new BlockEditor(InlineContent.FromNode(request.Session.Draft))
        {
            PlaceholderText = Loc.T("Msg_FootnoteText"),
            Height = 150,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            // В окне сноски нет вставки блоков/картинок: из любого буфера переносим только текст.
            PlainTextFallback = true
        };
        var sourceDocument = request.SourceFile is null
            ? null
            : request.CrossReferences?.DocumentFor(request.SourceFile) ?? request.Project?.TryGetDocument(request.SourceFile);
        editor.ChipLabelResolver = chip => XrefChipLabels.Resolve(
            chip,
            sourceDocument,
            request.SourceFile,
            path => request.CrossReferences?.DocumentFor(path) ?? request.Project?.TryGetDocument(path),
            sourceDocument is null ? Labels.For(Loc.Instance.Language) : Labels.ForDocument(sourceDocument),
            request.Project?.DocxLayout.NumberFiguresAndTables ?? true,
            request.Project?.DocxLayout.CaptionSeparator ?? CaptionSeparator.Period);
        AutomationProperties.SetName(editor, Loc.T("Msg_FootnoteText"));
        var error = WithBrush(Wrapped(string.Empty, 0), "Danger");
        error.IsVisible = false;
        var crossReference = new Button
        {
            Content = Loc.T("Btn_InsertCrossReference"),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsEnabled = request.CrossReferences is not null && request.Project is not null && request.SourceFile is not null
        };
        var cancel = new Button { Content = Loc.T("Dlg_Cancel"), Padding = new Thickness(18, 5, 18, 5), IsCancel = true };
        var insert = new Button { Content = Loc.T("Author_Paste"), Padding = new Thickness(18, 5, 18, 5) };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0)
        };
        actions.Children.Add(cancel);
        actions.Children.Add(insert);

        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        bottom.Children.Add(error);
        bottom.Children.Add(crossReference);
        bottom.Children.Add(actions);
        var frame = new Border
        {
            Child = editor,
            Padding = new Thickness(6),
            BorderThickness = new Thickness(1),
            MinHeight = 150,
            Margin = new Thickness(0, 4, 0, 0)
        };
        frame.Bind(Border.BackgroundProperty, frame.GetResourceObservable("Surface"));
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("Line"));
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(frame);
        var window = Shell(Loc.T("Menu_Footnote"), root, 560, 420, autoHeight: false);

        crossReference.Click += async (_, _) =>
        {
            if (request.CrossReferences is null || request.Project is null || request.SourceFile is null)
            {
                return;
            }

            var choice = await PickCrossReferenceAsync(
                request.Project, request.SourceFile, request.CrossReferences.DocumentFor, owner: window);
            if (choice is null)
            {
                return;
            }

            var xref = request.CrossReferences.Create(request.SourceFile, choice);
            if (xref is null)
            {
                error.Text = Loc.T("Msg_FootnoteCrossReferenceFailed");
                error.IsVisible = true;
                return;
            }

            editor.InsertInlineNode(xref);
            error.IsVisible = false;
            editor.TextArea.Focus();
        };
        cancel.Click += (_, _) => window.Close(false);
        insert.Click += (_, _) =>
        {
            editor.Flush(); // текст и xref-плашки сначала попадают в Draft, не в документ
            var message = request.Session.Validate();
            if (message is not null)
            {
                error.Text = message;
                error.IsVisible = true;
                editor.TextArea.Focus();
                return;
            }

            try
            {
                // Сначала сохраняем закрытые цели: при ошибке записи сноска ещё не изменена,
                // очередь остаётся для повтора, а документ не получает ссылку на чужой id.
                request.CrossReferences?.ApplyPendingBeforeCommit();
                message = request.Session.Commit();
                if (message is not null)
                {
                    error.Text = message;
                    error.IsVisible = true;
                    editor.TextArea.Focus();
                    return;
                }

                // Открытые цели получают id после снимка отмены, чтобы отмена сноски
                // возвращала и их тоже (одна операция).
                request.CrossReferences?.ApplyPendingAfterCommit();
            }
            catch (Exception ex)
            {
                error.Text = Loc.T("Msg_FootnoteCrossReferenceSaveFailed", ex.Message);
                error.IsVisible = true;
                editor.TextArea.Focus();
                return;
            }

            window.Close(true);
        };
        window.Opened += (_, _) => editor.FocusEditor(0);
        return await ShowAsync(window);
    }
}
