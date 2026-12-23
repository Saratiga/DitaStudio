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

        // Объединения: фильтрация должна сохранять геометрию исходной сетки в обе стороны.
        //  * у исключённой строки были свои morerows — следующие строки не содержат entry для этих
        //    колонок; на месте исключённой ячейки остаётся пустая ячейка без атрибутов, без объединения;
        //  * включённая строка с morerows пересекает исключённую строку-продолжение — её rowspan/vMerge
        //    обрывается перед исключённой строкой, а более поздние видимые строки получают пустые
        //    ячейки-заполнители на исходных колонках, но не продолжают объединение.
        WithProject(new Dictionary<string, string>
        {
            ["t.dita"] = "<topic id=\"t\"><title>Тема</title><body><table><tgroup cols=\"3\">" +
                "<colspec colname=\"c1\"/><colspec colname=\"c2\"/><colspec colname=\"c3\"/><tbody>" +
                "<row><entry namest=\"c1\" nameend=\"c2\" morerows=\"1\" product=\"Бета\" outputclass=\"hidden-span\">SPAN_BETA</entry><entry>KEEP_R1</entry></row>" +
                "<row><entry>KEEP_R2</entry></row>" +
                "<row product=\"Бета\"><entry morerows=\"1\">ROW_BETA_SPAN</entry><entry>ROW_BETA_2</entry><entry>ROW_BETA_3</entry></row>" +
                "<row><entry>AFTER_ROW_1</entry><entry>AFTER_ROW_2</entry></row>" +
                "<row><entry>PLAIN_A</entry><entry>PLAIN_B</entry><entry>PLAIN_C</entry></row>" +
                "<row><entry morerows=\"2\">VISIBLE_SPAN</entry><entry>V_S1</entry><entry>V_S2</entry></row>" +
                "<row product=\"Бета\"><entry>HIDDEN_2</entry><entry>HIDDEN_3</entry></row>" +
                "<row><entry>TAIL_2</entry><entry>TAIL_3</entry></row>" +
                "<row><entry>END_A</entry><entry>END_B</entry><entry>END_C</entry></row>" +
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
            var alphaRows = HtmlTableRows(alpha);
            var betaRows = HtmlTableRows(beta);

            Check(Regex.IsMatch(alpha, "<td colspan=\"2\" rowspan=\"2\"></td>\\s*<td>KEEP_R1</td>"),
                "HTML: отфильтрованная ячейка с colspan/rowspan остаётся пустой ячейкой той же геометрии");
            Check(alpha.Contains("KEEP_R2") && !alpha.Contains("SPAN_BETA") && !alpha.Contains("hidden-span") &&
                  !alpha.Contains("ROW_BETA_SPAN") && alpha.Contains("AFTER_ROW_1") && alpha.Contains("AFTER_ROW_2"),
                "HTML: скрытая ячейка-объединение не утекает атрибутами и текстом, исключённая строка с morerows пропущена целиком");
            Check(alphaRows.Count == 7 && betaRows.Count == 9,
                $"HTML: у Альфы 7 видимых строк, у Беты 9 (без двух product-фильтрованных строк), а не {alphaRows.Count}/{betaRows.Count}");
            Check(Regex.Matches(alpha, "<td[ >]").Count == 18 && Regex.Matches(beta, "<td[ >]").Count == 21,
                $"HTML: у Альфы 18 td, у Беты 21 (не только прежние 8/11 — placeholder-ячейки span-геометрии учтены), а не {Regex.Matches(alpha, "<td[ >]").Count}/{Regex.Matches(beta, "<td[ >]").Count}");
            Check(beta.Contains("SPAN_BETA") && beta.Contains("hidden-span") && Regex.IsMatch(beta, "<td[^>]*colspan=\"2\"[^>]*rowspan=\"2\""),
                "HTML: видимая ячейка с объединением сохраняет colspan/rowspan и class");

            // 1) Исключённая строка-источник morerows: её колонки остаются занятыми плейсхолдером
            //    (без vMerge/rowspan), а authored-ячейки остаются на СВОИХ колонках 2–3.
            var alphaAfter = RowWith(alphaRows, "AFTER_ROW_1");
            Check(Column(alphaAfter, 0) == string.Empty && Column(alphaAfter, 1) == "AFTER_ROW_1" && Column(alphaAfter, 2) == "AFTER_ROW_2",
                "HTML: после исключённой строки с morerows=1 AFTER_ROW_1/AFTER_ROW_2 остаются в колонках 2–3, колонка 1 — пустой плейсхолдер (" +
                string.Join("|", new[] { Column(alphaAfter, 0), Column(alphaAfter, 1), Column(alphaAfter, 2) }) + ")");
            var betaAfter = RowWith(betaRows, "AFTER_ROW_1");
            Check(!betaAfter.Columns.ContainsKey(0) && Column(betaAfter, 1) == "AFTER_ROW_1" && Column(betaAfter, 2) == "AFTER_ROW_2",
                "HTML: видимая строка ROW_BETA_SPAN с rowspan накрывает колонку 1 следующей строки, а authored-ячейки стоят в колонках 2–3");

            // 2) Включённая строка VISIBLE_SPAN (morerows=2) пересекает исключённую строку HIDDEN — её
            //    rowspan не должен перескакивать через исключённую строку и проглатывать TAIL-строку.
            var alphaVisible = RowWith(alphaRows, "VISIBLE_SPAN");
            var alphaVisibleCell = alphaVisible.Cells.Single(c => c.Text == "VISIBLE_SPAN");
            var alphaTail = RowWith(alphaRows, "TAIL_2");
            Check(alphaVisibleCell.RowSpan == 1 &&
                  Column(alphaVisible, 0) == "VISIBLE_SPAN" && Column(alphaVisible, 1) == "V_S1" && Column(alphaVisible, 2) == "V_S2" &&
                  Column(alphaTail, 0) == string.Empty && Column(alphaTail, 1) == "TAIL_2" && Column(alphaTail, 2) == "TAIL_3" &&
                  alphaTail.Cells.Single(c => c.Text == string.Empty).RowSpan == 1,
                "HTML: VISIBLE_SPAN перед исключённой строкой теряет rowspan (1), а TAIL_2/TAIL_3 остаются в колонках 2–3 с пустым плейсхолдером колонки 1");
            var betaVisible = RowWith(betaRows, "VISIBLE_SPAN");
            var betaTail = RowWith(betaRows, "TAIL_2");
            Check(betaVisible.Cells.Single(c => c.Text == "VISIBLE_SPAN").RowSpan == 3 &&
                  !betaTail.Columns.ContainsKey(0) &&
                  Column(betaTail, 1) == "TAIL_2" && Column(betaTail, 2) == "TAIL_3",
                "HTML: без фильтрации VISIBLE_SPAN сохраняет rowspan=3 и накрывает колонку 1 TAIL-строки");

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
                Check(rows.Count == 7 &&
                      firstCell.TableCellProperties?.GridSpan?.Val?.Value == 2 &&
                      firstCell.TableCellProperties?.VerticalMerge?.Val?.Value == W.MergedCellValues.Restart &&
                      firstCell.InnerText.Trim().Length == 0,
                    "DOCX: отфильтрованная ячейка с объединением — пустая ячейка с gridSpan=2 и vMerge restart, видимых строк 7");
                var continuation = rows[1].Elements<W.TableCell>().ToList();
                Check(continuation.Count == 2 && continuation[0].InnerText.Trim().Length == 0 &&
                      continuation[0].TableCellProperties?.GridSpan?.Val?.Value == 2 &&
                      continuation[0].TableCellProperties?.VerticalMerge?.Val?.Value == W.MergedCellValues.Continue &&
                      continuation[1].InnerText.Contains("KEEP_R2"),
                    "DOCX: продолжение rowspan осталось на месте в следующей видимой строке");
                var alphaAfterCells = rows[2].Elements<W.TableCell>().ToList();
                Check(alphaAfterCells.Count == 3 &&
                      alphaAfterCells[0].InnerText.Trim().Length == 0 &&
                      alphaAfterCells[0].TableCellProperties?.GridSpan is null &&
                      alphaAfterCells[0].TableCellProperties?.VerticalMerge is null &&
                      alphaAfterCells[1].InnerText.Trim() == "AFTER_ROW_1" &&
                      alphaAfterCells[2].InnerText.Trim() == "AFTER_ROW_2",
                    "DOCX: после исключённой строки с morerows=1 колонка 1 — пустой плейсхолдер без vMerge, AFTER_ROW_1/AFTER_ROW_2 в колонках 2–3");
                var alphaVisibleCells = rows[4].Elements<W.TableCell>().ToList();
                var alphaTailCells = rows[5].Elements<W.TableCell>().ToList();
                Check(alphaVisibleCells.Count == 3 &&
                      alphaVisibleCells[0].InnerText.Trim() == "VISIBLE_SPAN" &&
                      alphaVisibleCells[0].TableCellProperties?.VerticalMerge is null &&
                      alphaTailCells.Count == 3 &&
                      alphaTailCells[0].InnerText.Trim().Length == 0 &&
                      alphaTailCells[0].TableCellProperties?.VerticalMerge is null &&
                      alphaTailCells[1].InnerText.Trim() == "TAIL_2" && alphaTailCells[2].InnerText.Trim() == "TAIL_3",
                    "DOCX: VISIBLE_SPAN перед исключённой строкой не получает vMerge restart, TAIL_2/TAIL_3 стоят в колонках 2–3 с пустым плейсхолдером");
            }

            using (var package = WordprocessingDocument.Open(betaDocx, false))
            {
                var table = package.MainDocumentPart!.Document.Body!.Elements<W.Table>().Single();
                var rows = table.Elements<W.TableRow>().ToList();
                Check(rows.Count == 9, "DOCX: для Беты строки с объединениями не пропущены (" + rows.Count + ")");
                var continuation = rows[3].Elements<W.TableCell>().ToList();
                Check(continuation.Count == 3 && continuation[0].InnerText.Trim().Length == 0 &&
                      continuation[0].TableCellProperties?.VerticalMerge?.Val?.Value == W.MergedCellValues.Continue &&
                      continuation[1].InnerText.Contains("AFTER_ROW_1") && continuation[2].InnerText.Contains("AFTER_ROW_2"),
                    "DOCX: видимая строка с morerows продолжена пустой ячейкой vMerge continue и не сдвигает соседей");
                var betaVisibleCells = rows[5].Elements<W.TableCell>().ToList();
                var betaHiddenCells = rows[6].Elements<W.TableCell>().ToList();
                var betaTailCells = rows[7].Elements<W.TableCell>().ToList();
                Check(betaVisibleCells[0].InnerText.Trim() == "VISIBLE_SPAN" &&
                      betaVisibleCells[0].TableCellProperties?.VerticalMerge?.Val?.Value == W.MergedCellValues.Restart &&
                      betaHiddenCells.Count == 3 && betaHiddenCells[0].InnerText.Trim().Length == 0 &&
                      betaHiddenCells[0].TableCellProperties?.VerticalMerge?.Val?.Value == W.MergedCellValues.Continue &&
                      betaHiddenCells[1].InnerText.Trim() == "HIDDEN_2" && betaHiddenCells[2].InnerText.Trim() == "HIDDEN_3" &&
                      betaTailCells.Count == 3 && betaTailCells[0].InnerText.Trim().Length == 0 &&
                      betaTailCells[0].TableCellProperties?.VerticalMerge?.Val?.Value == W.MergedCellValues.Continue &&
                      betaTailCells[1].InnerText.Trim() == "TAIL_2" && betaTailCells[2].InnerText.Trim() == "TAIL_3",
                    "DOCX: без фильтрации VISIBLE_SPAN (vMerge restart) продолжается через HIDDEN и TAIL, authored-ячейки в колонках 2–3");
            }
        });
    }

    private sealed record HtmlTableCell(string Text, int Col, int ColSpan, int RowSpan);

    private sealed record HtmlTableRow(IReadOnlyList<HtmlTableCell> Cells, IReadOnlyDictionary<int, string> Columns);

    /// <summary>Простая раскладка строк HTML-таблицы по колонкам, как у браузера: colspan/rowspan,
    /// пустой текст — ячейка-плейсхолдер, отсутствие колонки в строке — колонка накрыта rowspan сверху.</summary>
    private static List<HtmlTableRow> HtmlTableRows(string html)
    {
        var table = Regex.Match(html, "<table[^>]*>.*?</table>", RegexOptions.Singleline).Value;
        var result = new List<HtmlTableRow>();
        var covered = new Dictionary<int, int>();
        foreach (Match rowMatch in Regex.Matches(table, "<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline))
        {
            var cells = new List<HtmlTableCell>();
            var columns = new Dictionary<int, string>();
            var added = new Dictionary<int, int>();
            var column = 0;
            foreach (Match cell in Regex.Matches(rowMatch.Groups[1].Value, "<t([dh])([^>]*)>(.*?)</t[dh]>", RegexOptions.Singleline))
            {
                while (covered.TryGetValue(column, out var left) && left > 0)
                {
                    column++;
                }

                var attributes = cell.Groups[2].Value;
                var colspan = int.TryParse(Regex.Match(attributes, "colspan=\"(\\d+)\"").Groups[1].Value, out var parsedCols) ? parsedCols : 1;
                var rowspan = int.TryParse(Regex.Match(attributes, "rowspan=\"(\\d+)\"").Groups[1].Value, out var parsedRows) ? parsedRows : 1;
                var text = System.Net.WebUtility.HtmlDecode(Regex.Replace(cell.Groups[3].Value, "<[^>]+>", string.Empty)).Trim();
                for (var offset = 0; offset < colspan; offset++)
                {
                    columns[column + offset] = text;
                    if (rowspan > 1)
                    {
                        added[column + offset] = rowspan - 1;
                    }
                }

                cells.Add(new HtmlTableCell(text, column, colspan, rowspan));
                column += colspan;
            }

            var nextCovered = new Dictionary<int, int>();
            foreach (var (col, left) in covered)
            {
                if (left > 1)
                {
                    nextCovered[col] = left - 1;
                }
            }

            foreach (var (col, left) in added)
            {
                nextCovered[col] = Math.Max(nextCovered.GetValueOrDefault(col), left);
            }

            covered = nextCovered;
            result.Add(new HtmlTableRow(cells, columns));
        }

        return result;
    }

    private static HtmlTableRow RowWith(IReadOnlyList<HtmlTableRow> rows, string text) =>
        rows.Single(row => row.Columns.Values.Contains(text));

    private static string? Column(HtmlTableRow row, int column) =>
        row.Columns.TryGetValue(column, out var text) ? text : null;
}
