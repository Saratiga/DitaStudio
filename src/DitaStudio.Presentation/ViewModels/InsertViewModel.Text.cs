using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Core.Templates;
using DitaStudio.Presentation.Plugins;
using DitaStudio.Presentation.Services;
using DitaStudio.Core.Localization;

namespace DitaStudio.Presentation.ViewModels;

// Оформление текста: размер, цвет, маркер, выравнивание, размещение на странице, нумерация, правки рецензента.
public partial class InsertViewModel
{
    [RelayCommand]
    private void TogglePageBreakBeforeTitle()
    {
        var node = _docs.Current?.Author.CurrentNode;
        if (node is null || node.Name != "title")
        {
            _shell.StatusText = Loc.T("Msg_SelectATitleForExampleA");
            return;
        }

        var enabled = _docs.Current!.Author.ToggleCurrentOutputClass("page-break-before");
        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        _shell.StatusText = enabled == true
            ? Loc.T("Msg_PageBreakBeforeTheTitleIs")
            : Loc.T("Msg_PageBreakBeforeTheTitleIs2");
    }

    /// <summary>Выравнивание текущего блока: align-left (по умолчанию — класс снимается), -center, -right, -justify.</summary>
    [RelayCommand]
    private void SetAlignment(string? token)
    {
        var author = _docs.Current?.Author;
        if (author?.CurrentNode is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAParagraph2");
            return;
        }

        var value = token is null or "align-left" ? null : token;
        if (author.SetCurrentBlockFormat(TextFormatting.AlignPrefix, value))
        {
            _docs.RefreshAllTabTitles();
            _hooks.RefreshAttributePanel?.Invoke();
            _shell.StatusText = Loc.T("Msg_Alignment") + TextFormatting.Alignments.First(a => a.Token == (value ?? "align-left")).Label.ToLowerInvariant() + ".";
        }
    }

