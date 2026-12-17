using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Project;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Desktop.Services;

/// <summary>
/// Форма «Создать ключ»: имя, необязательное описание, тип и значение нового <c>keydef</c> в карте.
/// Панели полей по типам ключа создаются один раз, а переключение типа лишь меняет их видимость —
/// элементы ввода никогда не переносятся в другого родителя (это и была причина падения при
/// повторном выборе «Ссылки на топик» и при редактировании ключа с <c>href</c>).
/// </summary>
public sealed class KeyDialogForm
{
    private sealed record KindChoice(KeyKind Value, string Title)
    {
        public override string ToString() => Title;
    }

    private readonly DitaProject _project;
    private readonly KeyDefinition? _existing;
    private readonly Func<string, IReadOnlyList<FileFilter>, string, Task<string?>> _pickFile;
    private readonly KindChoice[] _kinds;

    private readonly TextBox _text;
    private readonly TextBox _topicPath;
    private readonly TextBox _linkText;
    private readonly TextBox _url;
    private readonly TextBox _imagePath;
    private readonly TextBox _glossaryPath;

    private readonly Panel _textPanel;
    private readonly Panel _topicPanel;
    private readonly Panel _externalPanel;
    private readonly Panel _linkPanel;
    private readonly Panel _imagePanel;
    private readonly Panel _glossaryPanel;

    private readonly Panel _valuePanel;

    public StackPanel Root { get; }

    public ComboBox Kind { get; }

    public TextBox NameBox { get; }

    public TextBox DescriptionBox { get; }

    public TextBlock Error { get; }

    public TextBlock GlossaryHint { get; }

