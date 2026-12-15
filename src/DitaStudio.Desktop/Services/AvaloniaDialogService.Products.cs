using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DitaStudio.Core.Project;
using DitaStudio.Presentation.Services;
using DitaStudio.Core.Localization;

namespace DitaStudio.Desktop.Services;

// Список продуктов проекта и «Условия сборки» с выбором продуктов.
public sealed partial class AvaloniaDialogService
{
    /// <summary>
    /// Окно «Список продуктов»: добавить и удалить продукты проекта, импортировать список из файла другого проекта (объединить или
    /// заменить) и экспортировать свой. Возвращает новый список или null (отмена).
    /// </summary>
    public async Task<ProductsEditResult?> EditProductsAsync(DitaProject project)
    {
        var products = project.Products.ToList();
        var renames = new List<ProductRename>();
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(Wrapped(Loc.T("Dlg_ProjectProductsAreTheValuesOf") +
                                   Loc.T("Dlg_AndTickedInBuildConditionsA")));

        // Папка списка — настройка редактора: путь общий для всех проектов, список в ней — тоже.
        panel.Children.Add(Label(Loc.T("Dlg_ProductListFolder")));
        var folderBox = Input(ProductListFolder.Load() ?? string.Empty);
        folderBox.Watermark = Loc.T("Dlg_ProductListFolderWatermark");
        AutomationProperties.SetName(folderBox, Loc.T("Dlg_ProductListFolder"));
        var browseFolder = new Button { Content = Loc.T("Xref_ExternalBrowse"), Padding = new Thickness(12, 3), Margin = new Thickness(8, 0, 0, 0) };
        var folderRow = new DockPanel();
        DockPanel.SetDock(browseFolder, Dock.Right);
        folderRow.Children.Add(browseFolder);
        folderRow.Children.Add(folderBox);
        panel.Children.Add(folderRow);
        panel.Children.Add(Muted(new TextBlock { Text = Loc.T("Dlg_ProductListFolderHint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) }));

        var list = new ListBox { Height = 200, Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetName(list, Loc.T("Hdr_ProjectProducts"));
        var status = Muted(new TextBlock { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(list);

        void Refresh()
        {
            var rows = new List<Control>();
            for (var i = 0; i < products.Count; i++)
            {
                var product = products[i];
                var index = i;
                var row = new StackPanel { Margin = new Thickness(2, 3, 2, 3) };
                row.Children.Add(new TextBlock { Text = product.Name, TextWrapping = TextWrapping.Wrap });
                if (product.Description.Length > 0)
                {
                    row.Children.Add(Muted(new TextBlock
                    {
                        Text = product.Description,
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap
                    }));
                }

                var editItem = new MenuItem { Header = Loc.T("Dlg_EditProduct") };
                editItem.Click += async (_, _) => await EditProductAsync(index);
                row.ContextMenu = new ContextMenu { Items = { editItem } };
                rows.Add(row);
            }

            list.ItemsSource = rows;
        }

        Refresh();

        var nameBox = Input(string.Empty);
        nameBox.Watermark = Loc.T("Dlg_ProductName");
        AutomationProperties.SetName(nameBox, Loc.T("Dlg_NewProductName"));
        var descriptionBox = Input(string.Empty);
        descriptionBox.Watermark = Loc.T("Dlg_DescriptionOptional");
        AutomationProperties.SetName(descriptionBox, Loc.T("Dlg_NewProductDescription"));
        var add = new Button { Content = Loc.T("Dlg_Add"), Padding = new Thickness(12, 3), Margin = new Thickness(0, 6, 0, 0) };
        var remove = new Button { Content = Loc.T("Dlg_DeleteSelected"), Padding = new Thickness(12, 3), Margin = new Thickness(8, 6, 0, 0) };
        var edit = new Button { Content = Loc.T("Dlg_EditProduct"), Padding = new Thickness(12, 3), Margin = new Thickness(8, 6, 0, 0) };

        // Редактирование продукта: название и описание; переименование запоминается, чтобы применить его к проекту по «ОК».
        async Task EditProductAsync(int index)
        {
            if (index < 0 || index >= products.Count)
            {
                return;
            }

            var current = products[index];
            if (await AskProductAsync(current) is not { } edited)
            {
                return;
            }

            var newName = ProductList.NormalizeName(edited.Name);
            if (newName.Length == 0)
            {
                return;
            }

            if (products.Where((_, i) => i != index).Any(p => string.Equals(p.Name, newName, StringComparison.OrdinalIgnoreCase)))
            {
                status.Text = Loc.T("Dlg_Product0IsAlreadyInThe", newName);
                return;
            }

            if (!string.Equals(current.Name, newName, StringComparison.Ordinal))
            {
                renames.Add(new ProductRename(current.Name, newName));
            }

            products[index] = new ProductInfo(newName, (edited.Description ?? string.Empty).Trim());
            Refresh();
            list.SelectedIndex = index;
            status.Text = Loc.T("Dlg_ProductEdited0", newName);
        }

        void AddCurrent()
        {
            var name = ProductList.NormalizeName(nameBox.Text);
            if (name.Length == 0)
            {
                return;
            }

            if (products.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                status.Text = Loc.T("Dlg_Product0IsAlreadyInThe", name);
                return;
            }

            products.Add(new ProductInfo(name, (descriptionBox.Text ?? string.Empty).Trim()));
            nameBox.Text = string.Empty;
            descriptionBox.Text = string.Empty;
            status.Text = Loc.T("Dlg_Added0", name);
            Refresh();
        }

        // Выбрана папка, где список уже есть, — он показывается в окне (сохранится туда же по «ОК»).
        void LoadFromFolder()
        {
            var folder = (folderBox.Text ?? string.Empty).Trim();
            if (folder.Length == 0)
            {
                return;
            }

            var file = ProductListFolder.FileIn(folder);
            try
            {
                if (File.Exists(file))
                {
                    products = ProductList.Read(file);
                    renames.Clear();
                    status.Text = Loc.T("Dlg_ProductListLoadedFromFolder", products.Count);
                    Refresh();
                }
                else
                {
                    status.Text = Loc.T("Dlg_ProductListWillBeSavedToFolder");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text = Loc.T("Dlg_CouldNotReadTheList") + ex.Message;
            }
        }

        browseFolder.Click += async (_, _) =>
        {
            var start = (folderBox.Text ?? string.Empty).Trim() is { Length: > 0 } typed && Directory.Exists(typed) ? typed : project.RootPath;
            if (await _files.OpenFolderAsync(Loc.T("Dlg_ProductListFolder"), start) is { } picked)
            {
                folderBox.Text = picked;
                LoadFromFolder();
            }
        };
        folderBox.LostFocus += (_, _) =>
        {
            if (!string.Equals((folderBox.Text ?? string.Empty).Trim(), ProductListFolder.Load() ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            {
                LoadFromFolder();
            }
        };

        add.Click += (_, _) => AddCurrent();
        edit.Click += async (_, _) => await EditProductAsync(list.SelectedIndex);
        nameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                AddCurrent();
                e.Handled = true;
            }
        };
        remove.Click += (_, _) =>
        {
            if (list.SelectedIndex is >= 0 and var index && index < products.Count)
            {
                status.Text = Loc.T("Dlg_RemovedFromTheList0The", products[index].Name);
                products.RemoveAt(index);
                Refresh();
            }
        };

        var import = new Button { Content = Loc.T("Dlg_ImportFromFile"), Padding = new Thickness(12, 3), Margin = new Thickness(0, 6, 0, 0) };
        var export = new Button { Content = Loc.T("Dlg_ExportToFile"), Padding = new Thickness(12, 3), Margin = new Thickness(8, 6, 0, 0) };
        var filters = new[] { new FileFilter(Loc.T("Dlg_ProductList"), "*.ditastudio-products", "*.json", "*.txt"), FileFilter.All };
        import.Click += async (_, _) =>
        {
            var file = await _files.OpenFileAsync(Loc.T("Dlg_ProductListOfAnotherProject"), filters, project.RootPath);
            if (file is null)
            {
                return;
            }

            List<ProductInfo> imported;
            try
            {
                imported = ProductList.Read(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text = Loc.T("Dlg_CouldNotReadTheList") + ex.Message;
                return;
            }

            if (imported.Count == 0)
            {
                status.Text = Loc.T("Dlg_TheFileHasNoProducts");
                return;
            }

            var answer = products.Count == 0
                ? AskResult.Yes
                : await AskAsync(Loc.T("Dlg_ImportProductList"),
                    Loc.T("Dlg_ProductsInTheFile0Yes", imported.Count),
                    AskButtons.YesNoCancel);
            if (answer == AskResult.Cancel)
            {
                return;
            }

            var before = products.Count;
            products = answer == AskResult.Yes ? ProductList.Merge(products, imported) : imported;
            if (answer != AskResult.Yes)
            {
                renames.Clear();
            }
            status.Text = answer == AskResult.Yes ? Loc.T("Dlg_ProductsAdded0", products.Count - before) : Loc.T("Dlg_ListReplaced0Products", products.Count);
            Refresh();
        };
        export.Click += async (_, _) =>
        {
            var file = await _files.SaveFileAsync(Loc.T("Dlg_SaveProductList"), filters, "products.ditastudio-products", project.RootPath);
            if (file is null)
            {
                return;
            }

            try
            {
                ProductList.Write(file, products);
                status.Text = Loc.T("Dlg_ListSaved") + file;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text = Loc.T("Dlg_CouldNotSave") + ex.Message;
            }
        };

        panel.Children.Add(Label(Loc.T("Dlg_NewProduct")));
        panel.Children.Add(nameBox);
        panel.Children.Add(descriptionBox);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { add, remove, edit } });
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { import, export } });
        panel.Children.Add(status);

        ProductsEditResult? result = null;
        var window = Shell(Loc.T("Dlg_ProductList"), new ScrollViewer { Content = panel }, 520, 640);
        panel.Children.Add(Buttons(window, () =>
        {
            result = new ProductsEditResult(ProductList.Clean(products), renames.ToList());
            var folder = (folderBox.Text ?? string.Empty).Trim();
            try
            {
                if (folder.Length > 0)
                {
                    Directory.CreateDirectory(folder);
                }

                ProductListFolder.Save(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                project.Settings.Report(Loc.T("Dlg_CouldNotSave") + ex.Message);
            }
        }));
        return await ShowAsync(window) ? result : null;
    }

    /// <summary>Окно «Редактировать продукт»: название и описание; null — отмена.</summary>
    private async Task<ProductInfo?> AskProductAsync(ProductInfo product)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(Label(Loc.T("Dlg_ProductName")));
        var nameBox = Input(product.Name);
        AutomationProperties.SetName(nameBox, Loc.T("Dlg_NewProductName"));
        panel.Children.Add(nameBox);
        panel.Children.Add(Label(Loc.T("Dlg_ProductDescription")));
        var descriptionBox = Input(product.Description);
        descriptionBox.Watermark = Loc.T("Dlg_DescriptionOptional");
        AutomationProperties.SetName(descriptionBox, Loc.T("Dlg_NewProductDescription"));
        panel.Children.Add(descriptionBox);

        ProductInfo? result = null;
        var window = Shell(Loc.T("Dlg_EditProductTitle"), panel, 420, 220);
        panel.Children.Add(Buttons(window, () =>
        {
            result = new ProductInfo(ProductList.NormalizeName(nameBox.Text), (descriptionBox.Text ?? string.Empty).Trim());
        }));
        return await ShowAsync(window) ? result : null;
    }

    /// <summary>
    /// «Условия сборки»: продукты отмечаются флажками — в публикацию попадают отмеченные (и элементы без product); у элемента
    /// с несколькими продуктами — если отмечен хотя бы один. Остальные условные атрибуты — как раньше: отметка исключает значение.
    /// Кнопка «Список продуктов…» правит список проекта.
    /// </summary>
    public async Task<ConditionsResult?> PublishConditionsAsync(DitaProject project, ConditionsResult? current)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };
        var found = CollectConditionValues(project);

        // ---- продукты: отмечены — входят в публикацию
        panel.Children.Add(Label(Loc.T("Dlg_ProductsWhatGoesIntoThePublication")));
        panel.Children.Add(Muted(new TextBlock
        {
            Text = Loc.T("Dlg_TickTheProductsThePublicationIs") +
                   Loc.T("Dlg_AnElementWithSeveralProductsIs"),
            TextWrapping = TextWrapping.Wrap
        }));
        var productPanel = new StackPanel();
        var productChecks = new List<(string Name, CheckBox Box)>();
        var renamed = new List<ProductRename>();
        var included = new HashSet<string>(StringComparer.Ordinal);
        var excludedNow = current is not null && current.Exclude.TryGetValue("product", out var ex) ? ex : new HashSet<string>();

        void BuildProductChecks(IEnumerable<string> names, Func<string, bool> isIncluded)
        {
            productPanel.Children.Clear();
            productChecks.Clear();
            var all = names.Distinct(StringComparer.Ordinal).ToList();
            foreach (var name in all)
            {
                var box = new CheckBox { Content = name, Margin = new Thickness(8, 2, 0, 2), IsChecked = isIncluded(name) };
                AutomationProperties.SetName(box, Loc.T("Dlg_Product") + name);
                productChecks.Add((name, box));
                productPanel.Children.Add(box);
            }

            if (all.Count == 0)
            {
                productPanel.Children.Add(Muted(new TextBlock { Text = Loc.T("Dlg_TheProductListIsEmptyAdd"), Margin = new Thickness(0, 4, 0, 0) }));
            }
        }

        IEnumerable<string> ProductNames() =>
            project.Products.Select(p => p.Name).Concat(found.TryGetValue("product", out var values) ? values.OrderBy(v => v, StringComparer.Ordinal) : Enumerable.Empty<string>());

        BuildProductChecks(ProductNames(), name => !excludedNow.Contains(name));
        panel.Children.Add(productPanel);

        var editProducts = new Button { Content = Loc.T("Menu_ProductList"), Padding = new Thickness(12, 3), Margin = new Thickness(0, 6, 0, 0) };
        editProducts.Click += async (_, _) =>
        {
            var edited = await EditProductsAsync(project);
            if (edited is null)
            {
                return;
            }

            project.SetProducts(edited.Products);
            renamed.AddRange(edited.Renames);
            var states = productChecks.ToDictionary(c => c.Name, c => c.Box.IsChecked == true, StringComparer.Ordinal);
            BuildProductChecks(ProductNames(), name => !states.TryGetValue(name, out var was) || was); // новые продукты — отмечены
        };
        panel.Children.Add(editProducts);

        // ---- остальные условные атрибуты: отметка исключает значение
        panel.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 14, 0, 0) });
        panel.Children.Add(Wrapped(Loc.T("Dlg_OtherConditionalAttributesTickTheValues")));
        var others = ConditionChecks(panel, project, (attribute, value) =>
            current is not null && current.Exclude.TryGetValue(attribute, out var excluded) && excluded.Contains(value), skipAttribute: "product");

        var drafts = new CheckBox
        {
            Content = Loc.T("Dlg_IncludeDraftCommentsDraftComment"),
            Margin = new Thickness(0, 14, 0, 0),
            IsChecked = current?.ShowDraftComments ?? false
        };
        panel.Children.Add(drafts);

        ConditionsResult? result = null;
        var window = Shell(Loc.T("Dlg_BuildConditions"), new ScrollViewer { Content = panel }, 500, 640);
        panel.Children.Add(Buttons(window, () =>
        {
            var exclude = CheckedExclusions(others);
            var notIncluded = productChecks.Where(c => c.Box.IsChecked != true).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
            if (notIncluded.Count > 0)
            {
                exclude["product"] = notIncluded;
            }

            result = new ConditionsResult(exclude, drafts.IsChecked == true, renamed.ToList());
        }));
        return await ShowAsync(window) ? result : null;
    }
}
