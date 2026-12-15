using DitaStudio.Core.Model;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

// Г9: список продуктов проекта, импорт/экспорт, условная сборка по выбранным продуктам.
internal static partial class CoreChecks
{
    internal static void ProductListTests()
    {
        Section("Список продуктов проекта");
        var keepFolderSetting = ProductListFolder.SettingsPath;
        ProductListFolder.SettingsPath = Path.Combine(Path.GetTempPath(), "DitaStudioTests", "products-folder-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            ProductListBody();
            ProductListFolderBody();
        }
        finally
        {
            if (File.Exists(ProductListFolder.SettingsPath))
            {
                File.Delete(ProductListFolder.SettingsPath);
            }

            ProductListFolder.SettingsPath = keepFolderSetting;
        }
    }

    // Папка списка продуктов — настройка редактора: список общий для всех проектов, путь переживает смену проекта.
    private static void ProductListFolderBody()
    {
        var shared = Path.Combine(Path.GetTempPath(), "DitaStudioTests", "shared-" + Guid.NewGuid().ToString("N"));
        var first = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        var second = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        try
        {
            Check(ProductListFolder.Load() is null, "папка списка по умолчанию не задана — список хранится в проекте");
            var a = new DitaProject(first);
            a.SetProducts(new[] { new ProductInfo("Местный") });
            Check(File.Exists(Path.Combine(first, ".ditastudio-products")), "без папки — список в .ditastudio-products проекта");

            ProductListFolder.Save(shared);
            Check(ProductListFolder.Load() == Path.GetFullPath(shared), "путь к папке списка запоминается");
            var reopened = new DitaProject(first);
            Check(reopened.Products.Select(p => p.Name).SequenceEqual(new[] { "Местный" }),
                "в новой папке списка ещё нет — берётся список проекта");
            reopened.SetProducts(new[] { new ProductInfo("Общий", "для всех") });
            var sharedFile = Path.Combine(shared, ProductListFolder.FileName);
            Check(File.Exists(sharedFile) && reopened.Settings.ProductsPath == sharedFile, "список сохраняется в выбранную папку");

            var b = new DitaProject(second);
            Check(b.Products.Select(p => p.Name).SequenceEqual(new[] { "Общий" }) && b.Products[0].Description == "для всех",
                "другой проект видит тот же список — путь к папке переносится из проекта в проект");
            b.SetProducts(Array.Empty<ProductInfo>());
            Check(File.Exists(sharedFile) && ProductList.Read(sharedFile).Count == 0, "пустой общий список пишется, файл в общей папке не удаляется");

            ProductListFolder.Save(null);
            Check(ProductListFolder.Load() is null, "сброс папки — список снова в проекте");
            b.Settings.ReloadProducts();
            Check(b.Products.Count == 0, "после сброса — список проекта (пустой)");
        }
        finally
        {
            ProductListFolder.Save(null);
            foreach (var dir in new[] { shared, first, second })
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
        }
    }