    public KeyDialogForm(DitaProject project, KeyDefinition? existing,
        Func<string, IReadOnlyList<FileFilter>, string, Task<string?>> pickFile)
    {
        _project = project;
        _existing = existing;
        _pickFile = pickFile;

        NameBox = new TextBox { Name = "KeyNameBox", Watermark = Loc.T("Key_NameHint"), Padding = new Thickness(4, 3, 4, 3) };
        DescriptionBox = new TextBox { Name = "KeyDescriptionBox", Watermark = Loc.T("Key_DescriptionHint"), Padding = new Thickness(4, 3, 4, 3) };

        _kinds = new[]
        {
            new KindChoice(KeyKind.Text, Loc.T("Key_KindText")),
            new KindChoice(KeyKind.Topic, Loc.T("Key_KindTopic")),
            new KindChoice(KeyKind.External, Loc.T("Key_KindExternal")),
            new KindChoice(KeyKind.Image, Loc.T("Key_KindImage")),
            new KindChoice(KeyKind.Glossary, Loc.T("Key_KindGlossary")),
        };
        Kind = new ComboBox
        {
            Name = "KeyKindBox",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = _kinds
        };

        _text = new TextBox { Name = "KeyValueBox", Padding = new Thickness(4, 3, 4, 3) };
        _topicPath = new TextBox { Name = "TopicPathBox", Padding = new Thickness(4, 3, 4, 3) };
        _linkText = new TextBox { Name = "LinkTextBox", Padding = new Thickness(4, 3, 4, 3) };
        _url = new TextBox { Name = "UrlBox", Padding = new Thickness(4, 3, 4, 3) };
        _imagePath = new TextBox { Name = "ImagePathBox", Padding = new Thickness(4, 3, 4, 3) };
        _glossaryPath = new TextBox { Name = "GlossaryPathBox", Padding = new Thickness(4, 3, 4, 3) };

        _textPanel = new StackPanel();
        _textPanel.Children.Add(Label(Loc.T("Key_Text")));
        _textPanel.Children.Add(_text);

        _topicPanel = new StackPanel();
        _topicPanel.Children.Add(Label(Loc.T("Key_TopicFile")));
        _topicPanel.Children.Add(PickRow(_topicPath, new[] { FileFilter.All }, Loc.T("Key_TopicFile")));

        _externalPanel = new StackPanel();
        _externalPanel.Children.Add(Label(Loc.T("Key_Url")));
        _externalPanel.Children.Add(_url);

        // Текст ссылки общий для «Ссылки на топик» и «Внешнего адреса» — один TextBox в своей панели,
        // чтобы значение не терялось при переключении типа и не было повторного переноса в другого родителя.
        _linkPanel = new StackPanel();
        _linkPanel.Children.Add(Label(Loc.T("Key_LinkText")));
        _linkPanel.Children.Add(_linkText);

        _imagePanel = new StackPanel();
        _imagePanel.Children.Add(Label(Loc.T("Key_ImageFile")));
        _imagePanel.Children.Add(PickRow(_imagePath, KeyImageFilters, Loc.T("Key_ImageFile")));

        _glossaryPanel = new StackPanel();
        _glossaryPanel.Children.Add(Label(Loc.T("Key_GlossaryTopic")));
        _glossaryPanel.Children.Add(PickRow(_glossaryPath, new[] { FileFilter.All }, Loc.T("Key_GlossaryTopic")));

        _valuePanel = new StackPanel();
        _valuePanel.Children.Add(_textPanel);
        _valuePanel.Children.Add(_topicPanel);
        _valuePanel.Children.Add(_externalPanel);
        _valuePanel.Children.Add(_linkPanel);
        _valuePanel.Children.Add(_imagePanel);
        _valuePanel.Children.Add(_glossaryPanel);

        GlossaryHint = new TextBlock
        {
            Name = "KeyGlossaryHint",
            Text = Loc.T("Key_GlossaryHint"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Margin = new Thickness(0, 8, 0, 0),
            IsVisible = false
        };
        Muted(GlossaryHint);

        Error = new TextBlock
        {
            Name = "KeyErrorText",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            IsVisible = false
        };
        WithBrush(Error, "Danger");

        Root = new StackPanel();
        Root.Children.Add(Label(Loc.T("Key_Name")));
        Root.Children.Add(NameBox);
        Root.Children.Add(Label(Loc.T("Key_Description")));
        Root.Children.Add(DescriptionBox);
        Root.Children.Add(Label(Loc.T("Key_Kind")));
        Root.Children.Add(Kind);
        Root.Children.Add(GlossaryHint);
        Root.Children.Add(_valuePanel);
        Root.Children.Add(Error);

        Kind.SelectionChanged += (_, _) => ApplyKind();
        SelectKind(KeyKind.Text);

        if (existing is not null)
        {
            LoadExisting(existing);
        }
    }

    /// <summary>Выбирает тип ключа; видимость панелей и подсказки глоссария обновляется обработчиком смены выбора.</summary>
    public void SelectKind(KeyKind kind)
    {
        Kind.SelectedItem = _kinds.First(c => c.Value == kind);
    }

    /// <summary>Проверяет поля и собирает результат; при ошибке показывает текст и возвращает false.</summary>
    public bool TryBuild(out KeyCreateResult? result)
    {
        var keys = NameBox.Text?.Trim();
        Error.IsVisible = false;
        var keyKind = (Kind.SelectedItem as KindChoice)?.Value ?? KeyKind.Text;
        var firstName = (keys ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        if (firstName.Length > 0 && _project.Keys.TryGetValue(firstName, out var found))
        {
            if (_existing is null || !ReferenceEquals(found.Source, _existing.Source))
            {
                Error.Text = Loc.T(_existing is null ? "Key_AlreadyExists" : "Key_NameTaken", firstName);
                Error.IsVisible = true;
                result = null;
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(keys))
        {
            Error.Text = Loc.T("Key_NameRequired");
            Error.IsVisible = true;
            result = null;
            return false;
        }

        string? href = null;
        string? value = null;
        switch (keyKind)
        {
            case KeyKind.Text:
                value = _text.Text?.Trim();
                if (string.IsNullOrWhiteSpace(value))
                {
                    Error.Text = Loc.T("Key_TextRequired");
                    Error.IsVisible = true;
                    result = null;
                    return false;
                }

                break;
            case KeyKind.Topic:
                href = _topicPath.Text?.Trim();
                value = _linkText.Text?.Trim();
                break;
            case KeyKind.External:
                href = _url.Text?.Trim();
                value = _linkText.Text?.Trim();
                break;
            case KeyKind.Image:
                href = _imagePath.Text?.Trim();
                break;
            case KeyKind.Glossary:
                href = _glossaryPath.Text?.Trim();
                break;
        }

        if (keyKind != KeyKind.Text && string.IsNullOrWhiteSpace(href))
        {
            Error.Text = Loc.T("Key_ValueRequired");
            Error.IsVisible = true;
            result = null;
            return false;
        }

        result = new KeyCreateResult(keys!, keyKind, href, value, DescriptionBox.Text?.Trim());
        return true;
    }

    /// <summary>Заполняет поля значениями существующего ключа и выбирает его тип.</summary>
    private void LoadExisting(KeyDefinition existing)
    {
        NameBox.Text = existing.Key;
        DescriptionBox.Text = existing.Description ?? string.Empty;
        var initialKind = DetectKind(existing);
        SelectKind(initialKind);
        switch (initialKind)
        {
            case KeyKind.Text:
                _text.Text = existing.KeyText ?? string.Empty;
                break;
            case KeyKind.Topic:
                _topicPath.Text = existing.Href ?? string.Empty;
                _linkText.Text = existing.KeyText ?? string.Empty;
                break;
            case KeyKind.External:
                _url.Text = existing.Href ?? string.Empty;
                _linkText.Text = existing.KeyText ?? string.Empty;
                break;
            case KeyKind.Image:
                _imagePath.Text = existing.Href ?? string.Empty;
                break;
            case KeyKind.Glossary:
                _glossaryPath.Text = existing.Href ?? string.Empty;
                break;
        }
    }

    private void ApplyKind()
    {
        var kind = (Kind.SelectedItem as KindChoice)?.Value ?? KeyKind.Text;
        _textPanel.IsVisible = kind == KeyKind.Text;
        _topicPanel.IsVisible = kind == KeyKind.Topic;
        _externalPanel.IsVisible = kind == KeyKind.External;
        _linkPanel.IsVisible = kind is KeyKind.Topic or KeyKind.External;
        _imagePanel.IsVisible = kind == KeyKind.Image;
        _glossaryPanel.IsVisible = kind == KeyKind.Glossary;
        GlossaryHint.IsVisible = kind == KeyKind.Glossary;
    }

    /// <summary>Поле пути с кнопкой «Обзор…» справа, заполняющей его выбранным файлом.</summary>
    private DockPanel PickRow(TextBox target, IReadOnlyList<FileFilter> filters, string title)
    {
        var browse = new Button
        {
            Content = Loc.T("Key_Browse"),
            Padding = new Thickness(12, 3),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        browse.Click += async (_, _) =>
        {
            if (await _pickFile(title, filters, _project.RootPath) is { } picked)
            {
                target.Text = picked;
            }
        };

        var row = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        row.Children.Add(target);
        return row;
    }

    private static KeyKind DetectKind(KeyDefinition key)
    {
        if (string.IsNullOrEmpty(key.Href))
        {
            return KeyKind.Text;
        }

        if (key.Scope == "external")
        {
            return KeyKind.External;
        }

        if (key.Format is "png" or "jpg" or "jpeg" or "gif" or "svg" or "bmp")
        {
            return KeyKind.Image;
        }

        return KeyKind.Topic; // глоссарий без format неотличим — редактируется как «Ссылка на топик»
    }

    private static FileFilter[] KeyImageFilters => new[]
    {
        new FileFilter(Loc.T("Dlg_Images"), "*.png", "*.jpg", "*.jpeg", "*.gif", "*.svg", "*.bmp"),
        FileFilter.All
    };

    private static TextBlock Label(string text) => Muted(new TextBlock
    {
        Text = text,
        Margin = new Thickness(0, 10, 0, 3),
        FontSize = 12
    });

    /// <summary>Приглушённый цвет текста из темы — следует за переключением темы.</summary>
    private static TextBlock Muted(TextBlock block) => WithBrush(block, "TextMuted");

    private static TextBlock WithBrush(TextBlock block, string key)
    {
        block.Bind(TextBlock.ForegroundProperty, block.GetResourceObservable(key));
        return block;
    }
}
