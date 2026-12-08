using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DitaStudio.Core.Localization;
using DitaStudio.Core.Project;
using DitaStudio.Presentation.Services;

namespace DitaStudio.Desktop.Services;

// Окно «Создать ключ»: имя, тип и значение нового keydef в карте.
public sealed partial class AvaloniaDialogService
{
    private static FileFilter[] KeyImageFilters => new[]
    {
        new FileFilter(Loc.T("Dlg_Images"), "*.png", "*.jpg", "*.jpeg", "*.gif", "*.svg", "*.bmp"),
        FileFilter.All
    };

    public async Task<KeyCreateResult?> CreateKeyAsync(DitaProject project, KeyDefinition? existing = null)
    {
        var name = Input();
        name.Watermark = Loc.T("Key_NameHint");

        var kinds = new[]
        {
            new Choice<KeyKind>(KeyKind.Text, Loc.T("Key_KindText")),
            new Choice<KeyKind>(KeyKind.Topic, Loc.T("Key_KindTopic")),
            new Choice<KeyKind>(KeyKind.External, Loc.T("Key_KindExternal")),
            new Choice<KeyKind>(KeyKind.Image, Loc.T("Key_KindImage")),
            new Choice<KeyKind>(KeyKind.Glossary, Loc.T("Key_KindGlossary")),
        };
        var kind = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = kinds, SelectedIndex = 0 };

        var text = Input();
        var topicPath = Input();
        var linkText = Input();
        var url = Input();
        var imagePath = Input();
        var glossaryPath = Input();

        var valuePanel = new StackPanel();
        void RebuildValueFields()
        {
            valuePanel.Children.Clear();
            switch ((kind.SelectedItem as Choice<KeyKind>)?.Value ?? KeyKind.Text)
            {
                case KeyKind.Text:
                    valuePanel.Children.Add(Label(Loc.T("Key_Text")));
                    valuePanel.Children.Add(text);
                    break;
                case KeyKind.Topic:
                    valuePanel.Children.Add(Label(Loc.T("Key_TopicFile")));
                    valuePanel.Children.Add(PickRow(project, topicPath, new[] { FileFilter.All }, Loc.T("Key_TopicFile")));
                    valuePanel.Children.Add(Label(Loc.T("Key_LinkText")));
                    valuePanel.Children.Add(linkText);
                    break;
                case KeyKind.External:
                    valuePanel.Children.Add(Label(Loc.T("Key_Url")));
                    valuePanel.Children.Add(url);
                    valuePanel.Children.Add(Label(Loc.T("Key_LinkText")));
                    valuePanel.Children.Add(linkText);
                    break;
                case KeyKind.Image:
                    valuePanel.Children.Add(Label(Loc.T("Key_ImageFile")));
                    valuePanel.Children.Add(PickRow(project, imagePath, KeyImageFilters, Loc.T("Key_ImageFile")));
                    break;
                case KeyKind.Glossary:
                    valuePanel.Children.Add(Label(Loc.T("Key_GlossaryTopic")));
                    valuePanel.Children.Add(PickRow(project, glossaryPath, new[] { FileFilter.All }, Loc.T("Key_GlossaryTopic")));
                    break;
            }
        }

        kind.SelectionChanged += (_, _) => RebuildValueFields();
        RebuildValueFields();

