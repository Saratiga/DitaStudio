using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DitaStudio.Core.Localization;
using DitaStudio.Presentation.ViewModels;

namespace DitaStudio.Desktop;

// Правая кнопка по строке панели «Правки» — меню правки: комментарий рецензента, как комментарий к правке в Word.
public partial class MainWindow
{
    /// <summary>Меню строки правки: «Добавить комментарий…» (у правки с комментарием — «Изменить комментарий…») и «Удалить комментарий».</summary>
    public ContextMenu BuildChangesMenu(ChangeItem item)
    {
        var changes = ViewModel.Changes;
        var comment = new MenuItem { Header = item.HasComment ? Loc.T("Changes_EditComment") : Loc.T("Changes_AddComment") };
        comment.Click += (_, _) => changes.BeginComment(item);

        var items = new List<Control> { comment };
        if (item.HasComment)
        {
            var remove = new MenuItem { Header = Loc.T("Changes_RemoveComment") };
            remove.Click += (_, _) => changes.RemoveComment(item);
            items.Add(remove);
        }

        return new ContextMenu { ItemsSource = items };
    }

    /// <summary>Правая кнопка по строке списка правок: строка выбирается (топик открывается, курсор в блоке) и открывается её меню.</summary>
    private void OnChangesListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(ChangesList).Properties.IsRightButtonPressed ||
            (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not ChangeItem item)
        {
            return;
        }

        e.Handled = true;
        ChangesList.SelectedItem = item;
        BuildChangesMenu(item).Open(ChangesList);
    }
}
