using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Desktop.Views;
using DitaStudio.Presentation.Services;
using DitaStudio.Presentation.ViewModels;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop;

// Подменю «Вставить элемент» в контекстном меню режима «Автор» — то же, что меню «Вставка»
// и панель «Вставка», но прямо у курсора.
public partial class MainWindow
{
    private DocumentView CreateDocumentView(DitaProject project, DitaDocument document, IPdfPrinter pdfPrinter)
    {
        var view = new DocumentView(project, document, pdfPrinter);
        view.AuthorEditor.FootnoteEditRequested += (_, fn) => _ = ViewModel.Insert.EditFootnoteAsync(fn);
        if (_livePreview)
        {
            view.ShowLivePreview = true;
        }

        view.AuthorEditor.CaptionNameRequested += (_, _) => ViewModel.Insert.RenameCaptionCommand.Execute(null);
        view.AuthorEditor.CaretFormattingChanged += (_, _) =>
        {
            RefreshFormatButtons();
            // Выделены слова или курсор в словах со своим продуктом — панель «Атрибуты» показывает их, а не блок.
            ViewModel.SidePanels.RefreshAttributesIfTargetChanged();
        };
        view.AuthorEditor.ContextMenuBuilding += (_, items) =>
        {
            if (ViewModel.Current?.Author.CurrentNode is { } node && TableCommands.CellOf(node) is not null)
            {
                items.AddRange(BuildTableMenuItems());
                items.Add(new Separator());
            }
            else if (ViewModel.Current?.Author.CaptionedAtCursor() is { Name: "fig" })
            {
                items.Add(CommandItem(Loc.T("Menu_FigureName"), ViewModel.Insert.RenameCaptionCommand));
                items.Add(new Separator());
            }

            if (ViewModel.Current?.Author.CurrentNode is { Name: "title" } title)
            {
                items.Add(new MenuItem
                {
                    Header = Loc.T("Menu_UnnumberedTitle"),
                    ToggleType = MenuItemToggleType.CheckBox,
                    IsChecked = TocRules.IsUnnumbered(title),
                    Command = ViewModel.Insert.ToggleUnnumberedTitleCommand
                });
                items.Add(new Separator());
            }

            var wrap = new MenuItem { Header = Loc.T("Menu_WrapIn"), IsEnabled = view.AuthorEditor.WrapOptions().Count > 0 };
            wrap.Click += (_, _) => view.AuthorEditor.ShowWrapMenu();
            items.Add(wrap);
            items.Add(BuildFormatMenu());
            items.Add(BuildInsertMenu());
        };
        return view;
    }

    /// <summary>Пункты ячейки таблицы: строки, столбцы, объединение, атрибуты.</summary>
    internal List<Control> BuildTableMenuItems()
    {
        var insert = ViewModel.Insert;
        MenuItem Table(string header, TableOperation operation) =>
            new() { Header = header, Command = insert.EditTableCommand, CommandParameter = operation };

        var cellAttributes = new MenuItem { Header = Loc.T("Win_CellAttributes") };
        cellAttributes.Click += (_, _) => RightTabs.SelectedIndex = 0;
        var tableProperties = new MenuItem { Header = Loc.T("Win_TableProperties") };
        tableProperties.Click += (_, _) =>
        {
            if (ViewModel.Current is { } pane && pane.Author.CurrentNode is { } node &&
                TableCommands.CellOf(node) is { } cell && TableCommands.TableOf(cell) is { } table)
            {
                pane.FocusNode(table);
                RightTabs.SelectedIndex = 0;
            }
        };

        return new List<Control>
        {
            new MenuItem { Header = Loc.T("Menu_TableName"), Command = insert.RenameCaptionCommand },
            cellAttributes,
            new Separator(),
            Table(Loc.T("Menu_InsertRowAbove"), TableOperation.InsertRowAbove),
            Table(Loc.T("Menu_InsertRowBelow"), TableOperation.InsertRowBelow),
            Table(Loc.T("Menu_DeleteRow"), TableOperation.DeleteRow),
            new Separator(),
            Table(Loc.T("Menu_InsertColumnLeft"), TableOperation.InsertColumnLeft),
            Table(Loc.T("Menu_InsertColumnRight"), TableOperation.InsertColumnRight),
            Table(Loc.T("Menu_DeleteColumn"), TableOperation.DeleteColumn),
            new Separator(),
            new MenuItem { Header = Loc.T("Win_MergeWithTheCellOnThe"), Command = insert.MergeCellRightCommand, InputGesture = new KeyGesture(Key.Right, KeyModifiers.Control | KeyModifiers.Alt) },
            new MenuItem { Header = Loc.T("Win_MergeWithTheCellBelow"), Command = insert.MergeCellDownCommand, InputGesture = new KeyGesture(Key.Down, KeyModifiers.Control | KeyModifiers.Alt) },
            Table(Loc.T("Menu_SplitCell"), TableOperation.SplitCell),
            new Separator(),
            new MenuItem { Header = Loc.T("Menu_SelectRow"), Command = insert.SelectTableRowCommand },
            new MenuItem { Header = Loc.T("Menu_SelectColumn"), Command = insert.SelectTableColumnCommand },
            new MenuItem { Header = Loc.T("Menu_Borders"), ItemsSource = Authoring.AuthorView.BorderMenuItems((edges, _) => insert.SetCellBordersCommand.Execute(edges)) },
            new Separator(),
            tableProperties
        };
    }

