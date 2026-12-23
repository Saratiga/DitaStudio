using System.Text.RegularExpressions;
using DitaStudio.Core.Project;
using DitaStudio.Core.Publishing;
using DitaStudio.Docx;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace DitaStudio.Tests;

// Публикация таблиц после пометки продуктом строк и ячеек: настоящие HTML- и DOCX-генераторы,
// а не только PublishFilter.IsIncluded, должны исключать чужие строки и ячейки.
internal static partial class CoreChecks
{
    internal static void TableProductPublicationTests()
    {
        Section("Публикация таблиц: product на строках и ячейках");

        const string cals =
            "<table id=\"t\"><title>Таблица</title><tgroup cols=\"3\">" +
            "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/>" +
            "<thead>" +
            "<row><entry>HEAD_1</entry><entry>HEAD_2</entry><entry>HEAD_3</entry></row>" +
            "<row product=\"Бета\"><entry>HEAD_BETA_1</entry><entry>HEAD_BETA_2</entry><entry>HEAD_BETA_3</entry></row>" +
            "<row product=\"Альфа\"><entry>HEAD_ALPHA_1</entry><entry>HEAD_ALPHA_2</entry><entry>HEAD_ALPHA_3</entry></row>" +
            "</thead><tbody>" +
            "<row product=\"Бета\"><entry>ROW_BETA_1</entry><entry>ROW_BETA_2</entry><entry>ROW_BETA_3</entry></row>" +
            "<row><entry>KEEP_1</entry><entry product=\"Бета\" outputclass=\"hidden-cell-class\">CELL_BETA</entry><entry>KEEP_3</entry></row>" +
            "<row product=\"Альфа\"><entry>ROW_ALPHA_1</entry><entry>ROW_ALPHA_2</entry><entry>ROW_ALPHA_3</entry></row>" +
            "<row><entry>COMMON_1</entry><entry>COMMON_2</entry><entry>COMMON_3</entry></row>" +
            "</tbody></tgroup></table>";

        const string simple =
            "<simpletable id=\"s\">" +
            "<sthead><stentry product=\"Бета\">SHEAD_BETA</stentry><stentry>SHEAD_COMMON</stentry></sthead>" +
            "<strow product=\"Бета\"><stentry>SROW_BETA_A</stentry><stentry>SROW_BETA_B</stentry></strow>" +
            "<strow><stentry>SROW_COMMON_A</stentry><stentry product=\"Бета\">SCELL_BETA</stentry></strow>" +
            "<strow product=\"Альфа\"><stentry>SROW_ALPHA_A</stentry><stentry>SROW_ALPHA_B</stentry></strow>" +
            "</simpletable>";

        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = "<topic id=\"t\"><title>Тема</title><body>" + cals + simple + "</body></topic>",
            ["m.ditamap"] = "<map><title>М</title><topicref href=\"t.dita\"/></map>"
        }, (root, project) =>
        {
            project.SetDocxLayout(new DocxLayout { TitlePage = false, TableOfContents = false });

            PublishOptions Only(string product)
            {
                var options = new PublishOptions
                {
                    OutputDirectory = Path.Combine(root, "out-" + Guid.NewGuid().ToString("N")[..8]),
                    SingleFile = true
                };
                options.ExcludeUnlistedConditions.Add("product");
                options.IncludeConditions["product"] = new HashSet<string> { product };
                return options;
            }

            string Html(string product) =>
                File.ReadAllText(new HtmlPublisher(project).Publish(Path.Combine(root, "m.ditamap"), Only(product)).EntryFile);

            string Docx(string product)
            {
                var file = Path.Combine(root, "filtered-" + product + ".docx");
                new DocxPublisher(project).Publish(Path.Combine(root, "m.ditamap"), Only(product), file);
                return file;
            }

            // ------------------------------------------------ HTML
            var alphaHtml = Html("Альфа");
            var betaHtml = Html("Бета");

            Check(alphaHtml.Contains("ROW_ALPHA_1") && alphaHtml.Contains("ROW_ALPHA_2") && alphaHtml.Contains("ROW_ALPHA_3") &&
                  alphaHtml.Contains("HEAD_ALPHA_1") && alphaHtml.Contains("KEEP_1") && alphaHtml.Contains("KEEP_3") &&
                  alphaHtml.Contains("COMMON_1") && alphaHtml.Contains("COMMON_2") && alphaHtml.Contains("COMMON_3"),
                "HTML CALS: для Альфы видны её строка и ячейки, строка шапки Альфы, общие строки и соседние ячейки");
            Check(!alphaHtml.Contains("ROW_BETA_1") && !alphaHtml.Contains("ROW_BETA_2") && !alphaHtml.Contains("ROW_BETA_3") &&
                  !alphaHtml.Contains("HEAD_BETA_1") && !alphaHtml.Contains("CELL_BETA") && !alphaHtml.Contains("hidden-cell-class"),
                "HTML CALS: для Альфы строка Беты, её ячейки и шапки отсутствуют, атрибуты скрытой ячейки не утекают");
            Check(!betaHtml.Contains("ROW_ALPHA_1") && !betaHtml.Contains("HEAD_ALPHA_1") && !betaHtml.Contains("SROW_ALPHA_A") &&
                  betaHtml.Contains("ROW_BETA_1") && betaHtml.Contains("HEAD_BETA_1") && betaHtml.Contains("CELL_BETA") &&
                  betaHtml.Contains("hidden-cell-class") && betaHtml.Contains("COMMON_1"),
                "HTML CALS: для Беты её строка и ячейка видны, строка и шапка Альфы исключены");

            Check(Regex.IsMatch(alphaHtml, "<td>KEEP_1</td>\\s*<td></td>\\s*<td>KEEP_3</td>"),
                "HTML CALS: скрытая ячейка оставляет пустую ячейку-заполнитель, соседние ячейки остаются на своих местах");
            var alphaCals = Regex.Match(alphaHtml, "<table[^>]*>.*?</table>", RegexOptions.Singleline).Value;
            Check(Regex.Matches(alphaCals, "<td[ >]").Count == 9 && Regex.Matches(alphaCals, "<th[ >]").Count == 6,
                "HTML CALS: число ячеек строк не изменилось после фильтрации — 9 td и 6 th для Альфы");
            Check(Regex.Matches(alphaHtml, "<td[ >]").Count == 13 && Regex.Matches(alphaHtml, "<th[ >]").Count == 8,
                "HTML simpletable: скрытые строки и ячейки-заполнители сохраняют число колонок (13 td и 8 th во всех таблицах)");

            Check(alphaHtml.Contains("SROW_COMMON_A") && alphaHtml.Contains("SROW_ALPHA_A") && alphaHtml.Contains("SHEAD_COMMON") &&
                  !alphaHtml.Contains("SROW_BETA_A") && !alphaHtml.Contains("SCELL_BETA") && !alphaHtml.Contains("SHEAD_BETA"),
                "HTML simpletable: для Альфы видны её строка и общие ячейки, строка и шапка Беты исключены");
            Check(betaHtml.Contains("SROW_BETA_A") && betaHtml.Contains("SROW_BETA_B") && betaHtml.Contains("SCELL_BETA") &&
                  betaHtml.Contains("SHEAD_BETA") && betaHtml.Contains("SROW_COMMON_A") && !betaHtml.Contains("SROW_ALPHA_A"),
                "HTML simpletable: для Беты её строки и ячейки видны, строка Альфы исключена");

            // ------------------------------------------------ DOCX
            var alphaDocx = Docx("Альфа");
            var betaDocx = Docx("Бета");
            CheckValidDocx(alphaDocx, "CALS/simpletable с product на строках и ячейках (Альфа)");
            CheckValidDocx(betaDocx, "CALS/simpletable с product на строках и ячейках (Бета)");

            void CheckDocx(string file, string product, string[] present, string[] absent, string where)
            {
                using var package = WordprocessingDocument.Open(file, false);
                var body = package.MainDocumentPart!.Document.Body!;
                var text = string.Join(" ", body.Descendants<W.Text>().Select(t => t.Text));
                Check(present.All(text.Contains) && absent.All(value => !text.Contains(value)),
                    $"DOCX {where}: " + (present.All(text.Contains) ? "видимый текст на месте" : "нет ожидаемого текста") + ", " +
                    (absent.All(value => !text.Contains(value)) ? "исключённого текста нет" : "исключённый текст остался"));

                var tables = body.Descendants<W.Table>().ToList();
                var calsTable = tables.FirstOrDefault(t => t.InnerText.Contains("KEEP_1"));
                var simpleTable = tables.FirstOrDefault(t => t.InnerText.Contains("SHEAD_COMMON"));
                Check(calsTable is not null, $"DOCX {where}: CALS-таблица с общими ячейками присутствует");
                Check(simpleTable is not null, $"DOCX {where}: simpletable с общей шапкой присутствует");
                if (calsTable is null || simpleTable is null)
                {
                    return;
                }

                var calsRows = calsTable.Elements<W.TableRow>().ToList();
                Check(calsRows.Count == 5, $"DOCX {where}: в CALS осталось 5 строк (общие и выбранного продукта), а не {calsRows.Count}");
                var keepRow = calsRows.FirstOrDefault(r => r.InnerText.Contains("KEEP_1"));
                var keepCells = keepRow?.Elements<W.TableCell>().Select(c => c.InnerText.Trim()).ToList();
                Check(keepCells is not null && keepCells.Count == 3 &&
                      (product == "Альфа"
                          ? keepCells[0] == "KEEP_1" && keepCells[1] == string.Empty && keepCells[2] == "KEEP_3"
                          : keepCells[0] == "KEEP_1" && keepCells[1] == "CELL_BETA" && keepCells[2] == "KEEP_3"),
                    $"DOCX {where}: частично отфильтрованная строка сохраняет три ячейки, скрытая — пустая " +
                    (keepCells is null ? "нет строки KEEP_1" : string.Join("|", keepCells)));

                var simpleRows = simpleTable.Elements<W.TableRow>().ToList();
                Check(simpleRows.Count == 3, $"DOCX {where}: в simpletable осталось 3 строки (шапка и две видимые), а не {simpleRows.Count}");
                var simpleHead = simpleRows.First().Elements<W.TableCell>().Select(c => c.InnerText.Trim()).ToList();
                Check(simpleHead.Count == 2 && simpleHead[1] == "SHEAD_COMMON" &&
                      (product == "Альфа" ? simpleHead[0] == string.Empty : simpleHead[0] == "SHEAD_BETA"),
                    $"DOCX {where}: шапка simpletable сохраняет две ячейки, скрытая ячейка шапки пуста: {string.Join("|", simpleHead)}");
            }

            CheckDocx(alphaDocx, "Альфа",
                new[] { "ROW_ALPHA_1", "HEAD_ALPHA_1", "KEEP_1", "KEEP_3", "COMMON_1", "SROW_COMMON_A", "SROW_ALPHA_A", "SHEAD_COMMON" },
                new[] { "ROW_BETA_1", "HEAD_BETA_1", "CELL_BETA", "hidden-cell-class", "SROW_BETA_A", "SCELL_BETA", "SHEAD_BETA" },
                "Альфа");
            CheckDocx(betaDocx, "Бета",
                new[] { "ROW_BETA_1", "HEAD_BETA_1", "CELL_BETA", "KEEP_1", "KEEP_3", "COMMON_1", "SROW_BETA_A", "SROW_BETA_B", "SCELL_BETA", "SHEAD_BETA", "SROW_COMMON_A" },
                new[] { "ROW_ALPHA_1", "HEAD_ALPHA_1", "SROW_ALPHA_A" },
                "Бета");
        });

        // Объединения: отфильтрованная ячейка остаётся пустой ячейкой той же геометрии (colspan/rowspan),
        // а исключённая строка не участвует в раскладке — так же, как её нет в HTML-таблице.
        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = "<topic id=\"t\"><title>Тема</title><body><table><tgroup cols=\"3\">" +
                "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
                "<row><entry namest=\"c1\" nameend=\"c2\" morerows=\"1\" product=\"Бета\" outputclass=\"hidden-span\">SPAN_BETA</entry><entry>KEEP_R1</entry></row>" +
                "<row><entry>KEEP_R2</entry></row>" +
                "<row product=\"Бета\"><entry morerows=\"1\">ROW_BETA_SPAN</entry><entry>ROW_BETA_2</entry><entry>ROW_BETA_3</entry></row>" +
                "<row><entry>AFTER_ROW_1</entry><entry>AFTER_ROW_2</entry></row>" +
                "<row><entry>PLAIN_A</entry><entry>PLAIN_B</entry><entry>PLAIN_C</entry></row>" +
                "</tbody></tgroup></table></body></topic>",
            ["m.ditamap"] = "<map><title>М</title><topicref href=\"t.dita\"/></map>"
        }, (root, project) =>
        {
            PublishOptions Options(string product)
            {
                var options = new PublishOptions
                {
                    OutputDirectory = Path.Combine(root, "out-" + Guid.NewGuid().ToString("N")[..8]),
                    SingleFile = true
                };
                options.ExcludeUnlistedConditions.Add("product");
                options.IncludeConditions["product"] = new HashSet<string> { product };
                return options;
            }

            var alpha = File.ReadAllText(new HtmlPublisher(project).Publish(Path.Combine(root, "m.ditamap"), Options("Альфа")).EntryFile);
            var beta = File.ReadAllText(new HtmlPublisher(project).Publish(Path.Combine(root, "m.ditamap"), Options("Бета")).EntryFile);

            Check(Regex.IsMatch(alpha, "<td colspan=\"2\" rowspan=\"2\"></td>\\s*<td>KEEP_R1</td>"),
                "HTML: отфильтрованная ячейка с colspan/rowspan остаётся пустой ячейкой той же геометрии");
            Check(alpha.Contains("KEEP_R2") && !alpha.Contains("SPAN_BETA") && !alpha.Contains("hidden-span") &&
                  !alpha.Contains("ROW_BETA_SPAN") && alpha.Contains("AFTER_ROW_1") && alpha.Contains("AFTER_ROW_2"),
                "HTML: скрытая ячейка-объединение не утекает атрибутами и текстом, исключённая строка с morerows пропущена целиком");
            Check(Regex.Matches(alpha, "<td[ >]").Count == 8 && Regex.Matches(beta, "<td[ >]").Count == 11,
                "HTML: у Альфы 8 td, у Беты 11 — пропущенная строка не добавляет лишних ячеек");
            Check(beta.Contains("SPAN_BETA") && beta.Contains("hidden-span") && Regex.IsMatch(beta, "<td[^>]*colspan=\"2\"[^>]*rowspan=\"2\""),
                "HTML: видимая ячейка с объединением сохраняет colspan/rowspan и class");

            var alphaDocx = Path.Combine(root, "spans-alpha.docx");
            new DocxPublisher(project).Publish(Path.Combine(root, "m.ditamap"), Options("Альфа"), alphaDocx);
            var betaDocx = Path.Combine(root, "spans-beta.docx");
            new DocxPublisher(project).Publish(Path.Combine(root, "m.ditamap"), Options("Бета"), betaDocx);
            CheckValidDocx(alphaDocx, "CALS с объединениями и product (Альфа)");
            CheckValidDocx(betaDocx, "CALS с объединениями и product (Бета)");

            using (var package = WordprocessingDocument.Open(alphaDocx, false))
            {
                var table = package.MainDocumentPart!.Document.Body!.Elements<W.Table>().Single();
                var rows = table.Elements<W.TableRow>().ToList();
                var firstCell = rows[0].Elements<W.TableCell>().First();
                Check(rows.Count == 4 &&
                      firstCell.TableCellProperties?.GridSpan?.Val?.Value == 2 &&
                      firstCell.TableCellProperties?.VerticalMerge?.Val?.Value == W.MergedCellValues.Restart &&
                      firstCell.InnerText.Trim().Length == 0,
                    "DOCX: отфильтрованная ячейка с объединением — пустая ячейка с gridSpan=2 и vMerge restart");
                var continuation = rows[1].Elements<W.TableCell>().ToList();
                Check(continuation.Count == 2 && continuation[0].InnerText.Trim().Length == 0 &&
                      continuation[0].TableCellProperties?.GridSpan?.Val?.Value == 2 &&
                      continuation[0].TableCellProperties?.VerticalMerge?.Val?.Value == W.MergedCellValues.Continue &&
                      continuation[1].InnerText.Contains("KEEP_R2"),
                    "DOCX: продолжение rowspan осталось на месте в следующей видимой строке");
                Check(rows[2].Elements<W.TableCell>().Select(c => c.InnerText.Trim()).SequenceEqual(new[] { "AFTER_ROW_1", "AFTER_ROW_2" }),
                    "DOCX: исключённая строка с morerows не резервирует колонки в следующей строке");
            }

            using (var package = WordprocessingDocument.Open(betaDocx, false))
            {
                var table = package.MainDocumentPart!.Document.Body!.Elements<W.Table>().Single();
                var rows = table.Elements<W.TableRow>().ToList();
                Check(rows.Count == 5, "DOCX: для Беты строки с объединениями не пропущены (" + rows.Count + ")");
                var continuation = rows[3].Elements<W.TableCell>().ToList();
                Check(continuation.Count == 3 && continuation[0].InnerText.Trim().Length == 0 &&
                      continuation[0].TableCellProperties?.VerticalMerge?.Val?.Value == W.MergedCellValues.Continue &&
                      continuation[1].InnerText.Contains("AFTER_ROW_1") && continuation[2].InnerText.Contains("AFTER_ROW_2"),
                    "DOCX: видимая строка с morerows продолжена пустой ячейкой vMerge continue и не сдвигает соседей");
            }
        });
    }
}