        if (existing is not null)
        {
            name.Text = existing.Key;
            var initialKind = DetectKind(existing);
            kind.SelectedItem = kinds.First(c => c.Value == initialKind);
            RebuildValueFields();
            switch (initialKind)
            {
                case KeyKind.Text:
                    text.Text = existing.KeyText ?? string.Empty;
                    break;
                case KeyKind.Topic:
                    topicPath.Text = existing.Href ?? string.Empty;
                    linkText.Text = existing.KeyText ?? string.Empty;
                    break;
                case KeyKind.External:
                    url.Text = existing.Href ?? string.Empty;
                    linkText.Text = existing.KeyText ?? string.Empty;
                    break;
                case KeyKind.Image:
                    imagePath.Text = existing.Href ?? string.Empty;
                    break;
                case KeyKind.Glossary:
                    glossaryPath.Text = existing.Href ?? string.Empty;
                    break;
            }
        }

        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            IsVisible = false
        };
        WithBrush(error, "Danger");

        KeyCreateResult? result = null;

        bool TryBuild()
        {
            var keys = name.Text?.Trim();
            error.IsVisible = false;
            var keyKind = (kind.SelectedItem as Choice<KeyKind>)?.Value ?? KeyKind.Text;
            var firstName = (keys ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            if (firstName.Length > 0 && project.Keys.TryGetValue(firstName, out var found))
            {
                if (existing is null || !ReferenceEquals(found.Source, existing.Source))
                {
                    error.Text = Loc.T(existing is null ? "Key_AlreadyExists" : "Key_NameTaken", firstName);
                    error.IsVisible = true;
                    return false;
                }
            }

            if (string.IsNullOrWhiteSpace(keys))
            {
                error.Text = Loc.T("Key_NameRequired");
                error.IsVisible = true;
                return false;
            }

            string? href = null;
            string? value = null;
            switch (keyKind)
            {
                case KeyKind.Text:
                    value = text.Text?.Trim();
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        error.Text = Loc.T("Key_TextRequired");
                        error.IsVisible = true;
                        return false;
                    }

                    break;
                case KeyKind.Topic:
                    href = topicPath.Text?.Trim();
                    value = linkText.Text?.Trim();
                    break;
                case KeyKind.External:
                    href = url.Text?.Trim();
                    value = linkText.Text?.Trim();
                    break;
                case KeyKind.Image:
                    href = imagePath.Text?.Trim();
                    break;
                case KeyKind.Glossary:
                    href = glossaryPath.Text?.Trim();
                    break;
            }

            if (keyKind != KeyKind.Text && string.IsNullOrWhiteSpace(href))
            {
                error.Text = Loc.T("Key_ValueRequired");
                error.IsVisible = true;
                return false;
            }

            result = new KeyCreateResult(keys!, keyKind, href, value);
            return true;
        }

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(Label(Loc.T("Key_Name")));
        root.Children.Add(name);
        root.Children.Add(Label(Loc.T("Key_Kind")));
        root.Children.Add(kind);
        root.Children.Add(valuePanel);
        root.Children.Add(error);

        var window = Shell(existing is null ? Loc.T("Key_DialogTitle") : Loc.T("Key_EditTitle"), root, 520);

        var ok = new Button
        {
            Content = Loc.T("Dlg_OK"),
            Padding = new Thickness(18, 5, 18, 5),
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
            IsDefault = true
        };
        ok.Click += (_, _) =>
        {
            if (TryBuild())
            {
                window.Close(true);
            }
        };

        var cancel = new Button
        {
            Content = Loc.T("Dlg_Cancel"),
            Padding = new Thickness(18, 5, 18, 5),
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(8, 14, 0, 0),
            IsCancel = true
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        window.Opened += (_, _) => name.Focus();
        return await ShowAsync(window) ? result : null;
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

    /// <summary>Окно выбора ключа проекта: фильтр + список «имя — значение/цель»; двойной щелчок выбирает.</summary>
    public async Task<KeyDefinition?> PickKeyAsync(DitaProject project)
    {
        var keys = project.Keys.Values
            .OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => new Choice<KeyDefinition>(k, DescribeKey(k)))
            .ToList();

        var filter = new TextBox { Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(0, 0, 0, 8) };
        filter.Watermark = Loc.T("Key_PickFilter");
        var list = new ListBox { MinHeight = 220 };

        void Refill()
        {
            var query = (filter.Text ?? string.Empty).Trim();
            list.ItemsSource = query.Length == 0
                ? keys
                : keys.Where(c => c.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        filter.TextChanged += (_, _) => Refill();
        list.ItemsSource = keys;
        list.SelectedIndex = keys.Count > 0 ? 0 : -1;

        KeyDefinition? result = null;
        var root = new DockPanel { Margin = new Thickness(16) };
        var window = Shell(Loc.T("Key_PickTitle"), root, 560, 480, autoHeight: false);
        var buttons = Buttons(window, () =>
        {
            if (list.SelectedItem is Choice<KeyDefinition> chosen)
            {
                result = chosen.Value;
            }
        }, Loc.T("Author_Paste"));
        AcceptOnDoubleTap(list, buttons);

        DockPanel.SetDock(filter, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(filter);
        root.Children.Add(buttons);
        root.Children.Add(list);

        window.Opened += (_, _) => filter.Focus();
        return await ShowAsync(window) ? result : null;
    }

    private static string DescribeKey(KeyDefinition key)
    {
        if (key.IsImage)
        {
            return $"🖼 {key.Key} — {key.Href}";
        }

        if (!string.IsNullOrEmpty(key.Href))
        {
            return $"{key.Key} — {key.Href}";
        }

        return string.IsNullOrEmpty(key.KeyText) ? key.Key : $"{key.Key} — {key.KeyText}";
    }

    /// <summary>Поле пути с кнопкой «Обзор…» справа, заполняющей его выбранным файлом.</summary>
    private DockPanel PickRow(DitaProject project, TextBox target, IReadOnlyList<FileFilter> filters, string title)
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
            if (await _files.OpenFileAsync(title, filters, project.RootPath) is { } picked)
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
}