    /// <summary>Оформление текущего блока или выделения: выравнивание (размер и цвет — там же).</summary>
    internal MenuItem BuildFormatMenu()
    {
        var node = ViewModel.Current?.Author.CurrentNode;
        var current = node is null ? null : TextFormatting.AlignmentOf(node) ?? "left";
        var align = TextFormatting.Alignments.Select(a => (Control)new MenuItem
        {
            Header = a.Label,
            Command = ViewModel.Insert.SetAlignmentCommand,
            CommandParameter = a.Token,
            ToggleType = MenuItemToggleType.Radio,
            IsChecked = current == a.Css
        }).ToList();

        var cell = node is null ? null : TableCommands.CellOf(node);
        var valign = TextFormatting.Valigns.Select(v => (Control)new MenuItem
        {
            Header = v.Label,
            Command = ViewModel.Insert.SetVerticalAlignmentCommand,
            CommandParameter = v.Token,
            ToggleType = MenuItemToggleType.Radio,
            IsChecked = cell is { Name: "entry" } && (cell.GetAttribute("valign") ?? "top") == v.Token
        }).ToList();

        var sizes = ViewModel.Insert.FontSizes.Select(size => (Control)new MenuItem
        {
            Header = size == InsertViewModel.NormalSize || size == InsertViewModel.CustomSize ? size : size + Loc.T("Win_Pt"),
            Command = ViewModel.Insert.SetFontSizeCommand,
            CommandParameter = size
        }).ToList();

        var colors = TextFormatting.Colors.Select(c => (Control)new MenuItem
        {
            Header = c.Label,
            Icon = Swatch(c.Hex),
            Command = ViewModel.Insert.SetTextColorCommand,
            CommandParameter = c.Token
        }).Append(new MenuItem
          {
              Header = Loc.T("Win_MoreColors"),
              Command = ViewModel.Insert.SetTextColorCommand,
              CommandParameter = InsertViewModel.CustomColor
          })
          .Append(new Separator())
          .Append(new MenuItem { Header = Loc.T("Win_NoColor"), Command = ViewModel.Insert.SetTextColorCommand, CommandParameter = null })
          .ToList();

        var marks = MarkerMenuItems();

        var placeable = PagePlacement.PlaceableFor(node);
        var place = placeable is null ? null : PagePlacement.Of(placeable);
        var positions = new List<Control>
        {
            new MenuItem
            {
                Header = Loc.T("Menu_PlacementNormal"),
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = place is null,
                Command = ViewModel.Insert.SetPagePlacementCommand,
                CommandParameter = null
            },
            new Separator()
        };
        positions.AddRange(PagePlacement.Positions.Select(p => (Control)new MenuItem
        {
            Header = p.Label,
            ToggleType = MenuItemToggleType.Radio,
            IsChecked = place == p.Token,
            Command = ViewModel.Insert.SetPagePlacementCommand,
            CommandParameter = p.Token
        }));

        return new MenuItem
        {
            Header = Loc.T("Win_Formatting"),
            ItemsSource = new List<Control>
            {
                new MenuItem { Header = Loc.T("Win_Alignment"), ItemsSource = align },
                new MenuItem { Header = Loc.T("Win_Valign"), ItemsSource = valign, IsEnabled = cell is { Name: "entry" } },
                new MenuItem
                {
                    Header = Loc.T("Menu_ParagraphSettings"),
                    Command = ViewModel.Insert.ParagraphSettingsCommand,
                    IsEnabled = node is not null
                },
                new MenuItem
                {
                    Header = Loc.T("Menu_FirstLineIndentAll"),
                    Command = ViewModel.Insert.ApplyFirstLineToAllCommand,
                    IsEnabled = ViewModel.Current is not null
                },
                new MenuItem { Header = Loc.T("Win_FontSize"), ItemsSource = sizes },
                new MenuItem { Header = Loc.T("Win_TextColor"), ItemsSource = colors },
                new MenuItem { Header = Loc.T("Win_Marker"), ItemsSource = marks },
                new Separator(),
                new MenuItem
                {
                    Header = Loc.T("Menu_NumberedParagraph"),
                    ToggleType = MenuItemToggleType.CheckBox,
                    IsChecked = node is { Name: "p" } && HeadingNumbering.IsNumbered(node),
                    IsEnabled = node is { Name: "p" },
                    Command = ViewModel.Insert.ToggleNumberedParagraphCommand
                },
                new MenuItem
                {
                    Header = Loc.T("Menu_PagePlacement"),
                    ItemsSource = positions,
                    IsEnabled = placeable is not null
                }
            }
        };
    }