    private static void ProductListBody()
    {

        Check(ProductList.NormalizeName("  Мой  продукт ") == "Мой_продукт" && ProductList.NormalizeName("   ") == string.Empty && ProductList.NormalizeName(null) == string.Empty,
            "имя продукта — одно слово: пробелы заменяются на «_»");
        var cleaned = ProductList.Clean(new[] { new ProductInfo("Альфа", " первый "), new ProductInfo("альфа"), new ProductInfo(" "), new ProductInfo("Бета гамма") });
        Check(cleaned.Select(p => p.Name).SequenceEqual(new[] { "Альфа", "Бета_гамма" }) && cleaned[0].Description == "первый",
            "очистка: без пустых и повторов (без учёта регистра), описание обрезается");

        var json = ProductList.ToJson(cleaned);
        Check(ProductList.Parse(json).Select(p => (p.Name, p.Description)).SequenceEqual(cleaned.Select(p => (p.Name, p.Description))) && json.Contains("Альфа"), "JSON: список читается обратно без потерь");
        var text = ProductList.Parse("Альфа; основной\nБета\n\nАльфа\n");
        Check(text.Select(p => p.Name).SequenceEqual(new[] { "Альфа", "Бета" }) && text[0].Description == "основной", "простой текст: по продукту в строке, описание после «;»");
        Check(ProductList.Parse(string.Empty).Count == 0 && ProductList.Merge(new[] { new ProductInfo("А") }, new[] { new ProductInfo("Б"), new ProductInfo("а") }).Select(p => p.Name).SequenceEqual(new[] { "А", "Б" }),
            "пустой файл — пустой список; объединение добавляет только недостающее");

        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = """
                <topic id="t"><title>T</title><body>
                <p>ОБЩИЙ</p><p product="Альфа">ТОЛЬКО_АЛЬФА</p><p product="Бета">ТОЛЬКО_БЕТА</p><p product="Альфа Бета">ОБА</p><p product="Гамма">ТОЛЬКО_ГАММА</p>
                </body></topic>
                """,
            ["m.ditamap"] = "<map><title>M</title><topicref href=\"t.dita\"/></map>"
        }, (root, project) =>
        {
            project.SetProducts(new[] { new ProductInfo("Альфа", "основной"), new ProductInfo("Бета") });
            Check(File.Exists(Path.Combine(root, ".ditastudio-products")) && project.Products.Count == 2, "список сохраняется в .ditastudio-products");
            var reopened = new DitaProject(root);
            Check(reopened.Products.Select(p => p.Name).SequenceEqual(new[] { "Альфа", "Бета" }) && reopened.Products[0].Description == "основной", "список переживает переоткрытие проекта");

            // Экспорт и импорт в другой проект.
            var exported = Path.Combine(root, "export.ditastudio-products");
            ProductList.Write(exported, project.Products);
            var other = Path.Combine(Path.GetTempPath(), "DitaStudioTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(other);
            try
            {
                var second = new DitaProject(other);
                second.SetProducts(ProductList.Merge(second.Products, ProductList.Read(exported)));
                Check(second.Products.Select(p => p.Name).SequenceEqual(new[] { "Альфа", "Бета" }), "импорт списка в другой проект");
            }
            finally
            {
                Directory.Delete(other, true);
            }

            // Условная сборка: отмечены Альфа и Бета — входят общий, оба, «Альфа Бета»; Гамма не отмечена — исключена.
            string Html(params string[] excludeProducts)
            {
                var options = new PublishOptions { OutputDirectory = Path.Combine(root, "out" + Guid.NewGuid().ToString("N")[..6]), SingleFile = true };
                if (excludeProducts.Length > 0)
                {
                    options.ExcludeConditions["product"] = new HashSet<string>(excludeProducts);
                }

                return File.ReadAllText(new HtmlPublisher(project).Publish(Path.Combine(root, "m.ditamap"), options).EntryFile);
            }

            var all = Html();
            Check(new[] { "ОБЩИЙ", "ТОЛЬКО_АЛЬФА", "ТОЛЬКО_БЕТА", "ОБА", "ТОЛЬКО_ГАММА" }.All(all.Contains), "без исключений входит всё");
            var alpha = Html("Бета", "Гамма");
            Check(alpha.Contains("ОБЩИЙ") && alpha.Contains("ТОЛЬКО_АЛЬФА") && alpha.Contains("ОБА") && !alpha.Contains("ТОЛЬКО_БЕТА") && !alpha.Contains("ТОЛЬКО_ГАММА"),
                "выбран только «Альфа»: общий, «Альфа» и элемент с несколькими продуктами (есть Альфа) входят, «Бета» и «Гамма» нет");
            var none = Html("Альфа", "Бета", "Гамма");
            Check(none.Contains("ОБЩИЙ") && !none.Contains("ОБА") && !none.Contains("ТОЛЬКО_АЛЬФА"), "ничего не выбрано: входят только элементы без product");
        });

