using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DitaStudio.Presentation.Services;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Publishing;

namespace DitaStudio.Desktop.Services;

// Диалог «Параметры абзаца»: выравнивание, отступы, интервалы, межстрочный.
public sealed partial class AvaloniaDialogService
{
    public async Task<ParagraphSettings?> ParagraphSettingsAsync(ParagraphSettings current)
    {
        var owner = _owner();
        if (owner is null)
        {
            return null;
        }

        // Выравнивание — радио-кнопки; токен запоминаем рядом с кнопкой.
        var alignOptions = DitaStudio.Core.Publishing.TextFormatting.Alignments
            .Select(a => (a.Token, Radio: new RadioButton
            {
                Content = a.Label,
                GroupName = "paragraph-align",
                IsChecked = a.Token == (current.Alignment ?? "align-left")
            }))
            .ToList();
        var alignButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var option in alignOptions)
        {
            alignButtons.Children.Add(option.Radio);
        }

        var indentLeft = Input(current.IndentLeftPt);
        var indentRight = Input(current.IndentRightPt);
        var firstLine = Input(current.FirstLinePt);
        var spaceBefore = Input(current.SpaceBeforePt);
        var spaceAfter = Input(current.SpaceAfterPt);
        var lineHeight = Input(current.LineHeight);
        lineHeight.Width = 90;
        AutomationProperties.SetName(lineHeight, Loc.T("Msg_LineHeightValueLabel"));
        var lineRules = new[]
        {
            new LineHeightChoice(ParagraphFormatting.LineHeightRule.Multiple, Loc.T("Dlg_LineHeightMultiple")),
            new LineHeightChoice(ParagraphFormatting.LineHeightRule.AtLeast, Loc.T("Dlg_LineHeightAtLeast")),
            new LineHeightChoice(ParagraphFormatting.LineHeightRule.Exact, Loc.T("Dlg_LineHeightExact"))
        };
        var lineHeightRule = new ComboBox
        {
            ItemsSource = lineRules,
            SelectedItem = lineRules.First(c => c.Rule == current.LineHeightRule),
            Width = 140,
            Padding = new Avalonia.Thickness(4, 3, 4, 3)
        };
        AutomationProperties.SetName(lineHeightRule, Loc.T("Dlg_LineSpacing"));
        var lineUnit = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        void UpdateLineUnit() =>
            lineUnit.Text = (lineHeightRule.SelectedItem as LineHeightChoice)?.Rule == ParagraphFormatting.LineHeightRule.Multiple
                ? Loc.T("Dlg_LineHeightMultipleUnit")
                : Loc.T("Dlg_Pt");
        lineHeightRule.SelectionChanged += (_, _) => UpdateLineUnit();
        UpdateLineUnit();

        var root = new StackPanel { Spacing = 2, Margin = new Avalonia.Thickness(14) };
        root.Children.Add(Label(Loc.T("Dlg_Alignment")));
        root.Children.Add(alignButtons);
        root.Children.Add(Label(Loc.T("Dlg_Indent")));
        root.Children.Add(Field(Loc.T("Dlg_IndentLeft"), indentLeft));
        root.Children.Add(Field(Loc.T("Dlg_IndentRight"), indentRight));
        root.Children.Add(Field(Loc.T("Dlg_FirstLine"), firstLine));
        root.Children.Add(Label(Loc.T("Dlg_Spacing")));
        root.Children.Add(Field(Loc.T("Dlg_SpacingBefore"), spaceBefore));
        root.Children.Add(Field(Loc.T("Dlg_SpacingAfter"), spaceAfter));
        root.Children.Add(Label(Loc.T("Dlg_LineSpacing")));
        var lineSpacing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        lineSpacing.Children.Add(lineHeightRule);
        lineSpacing.Children.Add(lineHeight);
        lineSpacing.Children.Add(lineUnit);
        root.Children.Add(lineSpacing);

        ParagraphSettings? result = null;
        var window = Shell(Loc.T("Dlg_Paragraph"), root, width: 440);
        var ok = new Button { Content = Loc.T("Dlg_OK"), Padding = new Avalonia.Thickness(18, 5, 18, 5), IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) =>
        {
            var alignToken = alignOptions.First(o => o.Radio.IsChecked == true).Token;
            var lineHeightRuleValue = (lineHeightRule.SelectedItem as LineHeightChoice)?.Rule ??
                                      ParagraphFormatting.LineHeightRule.Multiple;
            result = new ParagraphSettings(
                alignToken,
                Parse(indentLeft.Text, 0, 600),
                Parse(indentRight.Text, 0, 600),
                Parse(firstLine.Text, 0, 600),
                Parse(spaceBefore.Text, 0, 600),
                Parse(spaceAfter.Text, 0, 600),
                lineHeightRuleValue == ParagraphFormatting.LineHeightRule.Multiple
                    ? Parse(lineHeight.Text, 0.5, 5)
                    : Parse(lineHeight.Text, 1, 600),
                lineHeightRuleValue);
            window.Close(true);
        };
        var cancel = new Button { Content = Loc.T("Dlg_Cancel"), Padding = new Avalonia.Thickness(18, 5, 18, 5), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        cancel.Click += (_, _) => window.Close(false);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        return await ShowAsync(window) ? result : null;
    }

    private sealed record LineHeightChoice(ParagraphFormatting.LineHeightRule Rule, string Title)
    {
        public override string ToString() => Title;
    }

    private static StackPanel Field(string label, TextBox box)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Avalonia.Thickness(0, 2, 0, 2) };
        panel.Children.Add(new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center });
        box.Width = 90;
        panel.Children.Add(box);
        panel.Children.Add(new TextBlock { Text = Loc.T("Dlg_Pt"), VerticalAlignment = VerticalAlignment.Center, Margin = new Avalonia.Thickness(6, 0, 0, 0) });
        return panel;
    }

    private static TextBox Input(double? value) =>
        new() { Text = value?.ToString("0.##", CultureInfo.CurrentCulture) ?? string.Empty, Padding = new Avalonia.Thickness(4, 3, 4, 3) };

    private static double? Parse(string text, double min, double max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : null;
    }
}
