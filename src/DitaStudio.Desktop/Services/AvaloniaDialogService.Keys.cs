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
    public async Task<KeyCreateResult?> CreateKeyAsync(DitaProject project, KeyDefinition? existing = null)
    {
        // Форма целиком в отдельном классе KeyDialogForm: панели полей создаются один раз,
        // переключение типа меняет только видимость (без повторного переноса полей в другого родителя).
        var form = new KeyDialogForm(project, existing,
            (title, filters, initial) => _files.OpenFileAsync(title, filters, initial));
        KeyCreateResult? result = null;

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(form.Root);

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
            if (form.TryBuild(out var built))
            {
                result = built;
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

        window.Opened += (_, _) => form.NameBox.Focus();
        return await ShowAsync(window) ? result : null;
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
}