        // DOCX: после фильтрации по продукту пустых абзацев, пунктов списка и примечаний не остаётся.
        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = """
                <topic id="t"><title>T</title><body>
                <p>ОБЩИЙ</p>
                <p product="Бета">АБЗАЦ_БЕТА</p>
                <p><ph product="Бета">ТОЛЬКО_PH_БЕТА</ph></p>
                <ul><li><ph product="Бета">ПУНКТ_PH_БЕТА</ph></li><li><p product="Бета">ПУНКТ_P_БЕТА</p></li><li>ПУНКТ_ОБЩИЙ</li></ul>
                <note><p product="Бета">ПРИМЕЧАНИЕ_БЕТА</p></note>
                <p>НАЧАЛО <ph product="Бета">ВНУТРИ</ph> КОНЕЦ</p>
                </body></topic>
                """,
            ["m.ditamap"] = "<map><title>M</title><topicref href=\"t.dita\"/></map>"
        }, (root, project) =>
        {
            project.SetDocxLayout(new DocxLayout { TitlePage = false, TableOfContents = false });
            var options = new PublishOptions { Language = "ru" };
            options.ExcludeConditions["product"] = new HashSet<string> { "Бета" };
            var docx = Path.Combine(root, "filtered.docx");
            new DocxPublisher(project).Publish(Path.Combine(root, "m.ditamap"), options, docx);
            CheckValidDocx(docx, "DOCX с фильтрацией по продукту");
            using var package = WordprocessingDocument.Open(docx, false);
            var body = package.MainDocumentPart!.Document.Body!;
            var paragraphs = body.Descendants<W.Paragraph>().ToList();
            var texts = paragraphs.Select(p => p.InnerText).ToList();
            Check(texts.Contains("ОБЩИЙ") && texts.Contains("ПУНКТ_ОБЩИЙ") && texts.Any(t => t.Contains("НАЧАЛО") && t.Contains("КОНЕЦ")),
                "DOCX: включённые по продукту абзацы и пункты на месте");
            Check(!texts.Any(t => t.Contains("БЕТА") || t.Contains("ВНУТРИ")), "DOCX: исключённые по продукту строки не попадают в файл");
            Check(!paragraphs.Any(p => p.ParagraphProperties?.ParagraphStyleId?.Val == "BodyText" && p.InnerText.Length == 0),
                "DOCX: нет пустого абзаца BodyText — продукт на словах всего абзаца не оставляет строки");
            Check(!paragraphs.Any(p => p.ParagraphProperties?.ParagraphStyleId?.Val == "ListItem" && p.InnerText.Length == 0),
                "DOCX: нет пустого пункта списка после фильтрации по продукту");
            Check(!texts.Any(t => t.StartsWith("Примечание", StringComparison.Ordinal)),
                "DOCX: примечание, целиком исключённое по продукту, не остаётся пустой строкой");
        });

        // Переименование продукта обновляет все места, где он использован: атрибуты product, условия сборки и связанный .ditaval.
        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = "<topic id=\"t\"><title>T</title><body>" +
                         "<p product=\"Старый\">СТАРЫЙ_ПРОДУКТ</p><p product=\"Старый Другой\">ОБА</p><p product=\"Другой\">ДРУГОЙ</p></body></topic>",
            ["m.ditamap"] = "<map><title>M</title><topicref href=\"t.dita\" product=\"Старый\"/></map>",
            ["cond.ditaval"] = "<val><prop action=\"exclude\" att=\"product\" val=\"Старый\"/><prop action=\"exclude\" att=\"product\" val=\"Другой\"/></val>"
        }, (root, project) =>
        {
            project.SetProducts(new[] { new ProductInfo("Старый", "описание"), new ProductInfo("Другой") });
            project.SetConditions(new Dictionary<string, HashSet<string>> { ["product"] = new HashSet<string> { "Старый", "Другой" } }, false);
            project.SetDitavalPath("cond.ditaval");

            var result = RefactorService.RenameProduct(project, "Старый", "Новый");
            Check(result.UpdatedReferences == 3, "переименование продукта: обновлены три атрибута product (" + result.UpdatedReferences + ")");
            var topic = project.GetDocument(Path.Combine(root, "t.dita"));
            var nodes = topic.Root.DescendantsAndSelf().Where(n => n.GetAttribute("product") is not null).ToList();
            Check(nodes[0].GetAttribute("product") == "Новый", "атрибут product на абзаце переименован");
            Check(nodes[1].GetAttribute("product") == "Новый Другой", "в списке из нескольких продуктов заменён только старый");
            Check(nodes[2].GetAttribute("product") == "Другой" && nodes.Count == 3, "чужой продукт не тронут");
            var mapDoc = project.GetDocument(Path.Combine(root, "m.ditamap"));
            Check(mapDoc.Root.DescendantsAndSelf().First(n => n.Name == "topicref").GetAttribute("product") == "Новый",
                "строка карты с product тоже переименована");
            Check(project.ExcludedConditionValues["product"].Contains("Новый") && !project.ExcludedConditionValues["product"].Contains("Старый"),
                "условия сборки: исключённый продукт переименован");
            var ditaval = DitavalReader.Read(Path.Combine(root, "cond.ditaval"));
            Check(ditaval.Exclude.TryGetValue("product", out var ditavalProducts) && ditavalProducts.Contains("Новый") && !ditavalProducts.Contains("Старый"),
                "связанный .ditaval: значение product переименовано");

            var again = RefactorService.RenameProduct(project, "НетТакого", "Новое");
            Check(again.UpdatedReferences == 0 && again.ChangedDocuments.Count == 0, "переименование отсутствующего продукта ничего не меняет");
        });
    }
}