    /// <summary>Пункты маркера: четыре цвета, «Другой цвет…» и «Нет цвета» — для меню «Оформление» и палитры кнопки.</summary>
    private List<Control> MarkerMenuItems()
    {
        var items = TextFormatting.Marks.Select(m => (Control)new MenuItem
        {
            Header = m.Label,
            Icon = Swatch(m.Hex),
            Command = ViewModel.Insert.SetMarkerCommand,
            CommandParameter = m.Token
        }).ToList();
        items.Add(new MenuItem { Header = Loc.T("Win_MoreColors"), Command = ViewModel.Insert.SetMarkerCommand, CommandParameter = InsertViewModel.CustomMarker });
        items.Add(new Separator());
        items.Add(new MenuItem { Header = Loc.T("Win_NoColor2"), Command = ViewModel.Insert.SetMarkerCommand, CommandParameter = null });
        return items;
    }

    /// <summary>Меню кнопки «Уравнение» (как в Word): новое уравнение, выключная формула и готовые формулы.</summary>
    private void BuildEquationMenu()
    {
        var items = new List<Control>
        {
            new MenuItem { Header = Loc.T("Eq_New"), Command = ViewModel.Insert.InsertEquationCommand, CommandParameter = null, FontWeight = Avalonia.Media.FontWeight.SemiBold },
            new MenuItem { Header = Loc.T("Eq_Block"), Command = ViewModel.Insert.InsertEquationCommand, CommandParameter = Core.Editing.Equations.BlockKey },
            new Separator()
        };
        foreach (var equation in Core.Editing.Equations.BuiltIn)
        {
            items.Add(new MenuItem
            {
                Header = new StackPanel
                {
                    Spacing = 1,
                    Children =
                    {
                        new TextBlock { Text = equation.Name, FontSize = 11, Opacity = 0.75 },
                        new TextBlock { Text = EquationPreview(equation.Markup), FontFamily = new Avalonia.Media.FontFamily("Cambria Math, Times New Roman, serif"), FontSize = 15 }
                    }
                },
                Command = ViewModel.Insert.InsertEquationCommand,
                CommandParameter = equation.Key
            });
        }

        EquationButton.Flyout = new MenuFlyout { ItemsSource = items };
    }