    /// <summary>Вертикальное выравнивание ячейки таблицы: top (по умолчанию — атрибут снимается), middle, bottom.</summary>
    [RelayCommand]
    private void SetVerticalAlignment(string? token)
    {
        var author = _docs.Current?.Author;
        if (author?.CurrentNode is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInATable");
            return;
        }

        var value = token is null or "top" ? null : token;
        if (author.SetCellValign(value))
        {
            _docs.RefreshAllTabTitles();
            _hooks.RefreshAttributePanel?.Invoke();
            _shell.StatusText = Loc.T("Msg_VerticalAlignment") +
                TextFormatting.Valigns.First(a => a.Token == (value ?? "top")).Label.ToLowerInvariant() + ".";
        }
        else
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInATable");
        }
    }

    /// <summary>Диалог «Параметры абзаца»: читает текущие значения блока, применяет выбранные одной операцией.</summary>
    [RelayCommand]
    private async Task ParagraphSettings()
    {
        var author = _docs.Current?.Author;
        if (author?.CurrentNode is not { } node)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAParagraph4");
            return;
        }

        var lineHeight = ParagraphFormatting.LineHeightSettingsOf(node);
        var current = new ParagraphSettings(
            TextFormatting.AlignmentOf(node) is { } css ? TextFormatting.Alignments.First(a => a.Css == css).Token : null,
            ParagraphFormatting.IndentLeftOf(node),
            ParagraphFormatting.IndentRightOf(node),
            ParagraphFormatting.FirstLineOf(node),
            ParagraphFormatting.SpaceBeforeOf(node),
            ParagraphFormatting.SpaceAfterOf(node),
            lineHeight?.Value,
            lineHeight?.Rule ?? ParagraphFormatting.LineHeightRule.Multiple);

        var result = await _ui.Dialogs.ParagraphSettingsAsync(current);
        if (result is null)
        {
            return;
        }

        var groups = new List<(string, string?)>
        {
            (TextFormatting.AlignPrefix, result.Alignment is null or "align-left" ? null : result.Alignment),
            (ParagraphFormatting.IndentLeftPrefix, result.IndentLeftPt is { } indentLeft ? ParagraphFormatting.MakeToken(ParagraphFormatting.IndentLeftPrefix, indentLeft) : null),
            (ParagraphFormatting.IndentRightPrefix, result.IndentRightPt is { } indentRight ? ParagraphFormatting.MakeToken(ParagraphFormatting.IndentRightPrefix, indentRight) : null),
            (ParagraphFormatting.FirstLinePrefix, result.FirstLinePt is { } firstLine ? ParagraphFormatting.MakeToken(ParagraphFormatting.FirstLinePrefix, firstLine) : null),
            (ParagraphFormatting.SpaceBeforePrefix, result.SpaceBeforePt is { } spaceBefore ? ParagraphFormatting.MakeToken(ParagraphFormatting.SpaceBeforePrefix, spaceBefore) : null),
            (ParagraphFormatting.SpaceAfterPrefix, result.SpaceAfterPt is { } spaceAfter ? ParagraphFormatting.MakeToken(ParagraphFormatting.SpaceAfterPrefix, spaceAfter) : null),
            (ParagraphFormatting.LineHeightPrefix, result.LineHeight is { } lineHeightValue
                ? ParagraphFormatting.LineHeightToken(result.LineHeightRule, lineHeightValue)
                : null)
        };

        if (author.SetBlockFormats(groups))
        {
            _docs.RefreshAllTabTitles();
            _hooks.RefreshAttributePanel?.Invoke();
            _shell.StatusText = Loc.T("Msg_ParagraphSettingsApplied");
        }
    }

    /// <summary>
    /// Быстрый выбор межстрочного интервала из меню на панели: готовые множители или запрос
    /// значения в пунктах для «Минимум»/«Точно». Произвольный множитель остаётся в «Параметрах абзаца».
    /// </summary>
    [RelayCommand]
    private async Task SetLineHeight(string? choice)
    {
        var author = _docs.Current?.Author;
        if (author?.CurrentNode is not { } node)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAParagraph4");
            return;
        }

        string? token;
        switch (choice)
        {
            case "single":
                token = ParagraphFormatting.LineHeightToken(ParagraphFormatting.LineHeightRule.Multiple, 1);
                break;
            case "1_5":
                token = ParagraphFormatting.LineHeightToken(ParagraphFormatting.LineHeightRule.Multiple, 1.5);
                break;
            case "double":
                token = ParagraphFormatting.LineHeightToken(ParagraphFormatting.LineHeightRule.Multiple, 2);
                break;
            case "min":
            case "exact":
            {
                var rule = choice == "min" ? ParagraphFormatting.LineHeightRule.AtLeast : ParagraphFormatting.LineHeightRule.Exact;
                var current = ParagraphFormatting.LineHeightSettingsOf(node);
                var initial = current is { } settings && settings.Rule == rule
                    ? settings.Value.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture)
                    : "12";
                var text = await _ui.Dialogs.PromptTextAsync(
                    Loc.T(rule == ParagraphFormatting.LineHeightRule.AtLeast ? "Msg_LineHeightAtLeastTitle" : "Msg_LineHeightExactTitle"),
                    Loc.T("Msg_LineHeightValueLabel"), initial, Loc.T("Msg_LineHeightValueHint"));
                if (text is null)
                {
                    return;
                }

                if (!double.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var value) ||
                    !double.IsFinite(value) || value <= 0 || value > 600)
                {
                    _shell.StatusText = Loc.T("Msg_LineHeightInvalid");
                    return;
                }

                var rounded = Math.Round(value, 2);
                if (rounded < 1 || rounded > 600)
                {
                    _shell.StatusText = Loc.T("Msg_LineHeightInvalid");
                    return;
                }

                token = ParagraphFormatting.LineHeightToken(rule, rounded);
                break;
            }
            default:
                return;
        }

        if (author.SetBlockFormats(new[] { (ParagraphFormatting.LineHeightPrefix, token) }))
        {
            _docs.RefreshAllTabTitles();
            _hooks.RefreshAttributePanel?.Invoke();
            _shell.StatusText = Loc.T("Msg_ParagraphSettingsApplied");
        }
    }

    /// <summary>Отступ первой строки 1,5 пт сразу всем абзацам и заголовкам документа — одна операция отмены.</summary>
    [RelayCommand]
    private void ApplyFirstLineToAll()
    {
        var author = _docs.Current?.Author;
        if (author is null)
        {
            return;
        }

        if (!author.ApplyFirstLineIndentToAll())
        {
            return;
        }

        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        _shell.StatusText = Loc.T("Msg_FirstLineIndentApplied");
    }

    /// <summary>Размеры шрифта для списка на панели: «Обычный» и размеры в пт.</summary>
    public IReadOnlyList<string> FontSizes => new[] { NormalSize }.Concat(TextFormatting.Sizes.Select(s => s.ToString())).Append(CustomSize).ToList();

    /// <summary>Пункт списка размеров: спросить число пунктов (дробные — через точку или запятую).</summary>
    public static string CustomSize => Loc.T("Msg_Other");

    public static string NormalSize => Loc.T("Msg_Normal");

    /// <summary>Размер шрифта выделения или дальнейшего набора: "10" (пт) или «Обычный»/null — снять.</summary>
    [RelayCommand]
    private async Task SetFontSize(string? size)
    {
        if (size == CustomSize)
        {
            var typed = await _ui.Dialogs.PromptTextAsync(Loc.T("Msg_CustomFontSize"), Loc.T("Msg_SizePt"),
                (_docs.Current?.Author.CurrentNode is { } node && TextFormatting.SizeOf(node) is { } current ? current : 11).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture),
                Loc.T("Msg_From00To10", TextFormatting.MinCustomSize, TextFormatting.MaxCustomSize));
            if (typed is null)
            {
                return;
            }

            if (!double.TryParse(typed.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var custom) ||
                custom < TextFormatting.MinCustomSize || custom > TextFormatting.MaxCustomSize)
            {
                _shell.StatusText = Loc.T("Msg_TheSizeMustBeANumber", TextFormatting.MinCustomSize, TextFormatting.MaxCustomSize);
                return;
            }

            size = custom.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }

        var parsed = double.TryParse(size?.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var points);
        var token = parsed ? TextFormatting.SizeToken(points) : null;
        ApplyTextFormat(TextFormatting.SizePrefix, token, token is null ? Loc.T("Msg_FontSizeCleared") : Loc.T("Msg_FontSize00Pt", TextFormatting.ParseSizeToken(token)));
    }

    /// <summary>Параметр команды цвета текста «Другой цвет…».</summary>
    public const string CustomColor = "custom";

    /// <summary>Цвет выделения/набора: именованный color-*, свой color-rrggbb, null — снять.</summary>
    [RelayCommand]
    private async Task SetTextColor(string? token)
    {
        if (token == CustomColor)
        {
            var current = _docs.Current?.Author.CurrentNode is { } node
                ? TextFormatting.ColorOf(node)
                : null;
            var picked = await _ui.Dialogs.PickColorAsync(Loc.T("Win_TextColor"), current);
            if (picked is null || TextFormatting.ColorToken(picked) is not { } custom)
            {
                return;
            }

            token = custom;
        }

        var normalized = token is null ? null : TextFormatting.ParseColorToken(token);
        var className = normalized is null ? null : TextFormatting.ColorToken(normalized);
        var label = TextFormatting.Colors.FirstOrDefault(c => c.Token == className).Label?.ToLowerInvariant()
            ?? normalized
            ?? className
            ?? token!;
        ApplyTextFormat(TextFormatting.ColorPrefix, className,
            className is null ? Loc.T("Msg_TextColorCleared") : Loc.T("Msg_TextColor0", label));
    }

    /// <summary>
    /// Маркер, как «Цвет выделения текста» в Word: есть выделение — закрашивается сразу; нет — включается кисть этого цвета (дальше
    /// выделение мышью красит текст, пока не нажат <c>Esc</c> или тот же значок). Параметр: <c>mark-red</c>…, <c>null</c> — «Нет цвета»
    /// (с выделением снимает маркер, без — «ластик»), <c>custom</c> — выбрать свой цвет в окне.
    /// </summary>
    [RelayCommand]
    private async Task SetMarker(string? token)
    {
        var author = _docs.Current?.Author;
        if (author is null)
        {
            _shell.StatusText = Loc.T("Msg_OpenADocumentAndSelectText");
            return;
        }

        if (token == CustomMarker)
        {
            var current = author.MarkerPenToken is { } pen ? TextFormatting.ParseMarkToken(pen) : null;
            var picked = await _ui.Dialogs.PickColorAsync(Loc.T("Msg_MarkerColor"), current);
            if (picked is null || TextFormatting.MarkToken(picked) is not { } custom)
            {
                return;
            }

            token = custom;
        }

        if (author.HasTextSelection)
        {
            ApplyTextFormat(TextFormatting.MarkPrefix, token, token is null ? Loc.T("Msg_MarkerRemoved") : Loc.T("Msg_Marker0", MarkerLabel(token)));
            return;
        }

        // Выделения нет — кисть: тот же цвет второй раз выключает её.
        if (author.MarkerPenActive && author.MarkerPenToken == token)
        {
            author.StopMarkerPen();
            _shell.StatusText = Loc.T("Msg_MarkerModeOff");
            return;
        }

        if (author.StartMarkerPen(token))
        {
            _shell.StatusText = token is null
                ? Loc.T("Msg_MarkerModeEraserSelectTextWith")
                : Loc.T("Msg_MarkerMode0SelectTextWith", MarkerLabel(token));
        }
        else
        {
            _shell.StatusText = Loc.T("Msg_TheMarkerIsNotAvailableHere");
        }
    }

    /// <summary>Параметр команды маркера «Другой цвет…».</summary>
    public const string CustomMarker = "custom";

    private static string MarkerLabel(string token) =>
        TextFormatting.Marks.FirstOrDefault(m => m.Token == token) is { Label: not null } named
            ? named.Label.ToLowerInvariant()
            : TextFormatting.ParseMarkToken(token) ?? token;

    private void ApplyTextFormat(string prefix, string? token, string done)
    {
        var author = _docs.Current?.Author;
        if (author?.CurrentNode is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInTheText2");
            return;
        }

        if (author.ApplyTextFormat(prefix, token))
        {
            _docs.RefreshAllTabTitles();
            _hooks.RefreshAttributePanel?.Invoke();
            _shell.StatusText = done;
        }
        else
        {
            _shell.StatusText = Loc.T("Msg_TextFormattingIsNotAvailableHere");
        }
    }

    /// <summary>
    /// Положение блока на отдельном листе PDF/DOCX: "place-bottom-right" и т. п. (<see cref="PagePlacement"/>),
    /// null — обычное, в тексте.
    /// </summary>
    [RelayCommand]
    private void SetPagePlacement(string? token)
    {
        var author = _docs.Current?.Author;
        if (author?.CurrentNode is null || PagePlacement.PlaceableFor(author.CurrentNode) is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAParagraph3");
            return;
        }

        if (author.SetCurrentBlockFormat(PagePlacement.Prefix, token))
        {
            _docs.RefreshAllTabTitles();
            _hooks.RefreshAttributePanel?.Invoke();
            _shell.StatusText = PagePlacement.LabelOf(token) is { } label
                ? Loc.T("Msg_TheBlockIsOnASeparate", label.ToLowerInvariant())
                : Loc.T("Msg_TheBlockIsInTheText");
        }
    }

    /// <summary>Нумерованный абзац (пункт): номер по заголовкам — 2.3.1 (outputclass numbered).</summary>
    [RelayCommand]
    private void ToggleNumberedParagraph()
    {
        var node = _docs.Current?.Author.CurrentNode;
        if (node is null || node.Name != "p")
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAParagraph4");
            return;
        }

        SetNumberedParagraph(HeadingNumbering.TokenOf(node) is null ? HeadingNumbering.NumberedClass : null);
    }

    /// <summary>Варианты нумерации абзаца для выпадающего списка: «по заголовкам», уровни 1…6 и «без нумерации».</summary>
    public IReadOnlyList<NumberedParagraphChoice> NumberedParagraphChoices { get; } = new[]
    {
        new NumberedParagraphChoice(Loc.T("Numbered_Auto"), HeadingNumbering.NumberedClass),
        new NumberedParagraphChoice("1.", HeadingNumbering.Token(1)),
        new NumberedParagraphChoice("1.1.", HeadingNumbering.Token(2)),
        new NumberedParagraphChoice("1.1.1.", HeadingNumbering.Token(3)),
        new NumberedParagraphChoice("1.1.1.1.", HeadingNumbering.Token(4)),
        new NumberedParagraphChoice("1.1.1.1.1.", HeadingNumbering.Token(5)),
        new NumberedParagraphChoice("1.1.1.1.1.1.", HeadingNumbering.Token(6)),
        new NumberedParagraphChoice(Loc.T("Numbered_None"), null)
    };

    /// <summary>Маркеры маркированного списка для выпадающего списка кнопки «маркированный список» и «Без маркера».</summary>
    public IReadOnlyList<NumberedParagraphChoice> ListMarkerChoices { get; } =
        ListMarkers.All.Select(marker => new NumberedParagraphChoice($"{marker.Text}  {marker.Label}".Trim(), marker.Token)).ToList();

    /// <summary>Маркер маркированного списка под курсором (класс marker-… на ul); null — свой маркер снимается.</summary>
    [RelayCommand]
    private void SetListMarker(string? token)
    {
        var author = _docs.Current?.Author;
        if (author is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInTheText3");
            return;
        }

        if (!author.SetListMarkerToken(token))
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInTheList");
            return;
        }

        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        _shell.StatusText = token is null
            ? Loc.T("Msg_TheListHasTheUsualMarker")
            : Loc.T("Msg_TheListMarker0", ListMarkers.All.First(m => m.Token == token).Label);
    }

    /// <summary>Виды нумерации нумерованного списка для выпадающего списка рядом с кнопкой «Нумерованный список».</summary>
    public IReadOnlyList<NumberedParagraphChoice> ListNumberingChoices { get; } =
        ListNumberings.All.Select(style => new NumberedParagraphChoice(style.Label, style.Token)).ToList();

    /// <summary>Вид нумерации нумерованного списка под курсором (класс number-… на ol); null — обычная нумерация.</summary>
    [RelayCommand]
    private void SetListNumbering(string? token)
    {
        var author = _docs.Current?.Author;
        if (author is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInTheText3");
            return;
        }

        if (!author.SetListNumberingToken(token))
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInTheNumberedList");
            return;
        }

        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        _shell.StatusText = token is null
            ? Loc.T("Msg_TheListHasUsualNumbering")
            : Loc.T("Msg_TheListNumbering0", ListNumberings.All.First(s => s.Token == token).Label);
    }

    /// <summary>Нумерованный абзац с выбранным уровнем (токен класса); null — без нумерации.</summary>
    [RelayCommand]
    private void SetNumberedParagraph(string? token)
    {
        var node = _docs.Current?.Author.CurrentNode;
        if (node is null || node.Name != "p")
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAParagraph4");
            return;
        }

        if (!_docs.Current!.Author.SetNumberedParagraphToken(token))
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAParagraph4");
            return;
        }

        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        _shell.StatusText = token is null
            ? Loc.T("Msg_TheParagraphIsNoLongerNumbered")
            : token == HeadingNumbering.NumberedClass
                ? Loc.T("Msg_TheParagraphIsNumberedWhenPublished")
                : Loc.T("Msg_TheParagraphIsNumberedAtLevel1", token.Replace(HeadingNumbering.NumberedClass + "-", string.Empty));
    }

    /// <summary>Заголовок «без номера»: не нумеруется и не попадает в оглавление (outputclass nonumber).</summary>
    [RelayCommand]
    private void ToggleUnnumberedTitle()
    {
        var node = _docs.Current?.Author.CurrentNode;
        if (node is null || node.Name != "title")
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInATopic");
            return;
        }

        var enabled = _docs.Current!.Author.ToggleCurrentOutputClass(TocRules.NoNumberClass);
        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        _shell.StatusText = enabled == true
            ? Loc.T("Msg_TitleWithoutNumberWhenPublishedIt")
            : Loc.T("Msg_TheTitleIsNumberedAgainAnd");
    }

    [RelayCommand]
    private void ToggleRevChanged()
    {
        var node = _docs.Current?.Author.CurrentNode;
        if (node is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInTheElement");
            return;
        }

        var enabled = _docs.Current!.Author.ToggleCurrentRev();
        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        _shell.StatusText = enabled == true
            ? Loc.T("Msg_TheElementIsMarkedAsChanged")
            : Loc.T("Msg_TheChangeMarkWasRemoved");
    }

    [RelayCommand]
    private void MarkTrackedInserted() => MarkTracked(TrackChanges.StatusNew);

    [RelayCommand]
    private void MarkTrackedChanged() => MarkTracked(TrackChanges.StatusChanged);

    [RelayCommand]
    private void MarkTrackedDeleted() => MarkTracked(TrackChanges.StatusDeleted);

    /// <summary>Track changes: выделенные слова (обёртка ph) или, без выделения, блок под курсором.</summary>
    private void MarkTracked(string status)
    {
        var author = _docs.Current?.Author;
        if (author?.CurrentNode is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInTheElement2");
            return;
        }

        var selection = author.HasTextSelection;
        switch (status)
        {
            case TrackChanges.StatusNew:
                author.MarkCurrentInserted();
                break;
            case TrackChanges.StatusChanged:
                author.MarkCurrentChanged();
                break;
            default:
                author.MarkCurrentDeleted();
                break;
        }

        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        var label = status switch
        {
            TrackChanges.StatusNew => Loc.T("Track_Inserted"),
            TrackChanges.StatusChanged => Loc.T("Track_Changed"),
            _ => Loc.T("Track_Deleted")
        };
        _shell.StatusText = selection
            ? Loc.T("Msg_TrackSelectionMarked", label.ToLowerInvariant())
            : status switch
            {
                TrackChanges.StatusNew => Loc.T("Msg_TheElementIsMarkedAsInserted"),
                TrackChanges.StatusChanged => Loc.T("Msg_TrackMarkedChanged"),
                _ => Loc.T("Msg_TheElementIsMarkedAsDeleted")
            };
    }

    [RelayCommand]
    private void AcceptTrackedChange()
    {
        if (_docs.Current?.Author.TrackedAtCursor() is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAnElement2");
            return;
        }

        _docs.Current!.Author.AcceptCurrentTrackedChange();
        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        _shell.StatusText = Loc.T("Msg_ChangeAccepted");
    }

    [RelayCommand]
    private void RejectTrackedChange()
    {
        if (_docs.Current?.Author.TrackedAtCursor() is null)
        {
            _shell.StatusText = Loc.T("Msg_PutTheCursorInAnElement2");
            return;
        }

        _docs.Current!.Author.RejectCurrentTrackedChange();
        _docs.RefreshAllTabTitles();
        _hooks.RefreshAttributePanel?.Invoke();
        _shell.StatusText = Loc.T("Msg_ChangeRejected");
    }
}

/// <summary>Пункт выпадающего списка нумерации абзаца: подпись («1.1.») и класс («numbered-2»); null — без нумерации.</summary>
public sealed record NumberedParagraphChoice(string Label, string? Token);