    /// <summary>Формула в меню — одной строкой: степени и индексы надстрочными знаками Юникода, где они есть.</summary>
    internal static string EquationPreview(string markup)
    {
        const string digits = "0123456789+−=()nikaα";
        const string sup = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼⁽⁾ⁿⁱᵏᵃᵅ";
        const string sub = "₀₁₂₃₄₅₆₇₈₉₊₋₌₍₎ₙᵢₖₐα";
        var result = new System.Text.StringBuilder();
        var mode = 0;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(markup, "<(/?)(sup|sub|i)>|[^<]+"))
        {
            if (m.Groups[2].Success)
            {
                if (m.Groups[2].Value != "i")
                {
                    mode = m.Groups[1].Value == "/" ? 0 : m.Groups[2].Value == "sup" ? 1 : 2;
                }

                continue;
            }

            foreach (var ch in m.Value)
            {
                var index = digits.IndexOf(ch);
                result.Append(mode == 0 || index < 0 ? ch : (mode == 1 ? sup : sub)[index]);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Меню кнопки «№» на панели: нумерация «по заголовкам» (как раньше) и явные уровни 1…6 — как выбор уровня
    /// многоуровневого списка в Word; последний пункт снимает нумерацию.
    /// </summary>
    private void BuildNumberedParagraphMenu()
    {
        var items = new List<Control>();
        for (var i = 0; i < ViewModel.Insert.NumberedParagraphChoices.Count; i++)
        {
            var choice = ViewModel.Insert.NumberedParagraphChoices[i];
            if (i == 1 || i == ViewModel.Insert.NumberedParagraphChoices.Count - 1)
            {
                items.Add(new Separator());
            }

            items.Add(new MenuItem
            {
                Header = choice.Label,
                Command = ViewModel.Insert.SetNumberedParagraphCommand,
                CommandParameter = choice.Token
            });
        }

        NumberedParagraphButton.Flyout = new MenuFlyout { ItemsSource = items };
    }

    /// <summary>Меню межстрочного интервала как в Word: три готовых множителя, минимум/точно в пунктах и произвольный множитель в параметрах абзаца.</summary>
    private void BuildLineSpacingMenu()
    {
        var items = new List<Control>
        {
            new MenuItem
            {
                Header = Loc.T("Dlg_LineHeightSingle"),
                Command = ViewModel.Insert.SetLineHeightCommand,
                CommandParameter = "single"
            },
            new MenuItem
            {
                Header = Loc.T("Dlg_LineHeightOneAndHalf"),
                Command = ViewModel.Insert.SetLineHeightCommand,
                CommandParameter = "1_5"
            },
            new MenuItem
            {
                Header = Loc.T("Dlg_LineHeightDouble"),
                Command = ViewModel.Insert.SetLineHeightCommand,
                CommandParameter = "double"
            },
            new Separator(),
            new MenuItem
            {
                Header = Loc.T("Dlg_LineHeightAtLeastMenu"),
                Command = ViewModel.Insert.SetLineHeightCommand,
                CommandParameter = "min"
            },
            new MenuItem
            {
                Header = Loc.T("Dlg_LineHeightExactMenu"),
                Command = ViewModel.Insert.SetLineHeightCommand,
                CommandParameter = "exact"
            },
            new MenuItem
            {
                Header = Loc.T("Dlg_LineHeightMultipleMenu"),
                Command = ViewModel.Insert.ParagraphSettingsCommand
            }
        };
        LineSpacingButton.Flyout = new MenuFlyout { ItemsSource = items };
    }

    /// <summary>
    /// Меню стрелки у кнопки маркированного списка: выбор маркера для списка под курсором (класс marker-… на ul) — от кружка
    /// до «без маркера»; сама иконка кнопки вставляет список (в пункте списка — вложенный).
    /// </summary>
    private void BuildListMarkerMenu()
    {
        var items = new List<Control>();
        foreach (var choice in ViewModel.Insert.ListMarkerChoices)
        {
            items.Add(new MenuItem
            {
                Header = choice.Label,
                Command = ViewModel.Insert.SetListMarkerCommand,
                CommandParameter = choice.Token
            });
        }

        items.Add(new Separator());
        items.Add(new MenuItem
        {
            Header = Loc.T("Menu_ListMarkerUsual"),
            Command = ViewModel.Insert.SetListMarkerCommand,
            CommandParameter = null
        });
        BulletMarkerButton.Flyout = new MenuFlyout { ItemsSource = items };
    }

    /// <summary>
    /// Меню стрелки у кнопки нумерованного списка: библиотека нумерации, как в Word (нет, 1., 1), I., A., a), a., i.),
    /// и «Обычная нумерация» — снимает класс number-… с ol под курсором.
    /// </summary>
    private void BuildNumberedListMenu()
    {
        var items = new List<Control>();
        foreach (var choice in ViewModel.Insert.ListNumberingChoices)
        {
            items.Add(new MenuItem
            {
                Header = choice.Label,
                Command = ViewModel.Insert.SetListNumberingCommand,
                CommandParameter = choice.Token
            });
        }

        items.Add(new Separator());
        items.Add(new MenuItem
        {
            Header = Loc.T("Menu_ListNumberingUsual"),
            Command = ViewModel.Insert.SetListNumberingCommand,
            CommandParameter = null
        });
        NumberedListMenuButton.Flyout = new MenuFlyout { ItemsSource = items };
    }

    /// <summary>Панель кнопки «Символ» (как в Word): сетка частых и недавних знаков и «Другие символы…».</summary>
    private void BuildSymbolPanel()
    {
        var grid = new WrapPanel { Width = 5 * 34 };
        var panel = new StackPanel { Margin = new Avalonia.Thickness(4), Children = { grid } };
        void Fill()
        {
            grid.Children.Clear();
            foreach (var symbol in Core.Editing.Symbols.Quick)
            {
                var button = new Button
                {
                    Content = symbol.Text == "\u00A0" ? "⍽" : symbol.Text,
                    Width = 32,
                    Height = 30,
                    Margin = new Avalonia.Thickness(1),
                    Padding = new Avalonia.Thickness(0),
                    FontSize = 15,
                    HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Command = ViewModel.Insert.InsertSymbolCommand,
                    CommandParameter = symbol.Text
                };
                ToolTip.SetTip(button, symbol.Name);
                button.Click += (_, _) => SymbolButton.Flyout?.Hide();
                grid.Children.Add(button);
            }
        }

        var more = new Button
        {
            Content = Loc.T("Sym_More"),
            Margin = new Avalonia.Thickness(1, 6, 1, 1),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
        };
        more.Click += async (_, _) =>
        {
            SymbolButton.Flyout?.Hide();
            if (await SymbolWindow.PickAsync(this) is { } chosen)
            {
                ViewModel.Insert.InsertSymbolCommand.Execute(chosen);
            }
        };
        panel.Children.Add(more);
        var flyout = new Flyout { Content = panel };
        flyout.Opening += (_, _) => Fill(); // недавние символы — первыми
        SymbolButton.Flyout = flyout;
    }

    /// <summary>Меню «Границы» как в Word: у кнопки на панели и в «Структура → Таблица → Границы выделенных ячеек».</summary>
    private void BuildCellBordersMenus()
    {
        List<Control> Items() => Authoring.AuthorView.BorderMenuItems((edges, _) => ViewModel.Insert.SetCellBordersCommand.Execute(edges));
        CellBordersMenu.ItemsSource = Items();
        CellBordersButton.Flyout = new MenuFlyout { ItemsSource = Items() };
    }

    /// <summary>Палитра кнопки «Маркер» на панели: цвета, «Другой цвет…», «Нет цвета» (с выделением снимает маркер, без — ластик).</summary>
    private void BuildMarkerPalette()
    {
        var panel = new StackPanel { Width = 170, Margin = new Avalonia.Thickness(4) };
        var swatches = new WrapPanel();
        foreach (var (token, label, hex) in TextFormatting.Marks)
        {
            var swatch = new Button
            {
                Content = Swatch(hex),
                Padding = new Avalonia.Thickness(4),
                Margin = new Avalonia.Thickness(2),
                Command = ViewModel.Insert.SetMarkerCommand,
                CommandParameter = token
            };
            ToolTip.SetTip(swatch, label);
            swatch.Click += (_, _) => MarkerButton.Flyout?.Hide();
            swatches.Children.Add(swatch);
        }

        panel.Children.Add(swatches);
        var custom = new Button
        {
            Content = Loc.T("Win_MoreColors"),
            Margin = new Avalonia.Thickness(2, 6, 2, 0),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            Command = ViewModel.Insert.SetMarkerCommand,
            CommandParameter = InsertViewModel.CustomMarker
        };
        custom.Click += (_, _) => MarkerButton.Flyout?.Hide();
        panel.Children.Add(custom);
        var none = new Button
        {
            Content = Loc.T("Win_NoColor2"),
            Margin = new Avalonia.Thickness(2, 4, 2, 2),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            Command = ViewModel.Insert.SetMarkerCommand,
            CommandParameter = null
        };
        none.Click += (_, _) => MarkerButton.Flyout?.Hide();
        panel.Children.Add(none);
        MarkerButton.Flyout = new Flyout { Content = panel };
    }

    /// <summary>Кнопка «Маркер»: подсвечена, пока включена кисть; полоска под буквой — цвет кисти.</summary>
    /// <summary>
    /// Кнопки оформления показывают оформление текста под курсором: Ж, К, Ч, код и выравнивание — нажатыми, размер — в поле размера, цвет текста
    /// и маркера — полоской под кнопкой. Повторное нажатие нажатой кнопки снимает оформление (см. InsertViewModel.Format).
    /// </summary>
    internal void RefreshFormatButtons()
    {
        var formatting = ViewModel.Current?.Author.FormattingAtCursor() ?? Presentation.Authoring.CaretFormatting.None;
        BoldButton.Classes.Set("active", formatting.Has("b"));
        ItalicButton.Classes.Set("active", formatting.Has("i"));
        UnderlineButton.Classes.Set("active", formatting.Has("u"));
        StrikeButton.Classes.Set("active", formatting.Has("line-through"));
        SubscriptButton.Classes.Set("active", formatting.Has("sub"));
        SuperscriptButton.Classes.Set("active", formatting.Has("sup"));
        CodeButton.Classes.Set("active", formatting.Has("codeph"));
        var align = formatting.Align;
        AlignLeftButton.Classes.Set("active", align == "left");
        AlignCenterButton.Classes.Set("active", align == "center");
        AlignRightButton.Classes.Set("active", align == "right");
        AlignJustifyButton.Classes.Set("active", align == "justify");

        // Размер под курсором — подсказкой в поле (выбор пункта сразу применил бы размер).
        FontSizeBox.PlaceholderText = formatting.SizePt is { } size
            ? size.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + Loc.T("Win_Pt")
            : Loc.T("Ph_FontSize");
        ColorButton.Classes.Set("active", formatting.ColorHex is not null);
        ColorSwatch.Fill = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(formatting.ColorHex ?? "#C00000"));
        if (ViewModel.Current?.Author.MarkerPenActive != true)
        {
            MarkerSwatch.Fill = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(formatting.MarkHex ?? "#FFFF00"));
        }
    }

    internal void RefreshMarkerButton()
    {
        var author = ViewModel.Current?.Author;
        var active = author?.MarkerPenActive == true;
        MarkerButton.Classes.Set("active", active);
        if (active && author!.MarkerPenToken is { } token && TextFormatting.ParseMarkToken(token) is { } hex)
        {
            MarkerSwatch.Fill = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(hex));
        }
    }

    private static Border Swatch(string hex) => new()
    {
        Width = 14,
        Height = 14,
        CornerRadius = new Avalonia.CornerRadius(2),
        Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(hex))
    };

    /// <summary>Палитра кнопки «Цвет текста» на панели: образцы цветов и «Без цвета».</summary>
    private void BuildColorPalette()
    {
        var panel = new WrapPanel { Width = 150, Margin = new Avalonia.Thickness(4) };
        foreach (var (token, label, hex) in TextFormatting.Colors)
        {
            var swatch = new Button
            {
                Content = Swatch(hex),
                Padding = new Avalonia.Thickness(4),
                Margin = new Avalonia.Thickness(2),
                Command = ViewModel.Insert.SetTextColorCommand,
                CommandParameter = token
            };
            ToolTip.SetTip(swatch, label);
            swatch.Click += (_, _) => ColorButton.Flyout?.Hide();
            panel.Children.Add(swatch);
        }

        var custom = new Button
        {
            Content = Loc.T("Win_MoreColors"),
            Margin = new Avalonia.Thickness(2, 6, 2, 2),
            Command = ViewModel.Insert.SetTextColorCommand,
            CommandParameter = InsertViewModel.CustomColor
        };
        custom.Click += (_, _) => ColorButton.Flyout?.Hide();
        panel.Children.Add(custom);

        var none = new Button
        {
            Content = Loc.T("Win_NoColor"),
            Margin = new Avalonia.Thickness(2, 6, 2, 2),
            Command = ViewModel.Insert.SetTextColorCommand,
            CommandParameter = null
        };
        none.Click += (_, _) => ColorButton.Flyout?.Hide();
        panel.Children.Add(none);
        ColorButton.Flyout = new Flyout { Content = panel };
    }

    /// <summary>Список размеров на панели: применить и сбросить выбор (можно выбрать тот же снова).</summary>
    private void OnFontSizeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: string size } box)
        {
            ViewModel.Insert.SetFontSizeCommand.Execute(size);
            box.SelectedItem = null;
        }
    }

    /// <summary>
    /// Частые вставки, затем все допустимые у курсора элементы: фразовые — в строку текста,
    /// блочные — после текущего блока; «Все элементы…» открывает панель «Вставка».
    /// </summary>
    internal MenuItem BuildInsertMenu()
    {
        var insert = ViewModel.Insert;
        var (inline, after) = insert.InsertCandidates();
        var items = new List<Control>
        {
            CommandItem(Loc.T("Menu_Footnote"), insert.InsertFootnoteCommand),
            CommandItem(Loc.T("Menu_InsertImage"), insert.InsertImageCommand),
            CommandItem(Loc.T("Menu_ImageAsFigure"), insert.WrapImageAsFigureCommand),
            CommandItem(Loc.T("Menu_ToggleCaption"), insert.ToggleCaptionCommand),
            CommandItem(Loc.T("Menu_CaptionNameItem"), insert.RenameCaptionCommand),
            CommandItem(Loc.T("Menu_CrossReference"), insert.InsertXrefCommand),
            CommandItem(Loc.T("Menu_InsertKey"), insert.InsertKeyCommand),
            CommandItem(Loc.T("Menu_InsertTable"), insert.InsertTableCommand),
            new Separator(),
            ElementsItem(Loc.T("Win_IntoTheLineOfText"), inline),
            ElementsItem(Loc.T("Win_BlockAfterTheCurrentOne"), after),
            new Separator()
        };

        var all = new MenuItem { Header = Loc.T("Win_AllElements"), InputGesture = new KeyGesture(Key.E, KeyModifiers.Control) };
        all.Click += (_, _) => FocusPalette();
        items.Add(all);
        return new MenuItem { Header = Loc.T("Win_InsertElement"), ItemsSource = items };
    }

    private static MenuItem CommandItem(string header, ICommand command) => new() { Header = header, Command = command };

    private MenuItem ElementsItem(string header, IReadOnlyList<ElementDef> defs)
    {
        var children = defs.Select(def =>
        {
            var item = new MenuItem
            {
                Header = string.IsNullOrWhiteSpace(def.Description) ? $"<{def.Name}>" : $"{def.Description}  <{def.Name}>"
            };
            item.Click += (_, _) => ViewModel.Insert.InsertElementCommand.Execute(def.Name);
            return item;
        }).ToList();

        return new MenuItem { Header = header, ItemsSource = children, IsEnabled = children.Count > 0 };
    }
}
