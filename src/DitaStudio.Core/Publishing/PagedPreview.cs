using System.Globalization;
using System.Text;

namespace DitaStudio.Core.Publishing;

/// <summary>Лист бумаги: размеры и поля, мм (как в «Параметры страницы»).</summary>
public sealed record PageGeometry(double WidthMm, double HeightMm, double TopMm, double RightMm, double BottomMm, double LeftMm)
{
    public static readonly PageGeometry A4 = new(210, 297, 20, 20, 20, 20);

    /// <summary>Лист из параметров страницы проекта: бумага, ориентация, поля; не заданное — A4 с полями 20 мм.</summary>
    public static PageGeometry For(DocxLayout layout)
    {
        var (width, height) = layout.PaperMm() ?? (A4.WidthMm, A4.HeightMm);
        if (layout.Landscape && width < height)
        {
            (width, height) = (height, width);
        }

        return new PageGeometry(width, height, layout.MarginTopMm ?? 20, layout.MarginRightMm ?? 20, layout.MarginBottomMm ?? 20, layout.MarginLeftMm ?? 20);
    }

    public double ContentWidthMm => Math.Max(20, WidthMm - LeftMm - RightMm);

    public double ContentHeightMm => Math.Max(20, HeightMm - TopMm - BottomMm);
}

/// <summary>Колонтитул листа «Страниц (живой)»: текст и картинка со своими выравниваниями; поля {page}, {pages}, {title},
/// {date} подставляет скрипт раскладки.</summary>
public sealed record PagedHeaderFooter(string Text = "", DocxHeaderAlignment Alignment = DocxHeaderAlignment.Center,
    string? ImageUri = null, DocxHeaderAlignment ImageAlignment = DocxHeaderAlignment.Left, double ImageHeightMm = 10);

/// <summary>
/// Оформление «Страниц (живой)» из настроек «Оформление DOCX»: колонтитулы (выравнивание, картинки, своя первая страница и
/// чётные страницы), зеркальные поля и переплёт, язык документа и автоматические переносы.
/// </summary>
public sealed class PagedPreviewOptions
{
    public PagedHeaderFooter Header { get; init; } = new();

    public PagedHeaderFooter Footer { get; init; } = new();

    /// <summary>На первой странице не показывать обычные колонтитулы — у неё свои тексты (<see cref="FirstPageHeaderText"/>).</summary>
    public bool NoHeaderOnFirstPage { get; init; }

    public string FirstPageHeaderText { get; init; } = string.Empty;

    public string FirstPageFooterText { get; init; } = string.Empty;

    /// <summary>Разные колонтитулы чётных и нечётных страниц: чётные — <see cref="EvenHeaderText"/> с зеркальным выравниванием.</summary>
    public bool DifferentOddEven { get; init; }

    public string EvenHeaderText { get; init; } = string.Empty;

    public string EvenFooterText { get; init; } = string.Empty;

    /// <summary>Зеркальные поля для двусторонней печати: чётные листы меняют левое и правое поля местами.</summary>
    public bool MirrorMargins { get; init; }

    /// <summary>Поле переплёта, мм — добавляется к внутреннему полю.</summary>
    public double GutterMm { get; init; }

    /// <summary>Автоматические переносы слов (CSS hyphens).</summary>
    public bool AutoHyphenation { get; init; }

    /// <summary>Язык текста листов, например ru-RU.</summary>
    public string Language { get; init; } = "ru-RU";
}

/// <summary>
/// «Живой» постраничный предпросмотр: страница с листами заданного размера (бумага, ориентация, поля из «Параметров страницы»),
/// на которые текст раскладывается в самом браузере скриптом — без печати в PDF, поэтому пересчёт занимает доли секунды и
/// выполняется при каждой правке (<c>ditaSetContent</c> подменяет текст и раскладывает заново, не перезагружая страницу).
/// Разрывы — между блоками; абзац (пункт, заметка из текста) длиннее остатка листа режется по словам и продолжается на следующем листе,
/// как в Word, — текст не обрезается краем листа. Строка таблицы не режется; заголовок остаётся с началом следующего блока; вложенность
/// (списки, разделы, таблицы) сохраняется на каждой странице; блок с разрывом страницы перед собой (page-break-before) начинает новый лист.
/// Сноски — как в Word: внизу того листа, где на них ссылаются, под короткой чертой, с надстрочным номером. Текст оформлен как документ
/// Word (<see cref="Assets.WordPreviewCss"/>: Calibri 11 пт, чёрные заголовки), колонтитулы — текст из настроек с полями {page}, {pages},
/// {title}, {date}. Результат близок к печати в PDF и DOCX, но не пиксель-в-пиксель: точные разрывы даёт режим PDF.
/// </summary>
public static class PagedPreview
{
    private static string Mm(double value) => value.ToString("0.###", CultureInfo.InvariantCulture) + "mm";

    /// <summary>Страница предпросмотра: стили публикации, листы и скрипт раскладки; <paramref name="initialBodyHtml"/> — первый текст.
    /// <paramref name="options"/> — колонтитулы, поля и прочее из «Оформление DOCX»; без него — простые текстовые колонтитулы
    /// из <paramref name="headerText"/>/<paramref name="footerText"/>.</summary>
    public static string Build(PageGeometry page, string css, string title, string headerText, string footerText, string initialBodyHtml,
        PagedPreviewOptions? options = null)
    {
        options ??= new PagedPreviewOptions
        {
            Header = new PagedHeaderFooter(headerText ?? string.Empty, DocxHeaderAlignment.Left),
            Footer = new PagedHeaderFooter(footerText ?? string.Empty, DocxHeaderAlignment.Center)
        };
        var gutter = Math.Max(0, options.GutterMm);
        var oddLeft = page.LeftMm + gutter;
        var oddRight = page.RightMm;
        var evenLeft = options.MirrorMargins ? page.RightMm + gutter : oddLeft;
        var evenRight = options.MirrorMargins ? page.LeftMm : oddRight;
        var contentWidth = Math.Max(20, page.WidthMm - oddLeft - oddRight);
        var language = string.IsNullOrWhiteSpace(options.Language) ? "ru-RU" : options.Language.Trim();

        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(System.Net.WebUtility.HtmlEncode(language)).Append("\">\n<head>\n<meta charset=\"utf-8\" />\n<title>")
          .Append(System.Net.WebUtility.HtmlEncode(title)).Append("</title>\n");
        sb.Append("<style>\n").Append(css).Append("\n</style>\n");
        // Вид страницы Word: шрифт, интервалы и заголовки документа Word поверх стилей публикации.
        sb.Append("<style id=\"word-css\">\n").Append(Assets.WordPreviewCss)
          .Append(".sheet main p{margin:0 0 8pt;}\n.sheet main li>p{margin:0;}\n.sheet main h1{margin-top:0;}\n")
          .Append(".sheet main .related-links,.sheet main .pager,.sheet main .breadcrumbs{display:none;}\n")
          .Append("</style>\n");
        sb.Append("<style id=\"paged-css\">\n")
          .Append("html,body{margin:0;padding:0;background:#8a8f98;}\n")
          .Append("#pages{display:flex;flex-direction:column;align-items:center;gap:18px;padding:18px 0 40px;}\n")
          .Append(".sheet{position:relative;background:#fff;color:#1b1f23;box-sizing:border-box;flex:none;overflow:hidden;")
          .Append("width:").Append(Mm(page.WidthMm)).Append(";height:").Append(Mm(page.HeightMm)).Append(";box-shadow:0 2px 10px rgba(0,0,0,.45);}\n")
          .Append(".sheet .content{position:absolute;overflow:hidden;display:flex;flex-direction:column;left:").Append(Mm(oddLeft)).Append(";top:").Append(Mm(page.TopMm))
          .Append(";width:").Append(Mm(contentWidth)).Append(";height:").Append(Mm(page.ContentHeightMm)).Append(";}\n")
          .Append(".sheet.even .content{left:").Append(Mm(evenLeft)).Append(";}\n");
        if (options.AutoHyphenation)
        {
            sb.Append(".sheet main{hyphens: auto; -webkit-hyphens: auto;}\n");
        }

        sb.Append(".sheet .content>main{display:block;flex:none;max-width:none;margin:0;padding:0;}\n")
          // Сноски листа — внизу области текста, как в Word: черта в треть ширины, мелкий шрифт, номер надстрочным знаком.
          .Append(".sheet .fnarea{margin-top:auto;flex:none;padding-top:6pt;font:9pt/1.2 Calibri,'Segoe UI',Arial,sans-serif;color:#000;}\n")
          .Append(".sheet .fnarea hr{width:33%;margin:0 0 3pt 0;border:0;border-top:.75pt solid #000;}\n")
          .Append(".sheet .fnarea ol{list-style:none;margin:0;padding:0;}\n.sheet .fnarea li{margin:0 0 2pt;}\n")
          .Append(".sheet .fnarea .fn-num{vertical-align:super;font-size:.75em;margin-right:2pt;}\n")
          // Продолжение абзаца или пункта, разрезанного между листами: без отступа сверху и без второго маркера.
          .Append(".sheet .cont{margin-top:0 !important;text-indent:0;}\n.sheet li.cont{list-style:none;}\n")
          // Длинные строки pre и длинные слова переносятся только в области текста, а не режутся краем листа.
          .Append(".sheet main pre,.sheet main .codeblock,.sheet main .screen,.sheet main .msgblock,.sheet main .pre{white-space:pre-wrap;overflow-wrap:anywhere;overflow:visible;}\n")
          .Append(".sheet main{overflow-wrap:anywhere;}\n")
          .Append(".sheet a.fn-ref{vertical-align:super;font-size:.7em;line-height:0;color:inherit;text-decoration:none;}\n")
          .Append(".sheet .content>main>:first-child,.sheet .content>main>:first-child>:first-child{margin-top:0;}\n")
          // Колонтитул: три места — слева, по центру, справа; текст и картинка — каждый на своём месте (как в Word).
          .Append(".sheet .head,.sheet .foot{position:absolute;left:").Append(Mm(oddLeft)).Append(";right:").Append(Mm(oddRight))
          .Append(";font:9px 'Segoe UI',Arial,sans-serif;color:#666;display:grid;grid-template-columns:1fr auto 1fr;align-items:center;column-gap:4px;}\n")
          .Append(".sheet.even .head,.sheet.even .foot{left:").Append(Mm(evenLeft)).Append(";right:").Append(Mm(evenRight)).Append(";}\n")
          .Append(".sheet .head .slot,.sheet .foot .slot{display:flex;align-items:center;gap:2px;white-space:nowrap;overflow:hidden;}\n")
          .Append(".sheet .slot.left{grid-column:1;justify-self:start;}\n.sheet .slot.center{grid-column:2;justify-self:center;}\n.sheet .slot.right{grid-column:3;justify-self:end;}\n")
          .Append(".sheet .head img,.sheet .foot img{width:auto;max-width:100%;}\n")
          .Append(".sheet .head{top:").Append(Mm(Math.Max(3, page.TopMm / 3))).Append(";}\n")
          .Append(".sheet .foot{bottom:").Append(Mm(Math.Max(3, page.BottomMm / 3))).Append(";}\n")
          .Append("#src{position:absolute;left:-100000px;top:0;visibility:hidden;width:").Append(Mm(contentWidth)).Append(";}\n")
          .Append("#src>main,.sheet main{max-width:none;}\n")
          .Append("</style>\n</head>\n<body>\n");
        sb.Append("<div id=\"src\"><main></main></div>\n<div id=\"pages\"></div>\n");
        sb.Append("<script>\nvar CONFIG = ").Append(Config(title, options)).Append(";\nvar INITIAL = ")
          .Append(JsString(initialBodyHtml)).Append(";\n").Append(Script).Append("\n</script>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static string Align(DocxHeaderAlignment alignment) => alignment switch
    {
        DocxHeaderAlignment.Left => "left",
        DocxHeaderAlignment.Right => "right",
        _ => "center"
    };

    private static string Config(string title, PagedPreviewOptions options)
    {
        string Bar(PagedHeaderFooter bar) =>
            "{\"text\":" + JsString(bar.Text) + ",\"align\":" + JsString(Align(bar.Alignment)) +
            ",\"image\":" + (bar.ImageUri is null ? "null" : JsString(bar.ImageUri)) +
            ",\"imageAlign\":" + JsString(Align(bar.ImageAlignment)) +
            ",\"imageHeight\":" + bar.ImageHeightMm.ToString("0.###", CultureInfo.InvariantCulture) + "}";

        return "{\"title\":" + JsString(title) + ",\"header\":" + Bar(options.Header) + ",\"footer\":" + Bar(options.Footer) +
               ",\"firstNo\":" + (options.NoHeaderOnFirstPage ? "true" : "false") +
               ",\"firstHeader\":" + JsString(options.FirstPageHeaderText) +
               ",\"firstFooter\":" + JsString(options.FirstPageFooterText) +
               ",\"oddEven\":" + (options.DifferentOddEven ? "true" : "false") +
               ",\"evenHeader\":" + JsString(options.EvenHeaderText) +
               ",\"evenFooter\":" + JsString(options.EvenFooterText) +
               ",\"date\":" + JsString(DateTime.Now.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)) + "}";
    }

    /// <summary>Строка как литерал JavaScript (для вставки в скрипт или в вызов <c>ditaSetContent</c>).</summary>
    public static string JsString(string? value)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in value ?? string.Empty)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case (char)0x2028: sb.Append("\\u2028"); break;
                case (char)0x2029: sb.Append("\\u2029"); break;
                case '<': sb.Append("\\u003c"); break; // </script> внутри строки не закроет тег
                default: sb.Append(c); break;
            }
        }

        return sb.Append('"').ToString();
    }

    /// <summary>Вызов подмены текста на уже загруженной странице предпросмотра.</summary>
    public static string SetContentCall(string bodyHtml) => "if(window.ditaSetContent){ditaSetContent(" + JsString(bodyHtml) + ");}";

    // Раскладка: блоки копируются на листы по одному; контейнеры (div, списки, таблицы…) разбираются по детям, их «оболочки»
    // повторяются на следующей странице. Всё, что не помещается целиком, переносится; единственный блок больше листа остаётся
    // на своём листе (обрезается его полем). После раскладки заполняются колонтитулы и атрибут data-pages.
    private const string Script = """
        (function () {
          var pagesEl = document.getElementById('pages');
          var srcMain = document.querySelector('#src > main');
          var CONTAINERS = /^(DIV|SECTION|ARTICLE|ASIDE|NAV|UL|OL|DL|BLOCKQUOTE|FIGURE|TABLE|THEAD|TBODY|TFOOT)$/;
          var BLOCK_CHILDREN = /^(ADDRESS|ARTICLE|ASIDE|BLOCKQUOTE|CAPTION|COL|COLGROUP|DD|DETAILS|DIALOG|DIV|DL|DT|FIELDSET|FIGCAPTION|FIGURE|FOOTER|FORM|H[1-6]|HEADER|HGROUP|HR|LI|MAIN|NAV|OL|P|PRE|SECTION|SUMMARY|TABLE|TBODY|TD|TFOOT|TH|THEAD|TR|UL)$/;
          var HEADINGS = /^H[1-6]$/;
          var sheet, content, main, stack, placed, sheets = [], footnotes, anchorPages = {};
          var zoomMode = 'fit', manualZoom = 1, lastContent = null, appliedZoom = 1;
          // Ожидание ресурсов и отложенный пересчёт. layoutPending — запланировано ожидание/раскладка;
          // invalidFrom: -1 — нет, -2 — весь документ, >= 0 — индекс первого верхнеуровневого блока,
          // зависящего от изменившегося ресурса; layoutCount/lastLayoutMs — для отчёта и тестов.
          var layoutWait = 0, layoutPending = false, layoutCount = 0, lastLayoutMs = 0;
          var invalidFrom = -1, lastWaitedImages = 0;
          // Пул листов и снимок верхнеуровневых блоков для инкрементальной раскладки: sheetPool — переиспользуемые
          // .sheet; lastTopBlocks[i] — { html, page, fresh } блока srcMain[i]; blockPages/blockEndPage — фактические
          // страницы начала и конца блока; currentTop — раскладываемый сейчас верхнеуровневый блок (или -1).
          var sheetPool = [], poolIndex = 0, blockPages = [], blockEndPage = [], lastTopBlocks = [], currentTop = -1, topLeadingText = false;

          // Сноски публикации (список в конце топика) уходят из текста: каждая встаёт внизу листа со ссылкой на неё.
          function extractFootnotes() {
            var blocks = srcMain.querySelectorAll('.footnotes');
            if (!blocks.length && footnotes) { return; } // повторная раскладка того же текста (ditaPaginate)
            footnotes = {};
            for (var b = 0; b < blocks.length; b++) {
              var items = blocks[b].querySelectorAll('li[id]');
              for (var i = 0; i < items.length; i++) {
                var li = items[i].cloneNode(true);
                var back = li.querySelector('a[href^="#fnref"]');
                if (back) { back.parentNode.removeChild(back); }
                footnotes[items[i].id] = li.innerHTML.replace(/\s+$/, '');
              }
              blocks[b].parentNode.removeChild(blocks[b]);
            }
          }

          function footnoteList() {
            var ol = content.querySelector('.fnarea ol');
            if (!ol) {
              var area = document.createElement('div');
              area.className = 'fnarea';
              area.innerHTML = '<hr><ol></ol>';
              content.appendChild(area);
              ol = area.querySelector('ol');
            }
            return ol;
          }

          // Ссылки на сноски в только что поставленном блоке: номер без скобок, текст сноски — внизу этого листа.
          function addFootnotes(el) {
            var added = [];
            if (el.nodeType !== 1) { return added; }
            var refs = el.matches('a.fn-ref') ? [el] : Array.prototype.slice.call(el.querySelectorAll('a.fn-ref'));
            for (var i = 0; i < refs.length; i++) {
              var a = refs[i];
              var id = (a.getAttribute('href') || '').replace(/^#/, '');
              var marker = a.textContent.replace(/^\[|\]$/g, '');
              a.textContent = marker;
              if (!(id in footnotes)) { continue; }
              var li = document.createElement('li');
              var num = document.createElement('span');
              num.className = 'fn-num';
              num.textContent = marker;
              li.appendChild(num);
              li.insertAdjacentHTML('beforeend', footnotes[id]);
              footnoteList().appendChild(li);
              added.push(li);
            }
            return added;
          }

          function removeFootnotes(added) {
            for (var i = 0; i < added.length; i++) {
              var ol = added[i].parentNode;
              ol.removeChild(added[i]);
              if (!ol.children.length) { var area = ol.parentNode; area.parentNode.removeChild(area); }
            }
          }

          function breaksBefore(el) {
            if (el.nodeType !== 1) { return false; }
            if (el.classList.contains('page-break-before')) { return true; }
            var s = window.getComputedStyle(el);
            return s.breakBefore === 'page' || s.pageBreakBefore === 'always';
          }

          function newSheetElement() {
            var s;
            if (poolIndex < sheetPool.length) {
              // Лист из пула очищаем: содержимое, колонтитулы и классы (кроме базового .sheet).
              s = sheetPool[poolIndex];
              s.className = 'sheet';
              s.removeAttribute('style');
              s.innerHTML = '<div class="head"></div><div class="content"><main></main></div><div class="foot"></div>';
            } else {
              s = document.createElement('div');
              s.className = 'sheet';
              s.innerHTML = '<div class="head"></div><div class="content"><main></main></div><div class="foot"></div>';
            }
            poolIndex++;
            pagesEl.appendChild(s);
            sheets.push(s);
            if (sheets.length % 2 === 0) { s.classList.add('even'); }
            return s;
          }

          // Номера страниц для оглавления: запоминаем, на каком листе впервые появился элемент с данным id
          // (обёртки-топики, заголовки разделов) — по ним после раскладки проставляется номер страницы строки оглавления.
          function noteOwnId(el, page) {
            if (el && el.nodeType === 1 && el.id && !(el.id in anchorPages)) { anchorPages[el.id] = page; }
          }

          function noteIds(el, page) {
            if (!el || el.nodeType !== 1) { return; }
            noteOwnId(el, page);
            var all = el.querySelectorAll('[id]');
            for (var i = 0; i < all.length; i++) { noteOwnId(all[i], page); }
          }

          function shallow(el, entry) {
            var w = el.cloneNode(false);
            w.removeAttribute('id');
            if (el.tagName === 'TABLE') {
              var cg = el.querySelector(':scope > colgroup');
              if (cg) { w.appendChild(cg.cloneNode(true)); }
            }
            // Нумерованный список, продолжающийся на следующем листе, продолжает и нумерацию.
            if (el.tagName === 'OL' && entry && entry.done > 0) {
              w.setAttribute('start', String((parseInt(el.getAttribute('start') || '1', 10) || 1) + entry.done));
            }
            return w;
          }

          function host() { return stack.length ? stack[stack.length - 1].el : main; }
          function fits() { return content.scrollHeight <= content.clientHeight + 0.5; }

          // Первая реально оставшаяся на листах часть верхнеуровневого блока — страница, с которой блок начался.
          function markBlockStart() {
            if (currentTop >= 0 && !blockPages[currentTop]) { blockPages[currentTop] = sheets.length; }
          }

          function dropEmptyWrappers() {
            for (var i = stack.length - 1; i >= 0; i--) {
              var w = stack[i].el;
              if (!w.querySelector('*:not(colgroup):not(col)') && !w.textContent.trim() && w.parentNode) { w.parentNode.removeChild(w); }
              else { break; }
            }
          }

          function startSheet() {
            sheet = newSheetElement();
            content = sheet.querySelector('.content');
            main = content.querySelector('main');
            placed = 0;
            var parent = main;
            for (var i = 0; i < stack.length; i++) {
              var w = shallow(stack[i].src, stack[i]);
              parent.appendChild(w);
              stack[i].el = w;
              parent = w;
            }
          }

          function nextSheet() { dropEmptyWrappers(); startSheet(); }

          function elementChildren(node) {
            var r = [];
            for (var c = node.firstChild; c; c = c.nextSibling) { if (c.nodeType === 1) { r.push(c); } }
            return r;
          }

          // Контейнер разбираем по детям, только если среди них есть блочные элементы. Inline-only
          // note/cmd/info/lq и div со span+текстом режутся целиком как один текстовый блок.
          function hasBlockChild(el) {
            for (var c = el.firstChild; c; c = c.nextSibling) {
              if (c.nodeType === 1 && BLOCK_CHILDREN.test(c.tagName)) { return true; }
            }
            return false;
          }

          // Где можно резать текстовый блок: смещения в его textContent. Для PRE — концы строк
          // (предпочтительные границы) и границы слов/символов внутри каждой строки: длинная
          // строка pre-wrap переносится и сама может быть выше листа, поэтому одних переводов
          // строк недостаточно. Внутри обычного слова (длинный идентификатор/URL без пробелов)
          // добавляем посимвольные границы; иначе — концы слов.
          function cutOffsets(el) {
            var text = el.textContent, out = [], i, re, m;
            if (el.tagName === 'PRE') {
              var start = 0;
              for (var p = 0; p <= text.length; p++) {
                if (p !== text.length && text.charAt(p) !== '\n') { continue; }
                re = /\S+/g;
                re.lastIndex = start;
                while ((m = re.exec(text)) && m.index < p) {
                  var tokenStart = m.index, tokenEnd = tokenStart + m[0].length;
                  if (tokenStart > start) { out.push(tokenStart); }
                  if (tokenEnd < p) { out.push(tokenEnd); }
                  if (tokenEnd - tokenStart > 24) {
                    for (i = tokenStart + 1; i < tokenEnd; i++) { out.push(i); }
                  }
                  if (re.lastIndex >= p) { break; }
                }
                if (p < text.length && p + 1 < text.length) { out.push(p + 1); }
                start = p + 1;
              }
              // Смещения собраны по строкам; сортируем и убираем дубли (границы слов и
              // переводов строк могут совпасть), чтобы двоичный поиск шёл по возрастанию.
              if (out.length) {
                out.sort(function (a, b) { return a - b; });
                var uniq = [], last = -1;
                for (i = 0; i < out.length; i++) {
                  if (out[i] > last && out[i] < text.length) { uniq.push(out[i]); last = out[i]; }
                }
                if (uniq.length) { return uniq; }
              }
            }
            re = /\s+/g;
            while ((m = re.exec(text))) {
              if (m.index > 0 && re.lastIndex < text.length) { out.push(re.lastIndex); }
            }
            if (!out.length) {
              for (i = 1; i < text.length; i++) { out.push(i); }
            }
            return out;
          }

          // Текстовый узел и смещение в клоне блока для смещения в исходном textContent.
          function textPosition(root, offset) {
            var walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT, null), node, seen = 0;
            while ((node = walker.nextNode())) {
              if (seen + node.data.length >= offset) { return { node: node, offset: offset - seen }; }
              seen += node.data.length;
            }
            return null;
          }

          // Первые offset символов (head) или всё после них (tail). Range сохраняет разметку
          // (b, a, span, li, ul), открытые на границе; у продолжения нет id и есть класс cont.
          function cutAt(el, offset, head) {
            var c = el.cloneNode(true), at = textPosition(c, offset);
            if (!at) { return head ? c : null; }
            var r = document.createRange();
            if (head) { r.setStart(at.node, at.offset); r.setEnd(c, c.childNodes.length); }
            else { r.setStart(c, 0); r.setEnd(at.node, at.offset); }
            r.deleteContents();
            if (!head) { c.removeAttribute('id'); c.classList.add('cont'); }
            return c;
          }

          // Любой текстовый блок (p, li, pre, подпись, dd, h1..h6, div с текстом…) режется, кроме
          // атомарных элементов и табличных частей: таблицы — отдельной моделью (placeTable).
          function splittable(el) {
            if (el.nodeType !== 1) { return false; }
            if (/^(IMG|SVG|CANVAS|VIDEO|AUDIO|IFRAME|OBJECT|EMBED|HR|BR|TABLE|THEAD|TBODY|TFOOT|TR|TD|TH|COLGROUP|COL|INPUT|SELECT|TEXTAREA|BUTTON)$/.test(el.tagName)) { return false; }
            if (el.querySelector('table')) { return false; }
            return cutOffsets(el).length > 0;
          }

          // Ставит на лист столько единиц (слов/строк/символов) блока, сколько помещается;
          // возвращает остаток (null — блок поставлен целиком, сам блок — ничего не влезло).
          function placeHead(el) {
            var cuts = cutOffsets(el), parent = host(), lo = 1, hi = cuts.length, best = 0;
            var minUnits = Math.min(cuts.length, 4); // одну-две строки внизу листа не оставляем
            while (lo <= hi) {
              var mid = (lo + hi) >> 1, part = cutAt(el, cuts[mid - 1], true);
              parent.appendChild(part);
              var notes = addFootnotes(part), ok = fits();
              removeFootnotes(notes);
              parent.removeChild(part);
              if (ok) { best = mid; lo = mid + 1; } else { hi = mid - 1; }
            }
            if (best === 0 || (best < minUnits && !(placed === 0 && best > 0))) { return el; }
            var headPart = cutAt(el, cuts[best - 1], true);
            parent.appendChild(headPart);
            addFootnotes(headPart);
            placed++;
            markBlockStart();
            noteIds(headPart, sheets.length);
            return cutAt(el, cuts[best - 1], false);
          }

          // Диагностика последней меры: что пришлось ставить с увеличением листа.
          var layoutWarnings = [];
          function warnLayout(kind, el) {
            layoutWarnings.push({ kind: kind, tag: el.tagName, cls: String(el.className || '').slice(0, 60),
              text: String(el.textContent || '').replace(/\s+/g, ' ').trim().slice(0, 60) });
          }

          // Последняя мера: блок не делится и не уменьшается. Ставим как есть, увеличивая лист;
          // молчаливое обрезание запрещено, факт виден в ditaLayoutReport().overflow.
          function placeOversized(node) {
            var single = node.cloneNode(true);
            host().appendChild(single);
            addFootnotes(single);
            placed++;
            markBlockStart();
            noteIds(single, sheets.length);
            growSheetToContent();
            warnLayout('enlarged', node);
          }

          // Лист (и область текста) растягивается на фактический перелив, чтобы содержимое
          // осталось видимым; колонтитул снизу остаётся внутри листа.
          function growSheetToContent() {
            var need = content.scrollHeight;
            if (need <= content.clientHeight + 0.5) { return; }
            var delta = need - content.clientHeight;
            content.style.height = (content.clientHeight + delta) + 'px';
            sheet.style.height = (sheet.offsetHeight + delta) + 'px';
          }

          // Ниже этого размера (px) ужатая картинка становится неразличимой/исчезает: такую не принимаем.
          var MIN_FIT_IMAGE = 24;

          // Картинка (или блок с картинками) выше/шире полезной области: копия с явной шириной
          // и height:auto масштабируется с сохранением пропорций до maxWidth × maxHeight.
          function fitImages(node, maxWidth, maxHeight) {
            var isImg = node.tagName === 'IMG';
            var imgs = isImg ? [node] : Array.prototype.slice.call(node.querySelectorAll('img'));
            if (!imgs.length) { return node; }
            var copy = null;
            for (var i = 0; i < imgs.length; i++) {
              var r = imgs[i].getBoundingClientRect();
              if (!r.width || !r.height || (r.width <= maxWidth && r.height <= maxHeight)) { continue; }
              var k = Math.min(maxWidth / r.width, maxHeight / r.height, 1);
              var w = Math.floor(r.width * k), h = r.height * k;
              // Слишком сильное сжатие сделало бы картинку невидимой: такую не ужимаем,
              // а оставляем исходной — блок уйдёт в нарезку или увеличит лист с предупреждением.
              // Для маленьких исходных картинок порог пропорциональный (не более чем в 4 раза).
              if (w < Math.min(MIN_FIT_IMAGE, r.width * 0.25) || h < Math.min(MIN_FIT_IMAGE, r.height * 0.25)) { continue; }
              if (!copy) { copy = node.cloneNode(true); }
              var target = isImg ? copy : copy.querySelectorAll('img')[i];
              target.style.width = w + 'px';
              target.style.height = 'auto';
              target.style.maxWidth = maxWidth + 'px';
              target.style.maxHeight = maxHeight + 'px';
            }
            return copy || node;
          }

          function rowSection(tr) {
            var p = tr.parentNode;
            return p && p.tagName === 'THEAD' ? 'head' : p && p.tagName === 'TFOOT' ? 'foot' : 'body';
          }

          // Сетка таблицы по исходной таблице из #src. table.rows — только строки этой таблицы
          // (вложенные таблицы не входят). grid[r][c] — какая ячейка занимает колонку (включая
          // rowspan, начатый выше). Группы строк, связанные общим rowspan, считаются в пределах секции.
          function buildTableGrid(table) {
            var trs = Array.prototype.slice.call(table.rows);
            var rows = [], grid = [], cols = 0, r, c;
            // Секции таблицы и конец секции каждой строки: rowspan не выходит за пределы своей
            // секции (как в браузере), иначе ячейка шапки занимала бы колонки строк тела.
            var sections = [], sectionEnd = [];
            for (r = trs.length - 1; r >= 0; r--) {
              sections[r] = rowSection(trs[r]);
              sectionEnd[r] = r + 1 < trs.length && sections[r + 1] === sections[r] ? sectionEnd[r + 1] : r + 1;
            }
            for (r = 0; r < trs.length; r++) {
              var tr = trs[r], section = sections[r], own = [];
              grid[r] = grid[r] || [];
              c = 0;
              for (var el = tr.firstElementChild; el; el = el.nextElementSibling) {
                if (el.tagName !== 'TD' && el.tagName !== 'TH') { continue; }
                while (grid[r][c]) { c++; }
                var cs = Math.max(1, parseInt(el.getAttribute('colspan') || '1', 10) || 1);
                var rs = Math.max(1, parseInt(el.getAttribute('rowspan') || '1', 10) || 1);
                rs = Math.min(rs, sectionEnd[r] - r);
                var rec = { el: el, row: r, col: c, colSpan: cs, rowSpan: rs, section: section };
                for (var dr = 0; dr < rs; dr++) {
                  var g = grid[r + dr] || (grid[r + dr] = []);
                  for (var dc = 0; dc < cs; dc++) { g[c + dc] = rec; }
                }
                own.push(rec);
                c += cs;
                if (c > cols) { cols = c; }
              }
              rows.push({ tr: tr, section: section, cells: own });
            }
            for (r = 0; r < grid.length; r++) { cols = Math.max(cols, grid[r].length); }
            var headCount = 0;
            while (headCount < rows.length && rows[headCount].section === 'head') { headCount++; }
            var parent = [];
            for (r = 0; r < rows.length; r++) { parent[r] = r; }
            function find(x) { while (parent[x] !== x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            function union(a, b) { a = find(a); b = find(b); if (a !== b) { parent[Math.max(a, b)] = Math.min(a, b); } }
            for (r = 0; r < rows.length; r++) {
              for (var i = 0; i < rows[r].cells.length; i++) {
                var span = rows[r].cells[i];
                if (span.rowSpan < 2) { continue; }
                for (var k = span.row + 1; k < span.row + span.rowSpan; k++) {
                  if (rows[k].section !== rows[span.row].section) { break; }
                  union(span.row, k);
                }
              }
            }
            var groups = [], groupOf = [];
            for (r = 0; r < rows.length; r++) {
              if (r === 0 || find(r) !== find(r - 1) || rows[r].section !== rows[r - 1].section) {
                groups.push({ start: r, end: r + 1 });
              } else {
                groups[groups.length - 1].end = r + 1;
              }
              groupOf[r] = groups.length - 1;
            }
            var thead = null;
            for (r = 0; r < table.children.length; r++) {
              if (table.children[r].tagName === 'THEAD') { thead = table.children[r]; break; }
            }
            return { table: table, rows: rows, grid: grid, cols: cols, headCount: headCount,
                     groups: groups, groupOf: groupOf, thead: headCount > 0 ? thead : null };
          }

          // Ширины колонок один раз по полной таблице в #src (она шириной в область текста):
          // одиночные ячейки дают свои колонки; colspan-ячейки — сумму колонок; итог приводится
          // к фактической ширине таблицы. Дальше доли фиксируются в tableShell на каждом фрагменте.
          function tableColumnWidths(table, model) {
            var total = table.getBoundingClientRect().width, cols = model.cols;
            var widths = [], known = [], c, r, i;
            // Явные ширины <col> — это заданные автором доли: при table-layout:auto в #src
            // браузер может перераспределить их по содержимому, поэтому проценты/пиксели берём
            // как есть. Без полного явного colgroup меряем колонки по ячейкам.
            var cg = table.querySelector(':scope > colgroup');
            var colEls = cg ? cg.children : [];
            var explicit = [], explicitAll = cols > 0 && colEls.length >= cols, explicitSum = 0;
            for (c = 0; c < cols; c++) {
              explicit[c] = 0;
              if (!explicitAll) { continue; }
              var ce = colEls[c];
              if (!ce || ce.tagName !== 'COL') { explicitAll = false; break; }
              var raw = String((ce.style && ce.style.width) || ce.getAttribute('width') || '').replace(/^\s+|\s+$/g, '');
              var num = parseFloat(raw);
              if (!(num > 0)) { explicitAll = false; break; }
              explicit[c] = /%\s*$/.test(raw) ? total * num / 100 : num;
              explicitSum += explicit[c];
            }
            if (explicitAll && explicitSum > 0) {
              var scale = total > 0 ? total / explicitSum : 1;
              for (c = 0; c < cols; c++) { explicit[c] *= scale; }
              return explicit;
            }
            for (c = 0; c < cols; c++) { widths[c] = 0; known[c] = 0; }
            for (r = 0; r < model.rows.length; r++) {
              var cells = model.rows[r].cells;
              for (i = 0; i < cells.length; i++) {
                var rec = cells[i];
                if (rec.colSpan !== 1) { continue; }
                var w = rec.el.getBoundingClientRect().width;
                if (w > 0) { widths[rec.col] += w; known[rec.col]++; }
              }
            }
            var avg = 0, n = 0;
            for (c = 0; c < cols; c++) { if (known[c]) { widths[c] /= known[c]; avg += widths[c]; n++; } }
            avg = n ? avg / n : total / Math.max(1, cols);
            for (c = 0; c < cols; c++) { if (!known[c]) { widths[c] = avg; } }
            for (r = 0; r < model.rows.length; r++) {
              for (i = 0; i < model.rows[r].cells.length; i++) {
                var span = model.rows[r].cells[i];
                if (span.colSpan < 2) { continue; }
                var got = 0, want = span.el.getBoundingClientRect().width;
                for (c = span.col; c < Math.min(cols, span.col + span.colSpan); c++) { got += widths[c]; }
                if (got > 0 && want > 0) {
                  var f = want / got;
                  for (c = span.col; c < Math.min(cols, span.col + span.colSpan); c++) { widths[c] *= f; }
                }
              }
            }
            var sum = 0;
            for (c = 0; c < cols; c++) { sum += widths[c]; }
            if (sum > 0 && total > 0) { for (c = 0; c < cols; c++) { widths[c] *= total / sum; } }
            return widths;
          }

          // Каркас фрагмента: копия <table> без строк и старого colgroup; table-layout:fixed и
          // <colgroup> из долей измеренных ширин — все фрагменты получают одну геометрию колонок.
          function tableShell(src, widths) {
            var t = src.cloneNode(false);
            t.removeAttribute('style');
            t.removeAttribute('id'); // как у контейнеров: якорь таблицы ведёт на лист через anchorPages
            t.style.tableLayout = 'fixed';
            t.style.width = '100%';
            var cg = document.createElement('colgroup'), total = 0, c;
            for (c = 0; c < widths.length; c++) { total += widths[c]; }
            for (c = 0; c < widths.length; c++) {
              var col = document.createElement('col');
              col.style.width = (total > 0 ? widths[c] / total * 100 : 100 / widths.length) + '%';
              cg.appendChild(col);
            }
            t.appendChild(cg);
            return t;
          }

          // Новый фрагмент на текущем листе: <table> с фиксированными ширинами, шапкой (если
          // была явная thead — она снята ДО раскладки в model.thead) и пустым tbody. Шапка
          // строится только здесь: копия model.thead целиком; повтор (fragmentCount > 0) —
          // презентационный: data-paged-repeat, aria-hidden и ни одного id из исходной шапки.
          function startTableFragment(state) {
            var table = tableShell(state.src, state.widths);
            state.headNotes = [];
            if (state.model.thead && !state.tallHeader) {
              var head = state.model.thead.cloneNode(true);
              if (state.fragmentCount > 0) {
                // Повтор — только представление: не попадает в доступное дерево и не дублирует id.
                head.setAttribute('data-paged-repeat', 'head');
                head.setAttribute('aria-hidden', 'true');
                head.removeAttribute('id');
                var ided = head.querySelectorAll('[id]');
                for (var h = 0; h < ided.length; h++) { ided[h].removeAttribute('id'); }
              }
              table.appendChild(head);
              if (state.fragmentCount === 0) { state.headNotes = addFootnotes(head); }
            }
            table.appendChild(state.tbody = document.createElement('tbody'));
            (state.hostEl || host()).appendChild(table);
            state.fragment = table;
            state.start = state.next;
            state.fragmentCount++;
          }

          // Первая реально поставленная строка таблицы: только теперь таблица начинается на
          // этом листе — запоминаем её id и якоря шапки (пустой фрагмент не должен их занимать).
          function noteTableStart(state) {
            if (state.anchored) { return; }
            state.anchored = true;
            noteOwnId(state.src, sheets.length);
            var head = state.fragment ? state.fragment.querySelector(':scope > thead') : null;
            if (head) { noteIds(head, sheets.length); }
          }

          // Строка r для фрагмента. Строки фрагмента идут подряд; в первой строке фрагмента
          // (r === state.start) rowspan-ячейки, начавшиеся выше, получают пустые
          // ячейки-продолжения в тех же колонках (та же область, оформление, colspan).
          function tableRow(state, r) {
            var model = state.model, tr = model.rows[r].tr;
            var row = document.createElement('tr');
            row.__pagedRow = r;
            for (var a = 0; a < tr.attributes.length; a++) { row.setAttribute(tr.attributes[a].name, tr.attributes[a].value); }
            var emitted = {};
            for (var c = 0; c < model.cols; c++) {
              var rec = model.grid[r][c];
              if (!rec) { continue; }
              var key = rec.row + ':' + rec.col;
              if (emitted[key]) { continue; }
              emitted[key] = true;
              if (rec.row === r) {
                var cell = rec.el.cloneNode(true);
                cell.__pagedRec = rec;
                row.appendChild(cell);
              } else if (r === state.start) {
                var cont = rec.el.cloneNode(false);
                cont.removeAttribute('id');
                cont.removeAttribute('rowspan');
                cont.setAttribute('data-paged-cont', 'cell');
                cont.__pagedRec = rec;
                row.appendChild(cont);
              }
            }
            return row;
          }

          // Пробует добавить строки state.next .. toExclusive-1 в текущий фрагмент; при переполнении
          // убирает их и ничего не фиксирует (state.next не меняется).
          function appendTableRows(state, toExclusive) {
            var added = [], notes = [];
            for (var r = state.next; r < toExclusive; r++) {
              var tr = tableRow(state, r);
              state.tbody.appendChild(tr);
              added.push(tr);
              var rowNotes = addFootnotes(tr);
              for (var n = 0; n < rowNotes.length; n++) { notes.push(rowNotes[n]); }
            }
            if (fits()) {
              noteTableStart(state);
              for (var i = 0; i < added.length; i++) { noteIds(added[i], sheets.length); }
              markBlockStart();
              placed++;
              return true;
            }
            removeFootnotes(notes);
            for (var j = added.length - 1; j >= 0; j--) { state.tbody.removeChild(added[j]); }
            return false;
          }

          // Закрывает фрагмент: rowspan ячеек, начатых в нём, усекается до его конца; у
          // продолжений rowspan — ровно на строки этого фрагмента. Логическая строка берётся из
          // row.__pagedRow (строки-сегменты Task 4 тоже ей помечены).
          function finalizeTableFragment(state, endRow) {
            if (!state.tbody) { return; }
            var trs = Array.prototype.slice.call(state.tbody.rows);
            for (var i = 0; i < trs.length; i++) {
              var r = trs[i].__pagedRow !== undefined ? trs[i].__pagedRow : state.start + i;
              var cells = trs[i].children;
              for (var k = 0; k < cells.length; k++) {
                var cell = cells[k], rec = cell.__pagedRec;
                if (!rec) { continue; }
                var span;
                if (rec.row === r) { span = Math.min(rec.rowSpan, endRow - rec.row); }
                else { span = Math.min(rec.row + rec.rowSpan, endRow) - state.start; }
                if (span > 1) { cell.setAttribute('rowspan', String(span)); }
                else { cell.removeAttribute('rowspan'); }
              }
            }
          }

          // Фрагмент без строк тела (на листе осталась только шапка) убирается и не считается
          // фрагментом: следующий станет первым — без пометки повтора шапки и с записью якорей таблицы.
          function dropEmptyTableFragment(state) {
            if (!state.fragment || !state.tbody || state.tbody.rows.length > 0) { return; }
            state.fragment.parentNode.removeChild(state.fragment);
            removeFootnotes(state.headNotes || []);
            state.headNotes = [];
            state.fragment = null; state.tbody = null;
            if (state.fragmentCount > 0) { state.fragmentCount--; }
          }

          // Есть ли на листе содержимое, кроме этого фрагмента таблицы: шапка не влезла в
          // остаток занятого листа — таблицу можно перенести целиком на новый лист. Пустые
          // оболочки-контейнеры высоты не дают, поэтому чистый лист честно считается пустым.
          function sheetHasOtherContent(state) {
            var table = state.fragment, parent = table && table.parentNode;
            if (!parent) { return false; }
            var next = table.nextSibling;
            parent.removeChild(table);
            var other = main.getBoundingClientRect().height > 0.5;
            parent.insertBefore(table, next);
            return other;
          }

          // Строк таблицы ещё нет: только в этом состоянии шапку можно снять и разложить её
          // строки как строки тела (tallHeader). Иначе сброс next/start повторил бы уже
          // размещённые строки (у вложенной таблицы next переживает сегменты внешней строки).
          function headerIsFresh(ctx) {
            return !ctx.tall && ctx.next === ctx.model.headCount && ctx.start === ctx.model.headCount;
          }

          // Реальная проверка «поместится ли шапка на ПУСТОМ листе»: временно отсоединяем всё,
          // чего на свежем сегменте не было бы — прежние блоки листа, соседние ячейки/строки,
          // текст ячеек и чужие сноски, — оставляя только путь от content до нашего фрагмента,
          // повторяемые шапки/сетку таблиц-предков и СОБСТВЕННЫЕ сноски шапки (state.headNotes).
          // Отсоединение, а не display:none: иначе прежние соседи остаются :first-child и
          // CSS-правило margin-top:0 для первого блока листа сработало бы не так, как на свежем
          // листе. Размер считает сам браузер (со схлопыванием отступов), поэтому прогноз
          // совпадает с настоящим fits() на новом листе. Восстановление — в finally.
          function freshSheetFits(table, keepNotes) {
            if (!table) { return true; }
            var removed = [];
            function detach(node) {
              if (!node || !node.parentNode) { return; }
              removed.push({ node: node, parent: node.parentNode, next: node.nextSibling });
              node.parentNode.removeChild(node);
            }
            function keepNote(li) {
              return !!keepNotes && keepNotes(li);
            }
            try {
              var path = [], p = table;
              while (p && p !== content) { path.push(p); p = p.parentNode; }
              for (var i = path.length - 1; i >= 0; i--) {
                var node = path[i], parent = node.parentNode;
                if (!parent) { continue; }
                for (var c = parent.firstChild; c; ) {
                  var next = c.nextSibling;
                  if (c !== node) {
                    if (c.nodeType === 3) {
                      if (c.textContent.replace(/\s+/g, '') !== '') { detach(c); }
                    } else if (c.nodeType === 1) {
                      if (parent.tagName === 'TABLE' && (c.tagName === 'THEAD' || c.tagName === 'COLGROUP')) {
                        // шапка и сетка таблицы-предка повторяются на каждом фрагменте — остаются
                      } else if ((' ' + (c.className || '') + ' ').indexOf(' fnarea ') >= 0) {
                        // Сноски: на свежем листе остаются только собственные сноски шапки — и
                        // целиком со всем поддеревом (в сноске бывают вложенные списки и блоки).
                        // Берём только верхние li списка .fnarea > ol, а не всех li-потомков:
                        // вложенные li внутри оставленной сноски отсоединять нельзя.
                        var ol = null, oi;
                        for (oi = 0; oi < c.children.length; oi++) {
                          if (c.children[oi].tagName === 'OL') { ol = c.children[oi]; break; }
                        }
                        var notes = ol ? ol.children : [], kept = 0, q;
                        // Обходим с конца: notes — живая HTMLCollection, detach сдвигает следующие узлы.
                        for (q = notes.length - 1; q >= 0; q--) {
                          if (notes[q].tagName !== 'LI') { continue; }
                          if (keepNote(notes[q])) { kept++; } else { detach(notes[q]); }
                        }
                        if (!kept) { detach(c); }
                      } else {
                        detach(c);
                      }
                    }
                  }
                  c = next;
                }
              }
              return content.scrollHeight <= content.clientHeight + 0.5;
            } finally {
              for (var j = removed.length - 1; j >= 0; j--) {
                var r = removed[j];
                r.parent.insertBefore(r.node, r.next && r.next.parentNode === r.parent ? r.next : null);
              }
            }
          }
          function headerFitsSheet(state) {
            return freshSheetFits(state.fragment, function (li) { return state.headNotes.indexOf(li) >= 0; });
          }

          // Шапка вложенной таблицы вместе с первыми строками тела на ПУСТОМ листе: временно
          // добавляем строки в tbody и меряем той же отсоединённой раскладкой, что и шапку;
          // после замера обязательно убираем и строки, и их сноски. Нужно, чтобы таблица
          // переносилась целиком с шапкой, а не резала первую строку из-за занятого остатка.
          function headerWithRowsFitsSheet(ctx, toExclusive) {
            var rows = [], notes = [], r, i;
            try {
              for (r = ctx.next; r < toExclusive; r++) {
                var tr = tableRow(ctx, r);
                ctx.tbody.appendChild(tr);
                rows.push(tr);
                var rn = addFootnotes(tr);
                for (i = 0; i < rn.length; i++) { notes.push(rn[i]); }
              }
              var keep = (ctx.headNotes || []).concat(notes);
              return freshSheetFits(ctx.fragment, function (li) { return keep.indexOf(li) >= 0; });
            } finally {
              removeFootnotes(notes);
              for (i = rows.length - 1; i >= 0; i--) {
                if (rows[i].parentNode === ctx.tbody) { ctx.tbody.removeChild(rows[i]); }
              }
            }
          }

          // Не делить первую строку/группу строк вложенной таблицы, если шапка с ней
          // помещается на следующем (пустом) листе: убираем пустой фрагмент-шапку и отдаём
          // ход внешнему драйверу, который откроет новый лист. Одна попытка переноса на
          // таблицу, чтобы неточная оценка не зациклила раскладку.
          function moveFirstRowsToFreshSheet(ctx, toExclusive) {
            if (!ctx.isNested || ctx.tallHeader || !ctx.model.thead || ctx.firstRowMoved ||
                ctx.tbody.rows.length > 0 || !headerIsFresh(ctx)) { return false; }
            if (!headerWithRowsFitsSheet(ctx, toExclusive)) { return false; }
            dropEmptyTableFragment(ctx);
            ctx.firstRowMoved = true;
            return true;
          }

          // Закрывает текущий фрагмент и начинает новый лист с новым фрагментом.
          function breakTableFragment(state) {
            if (!state.fragment) { return; }
            if (state.tbody.rows.length === 0) { dropEmptyTableFragment(state); }
            else { finalizeTableFragment(state, state.next); }
            nextSheet();
            startTableFragment(state);
          }

          // Оболочка сегмента строки r: пустые ячейки всех её колонок (colspan сохранён, rowspan снят).
          // Ячейки идут в порядке колонок, как в tableRow: собственные и оболочки-продолжения
          // колонок, занятых rowspan'ом сверху. Собственные оболочки собраны в row.__pagedCells[k]
          // в порядке model.rows[r].cells — тот же k, что у rests[k].
          function splitRowShell(state, r) {
            var model = state.model, row = document.createElement('tr');
            var src = model.rows[r].tr, c;
            row.__pagedRow = r;
            row.__pagedSegment = r;
            row.__pagedCells = [];
            for (var a = 0; a < src.attributes.length; a++) { row.setAttribute(src.attributes[a].name, src.attributes[a].value); }
            var own = model.rows[r].cells, seen = {};
            for (c = 0; c < model.cols; c++) {
              var rec = model.grid[r][c];
              if (!rec) { continue; }
              var key = rec.row + ':' + rec.col;
              if (seen[key]) { continue; }
              seen[key] = true;
              var cell = rec.el.cloneNode(false);
              cell.removeAttribute('rowspan');
              cell.removeAttribute('id');
              cell.__pagedRec = rec.row === r ? rec : null;
              cell.__pagedSpan = rec;
              cell.__pagedBaseClass = cell.className;
              if (rec.row === r) { row.__pagedCells[own.indexOf(rec)] = cell; }
              else { cell.setAttribute('data-paged-cont', 'cell'); }
              row.appendChild(cell);
            }
            return row;
          }

          // Переносит содержимое части ячейки (cutAt) в готовую оболочку без вложенного <td>:
          // оболочка уже несёт атрибуты исходной ячейки, класс cont переносится на неё.
          function fillCellShell(cell, part) {
            cell.innerHTML = '';
            if (cell.__pagedBaseClass) { cell.className = cell.__pagedBaseClass; } else { cell.removeAttribute('class'); }
            if (part.classList && part.classList.contains('cont')) { cell.classList.add('cont'); }
            while (part.firstChild) { cell.appendChild(part.firstChild); }
          }

          // Подбирает максимальный префикс ячейки src в оболочке cell с учётом сносок:
          // -1 — ячейка помещается целиком, 0 — не помещается ни один префикс, иначе длина
          // помещающегося префикса. Пробные сноски после каждой примерки убираются.
          function cutCellToFit(cell, src) {
            fillCellShell(cell, src.cloneNode(true));
            var whole = addFootnotes(cell);
            if (fits()) { removeFootnotes(whole); return -1; }
            removeFootnotes(whole);
            var cuts = cutOffsets(src), best = 0;
            if (cuts.length) {
              var lo = 1, hi = cuts.length;
              while (lo <= hi) {
                var mid = (lo + hi) >> 1;
                fillCellShell(cell, cutAt(src, cuts[mid - 1], true));
                var trial = addFootnotes(cell);
                var ok = fits();
                removeFootnotes(trial);
                if (ok) { best = mid; lo = mid + 1; } else { hi = mid - 1; }
              }
            }
            return best > 0 ? cuts[best - 1] : 0;
          }

          // Кладёт в оболочку cell максимальный помещающийся префикс src и возвращает остаток
          // (null — ячейка поместилась целиком или поставлена последней мерой). Нет точек разреза
          // или даже первый кусок не влезает — ячейка ставится целиком, лист увеличивается,
          // пишется диагностика; уже поставленные сегменты строки не повторяются.
          function restFor(cell, src) {
            var offset = cutCellToFit(cell, src);
            if (offset < 0) {
              fillCellShell(cell, src.cloneNode(true));
              addFootnotes(cell);
              return null;
            }
            if (offset > 0) {
              fillCellShell(cell, cutAt(src, offset, true));
              addFootnotes(cell);
              return cutAt(src, offset, false);
            }
            fillCellShell(cell, src.cloneNode(true));
            addFootnotes(cell);
            growSheetToContent();
            warnLayout('enlarged', src);
            return null;
          }

          // Смещения для одиночного текстового узла (смешанное содержимое ячейки): концы слов,
          // а если слово одно — между символами. Для элементов-блоков работает cutOffsets.
          function textOffsets(text) {
            var out = [], i, re = /\s+/g, m;
            while ((m = re.exec(text))) {
              if (m.index > 0 && re.lastIndex < text.length) { out.push(re.lastIndex); }
            }
            if (!out.length) { for (i = 1; i < text.length; i++) { out.push(i); } }
            return out;
          }

          // Ячейка с вложенной таблицей — упорядоченный поток: блоки/текст до таблицы, сама
          // таблица, затем следующие братья (в том числе внутри обёрток note/li/div). Кадры
          // потока хранят текущий источник и индекс следующего ребёнка; el — живая оболочка
          // этого кадра на текущем сегменте. Между сегментами кадры пересоздаются по цепочке
          // предков, поэтому форматирование обёрток сохраняется на каждом листе.
          function streamBindFrames(stream, cell) {
            for (var i = 0; i < stream.frames.length; i++) { stream.frames[i].el = null; }
            stream.frames[0].el = cell;
            for (i = 1; i < stream.frames.length; i++) {
              var f = stream.frames[i], p = stream.frames[i - 1];
              var w = shallow(f.node, f);
              p.el.appendChild(w);
              f.el = w;
            }
          }

          function placeStreamText(frame, child) {
            var host = frame.el, text = child.data, cuts = textOffsets(text), i, best = 0;
            host.appendChild(document.createTextNode(text));
            if (fits()) {
              frame.index++;
              frame.retryNode = null;
              return 'placed';
            }
            host.removeChild(host.lastChild);
            var lo = 1, hi = cuts.length;
            while (lo <= hi) {
              var mid = (lo + hi) >> 1;
              host.appendChild(document.createTextNode(text.slice(0, cuts[mid - 1])));
              var ok = fits();
              host.removeChild(host.lastChild);
              if (ok) { best = mid; lo = mid + 1; } else { hi = mid - 1; }
            }
            if (best > 0) {
              host.appendChild(document.createTextNode(text.slice(0, cuts[best - 1])));
              var tail = text.slice(cuts[best - 1]);
              if (tail) { frame.node.replaceChild(document.createTextNode(tail), child); }
              else { frame.index++; }
              frame.retryNode = null;
              return 'placed';
            }
            if (frame.retryNode !== child) {
              frame.retryNode = child;
              return 'more';
            }
            host.appendChild(document.createTextNode(text));
            growSheetToContent();
            warnLayout('enlarged', frame.node);
            frame.index++;
            frame.retryNode = null;
            return 'placed';
          }

          function placeStreamElement(frame, child) {
            var host = frame.el, i, best = 0;
            var clone = child.cloneNode(true);
            host.appendChild(clone);
            var notes = addFootnotes(clone);
            if (fits()) {
              noteIds(clone, sheets.length);
              frame.index++;
              frame.retryNode = null;
              return 'placed';
            }
            removeFootnotes(notes);
            host.removeChild(clone);
            if (splittable(child)) {
              var cuts = cutOffsets(child);
              var lo = 1, hi = cuts.length;
              while (lo <= hi) {
                var mid = (lo + hi) >> 1;
                var part = cutAt(child, cuts[mid - 1], true);
                host.appendChild(part);
                var pn = addFootnotes(part);
                var ok = fits();
                removeFootnotes(pn);
                host.removeChild(part);
                if (ok) { best = mid; lo = mid + 1; } else { hi = mid - 1; }
              }
              if (best > 0) {
                var head = cutAt(child, cuts[best - 1], true);
                host.appendChild(head);
                addFootnotes(head);
                noteIds(head, sheets.length);
                var rest = cutAt(child, cuts[best - 1], false);
                if (rest) { frame.node.replaceChild(rest, child); }
                else { frame.index++; }
                frame.retryNode = null;
                return 'placed';
              }
            }
            if (frame.retryNode !== child) {
              var fresh = false;
              if (!splittable(child)) {
                // Неделимый блок: если он целиком помещается на пустом листе (с учётом обёрток
                // и шапок предков), просим новый сегмент, а не увеличиваем текущий лист.
                var probe = child.cloneNode(true);
                host.appendChild(probe);
                var probeNotes = addFootnotes(probe);
                fresh = freshSheetFits(probe, function (li) { return probeNotes.indexOf(li) >= 0; });
                removeFootnotes(probeNotes);
                host.removeChild(probe);
              }
              if (splittable(child) || fresh) {
                frame.retryNode = child;
                return 'more';
              }
            }
            var whole = child.cloneNode(true);
            host.appendChild(whole);
            addFootnotes(whole);
            noteIds(whole, sheets.length);
            growSheetToContent();
            warnLayout('enlarged', child);
            frame.index++;
            frame.retryNode = null;
            return 'placed';
          }

          // Наполняет текущую (пустую) оболочку ячейки очередным сегментом потока. Вложенная
          // таблица измеряется, пока её клон присоединён к своему месту в обёртке: ширины
          // колонок и геометрия считаются по фактической ширине ячейки, а не у detached-узла.
          // Возврат управления наружу — когда таблица или блок просят новый сегмент листа.
          function fillCellStream(state, cell, k) {
            var stream = state.streams[k];
            streamBindFrames(stream, cell);
            for (;;) {
              if (state.nested[k]) {
                var hostFrame = stream.frames[stream.frames.length - 1];
                var nestedDone = placeNestedTable(state, hostFrame.el, k);
                if (!nestedDone) { return false; }
                continue;
              }
              var frames = stream.frames;
              if (!frames.length) {
                state.streams[k] = null;
                return true;
              }
              var frame = frames[frames.length - 1];
              if (frame.index >= frame.node.childNodes.length) {
                frames.pop();
                if (frame.node.nodeType === 1 && frame.node.tagName === 'LI' && frames.length) {
                  frames[frames.length - 1].done++;
                }
                continue;
              }
              var child = frame.node.childNodes[frame.index];
              if (child.nodeType === 3) {
                if (placeStreamText(frame, child) === 'more') { return false; }
                continue;
              }
              if (child.nodeType !== 1) {
                frame.index++;
                continue;
              }
              if (child.tagName === 'TABLE') {
                frame.index++;
                frame.retryNode = null;
                var measured = child.cloneNode(true);
                frame.el.appendChild(measured);
                var ctx = tableBegin(measured);
                frame.el.removeChild(measured);
                ctx.isNested = true;
                state.nested[k] = ctx;
                if (!placeNestedTable(state, frame.el, k)) { return false; }
                continue;
              }
              if (child.querySelector('table')) {
                frame.index++;
                frame.retryNode = null;
                if (!frame.anchored) {
                  noteOwnId(child, sheets.length);
                  frame.anchored = true;
                }
                var w = shallow(child, { done: 0 });
                frame.el.appendChild(w);
                frames.push({ node: child, index: 0, el: w, done: 0, anchored: true, retryNode: null });
                continue;
              }
              if (placeStreamElement(frame, child) === 'more') { return false; }
            }
          }

          // Строка r не помещается штатно: делим её содержимое на сегменты по страницам.
          // В каждом сегменте у каждой ячейки — максимальный префикс, помещающийся в остаток
          // листа (restFor); высоту сегмента задаёт самая высокая ячейка, остальные получают
          // продолжение на следующем. Если ячейка неделима/не влезает и после нарезки — она
          // ставится целиком, лист увеличивается, пишется диагностика. Вложенная таблица ячейки
          // (первый её блок) идёт драйвером tableBegin/tableNextFragment.
          // Верхнеуровневая таблица сама переходит на следующие листы (finalize, nextSheet,
          // startTableFragment) и возвращает false. Вложенная (state.isNested) ставит только
          // ОДИН сегмент в текущий фрагмент и возвращает true, если остался остаток: новый лист
          // и новую ячейку внешней строки может дать только внешний драйвер; остаток хранится
          // в state.tall и продолжается следующим вызовом tableNextFragment.
          function placeTallTableRow(state, r) {
            var model = state.model, recs = model.rows[r].cells, i;
            var previous = state.tall && state.tall.row === r ? state.tall.rests : null;
            var rests = previous || [];
            if (!previous) {
              for (i = 0; i < recs.length; i++) { rests.push(recs[i].el); }
            }
            var segment = 0;
            while (true) {
              if (segment > 0) {
                finalizeTableFragment(state, state.next);
                nextSheet();
                startTableFragment(state);
              }
              var row = splitRowShell(state, r);
              state.tbody.appendChild(row);
              var wrote = 0;
              // Ячейки, в остатке которых есть ссылки на сноски, — первыми: сноска добавляет
              // высоту внизу листа, и высокая соседняя ячейка должна подбирать префикс уже с
              // её учётом (иначе короткий хвост со сноской уходит в последнюю меру).
              var order = [], first = {}, oi, oj;
              for (oi = 0; oi < rests.length; oi++) {
                var hasNote = !!(rests[oi] && rests[oi].querySelector('a.fn-ref'));
                var pending = state.nested[oi];
                if (pending && pending.src && pending.src.querySelector('a.fn-ref')) { hasNote = true; }
                if (hasNote) { first[oi] = true; order.push(oi); }
              }
              for (oj = 0; oj < rests.length; oj++) { if (!first[oj]) { order.push(oj); } }
              for (var ord = 0; ord < order.length; ord++) {
                var k = order[ord];
                var cell = row.__pagedCells[k];
                if (state.streams[k]) {
                  // Ячейка уже разбирается как упорядоченный поток: продолжаем с того места,
                  // где остановились (ожидающая вложенная таблица, её хвост или новый блок).
                  if (fillCellStream(state, cell, k)) { rests[k] = null; }
                  wrote++;
                  continue;
                }
                if (state.nested[k]) {
                  placeNestedTable(state, cell, k);
                  wrote++;
                  continue;
                }
                var src = rests[k];
                if (!src) { continue; }
                if (src.querySelector('table')) {
                  // Содержимое с вложенной таблицей разбираем по детям в порядке документа:
                  // префикс, таблица, её следующие братья; обёртки сохраняются кадрами потока.
                  state.streams[k] = { frames: [{ node: src.cloneNode(true), index: 0, el: null,
                    done: 0, anchored: false, retryNode: null }] };
                  if (fillCellStream(state, cell, k)) { rests[k] = null; }
                  wrote++;
                  continue;
                }
                rests[k] = restFor(cell, src);
                wrote++;
              }
              if (wrote === 0) { break; }
              noteTableStart(state);
              noteIds(row, sheets.length);
              markBlockStart();
              placed++;
              var left = 0;
              for (i = 0; i < rests.length; i++) { if (rests[i] || state.nested[i] || state.streams[i]) { left++; } }
              if (left === 0) {
                // Сегменты — одна логическая строка r: finalize не должен пересчитывать их
                // rowspan. Последнему сегменту возвращаем исходные охваты (свои rowspan и
                // продолжения сверху).
                var trs = Array.prototype.slice.call(state.tbody.rows), segments = [];
                for (i = 0; i < trs.length; i++) {
                  if (trs[i].__pagedSegment !== r) { continue; }
                  segments.push(trs[i]);
                  for (var ci = 0; ci < trs[i].children.length; ci++) {
                    trs[i].children[ci].__pagedRec = null; // finalize не трогает rowspan сегментов
                  }
                }
                var last = segments[segments.length - 1];
                if (last) {
                  for (i = 0; i < last.children.length; i++) {
                    var sc = last.children[i].__pagedSpan;
                    if (!sc) { continue; }
                    var span = sc.row === r ? sc.rowSpan : Math.min(sc.row + sc.rowSpan, model.rows.length) - r;
                    if (span > 1) { last.children[i].setAttribute('rowspan', String(span)); }
                  }
                }
                state.tall = null;
                return false;
              }
              if (state.isNested) {
                // Остаток поедет в следующий сегмент внешней строки (новая ячейка на новом листе).
                state.tall = { row: r, rests: rests };
                return true;
              }
              segment++;
            }
            state.tall = null;
            return false;
          }

          // Начало таблицы: модель, ширины, состояние. Ничего не ставит на лист.
          function tableBegin(table) {
            var model = buildTableGrid(table);
            return { src: table, model: model, widths: tableColumnWidths(table, model),
                     next: model.headCount, start: model.headCount,
                     fragment: null, tbody: null, fragmentCount: 0, headNotes: [], anchored: false,
                     nested: {}, streams: {}, isNested: false, hostEl: null, tallHeader: false,
                     headerMoved: false, firstRowMoved: false, tall: null };
          }

          // Продолжает таблицу на ТЕКУЩЕМ листе (фрагмент открывает startTableFragment):
          // ставит строки, при заполнении листа сам зовёт breakTableFragment (закрыть фрагмент,
          // nextSheet, новый фрагмент) и продолжает. Возвращает true только для вложенной
          // таблицы (ctx.isNested): её фрагмент заполнился, нужен новый сегмент внешней строки;
          // верхнеуровневая таблица доходит до конца и возвращает false. hostEl — куда ставить
          // фрагмент (ячейка для вложенной таблицы; null — обычный host()).
          function tableNextFragment(ctx, hostEl) {
            ctx.hostEl = hostEl || null;
            if (!ctx.fragment) { startTableFragment(ctx); }
            // Шапка не влезла в остаток листа. Если лист уже занят другим содержимым — таблица
            // целиком переезжает на новый лист (шапка не режется). Если и на пустом листе шапка
            // не помещается — её нельзя физически повторить целиком: снимаем thead и раскладываем
            // её строки общим ходом (placeTallTableRow), повтор отключаем, факт — в диагностике.
            for (;;) {
              if (ctx.tallHeader || !ctx.model.thead || ctx.tbody.rows.length > 0 || fits()) { break; }
              if (ctx.isNested) {
                // Строк ещё нет, а шапка не помещается в остаток листа. Если она не помещается
                // и на пустом листе (с учётом отступов и шапок предков) — её нельзя повторить
                // целиком: сразу header-split, без пустого сегмента внешней строки. Если же
                // пустой лист её вмещает — это занятый остаток: убираем пустой фрагмент (одна
                // шапка) и возвращаем ход внешней строке — её новый сегмент начнётся с нового
                // листа, там шапка снова проверяется и, если уместится, повторяется. Сосед,
                // занявший остаток листа, уступает место сам (его префикс уменьшается с каждым
                // сегментом), поэтому вмещающуюся шапку не делим. Уже размещённые строки
                // (headerIsFresh === false) не сбрасываются никогда.
                if (headerIsFresh(ctx) && !headerFitsSheet(ctx)) { break; }
                dropEmptyTableFragment(ctx);
                return true;
              }
              if (ctx.headerMoved || !sheetHasOtherContent(ctx)) { break; }
              ctx.headerMoved = true;
              breakTableFragment(ctx); // сам уберёт пустой фрагмент и откроет новый лист с шапкой
            }
            if (!ctx.tallHeader && ctx.model.thead && ctx.tbody.rows.length === 0 && !fits() && headerIsFresh(ctx)) {
              var onlyHead = ctx.fragment.querySelector(':scope > thead');
              if (onlyHead) { onlyHead.parentNode.removeChild(onlyHead); }
              removeFootnotes(ctx.headNotes || []);
              ctx.headNotes = [];
              ctx.tallHeader = true;
              ctx.next = 0;
              ctx.start = 0;
              warnLayout('header-split', ctx.model.thead);
            }
            while (ctx.next < ctx.model.rows.length) {
              if (ctx.tall) {
                // Продолжение высокой строки вложенной таблицы в новом фрагменте/ячейке.
                if (placeTallTableRow(ctx, ctx.next)) {
                  finalizeTableFragment(ctx, ctx.next);
                  return true;
                }
                ctx.tall = null;
                ctx.next++;
                continue;
              }
              var r = ctx.next, g = ctx.model.groups[ctx.model.groupOf[r]];
              var groupStart = g.start === r && g.end > r + 1;
              var sheetBusy = ctx.tbody.rows.length > 0 || (!ctx.isNested && placed > 0);
              if (groupStart) {
                if (appendTableRows(ctx, g.end)) { ctx.next = g.end; continue; }
                if (sheetBusy) {
                  if (ctx.isNested) { finalizeTableFragment(ctx, ctx.next); return true; }
                  breakTableFragment(ctx); continue; // breakTableFragment сам открывает новый лист и фрагмент
                }
                if (moveFirstRowsToFreshSheet(ctx, g.end)) { return true; }
              }
              if (appendTableRows(ctx, r + 1)) { ctx.next = r + 1; continue; }
              if (sheetBusy) {
                if (ctx.isNested) { finalizeTableFragment(ctx, ctx.next); return true; }
                breakTableFragment(ctx); continue;
              }
              if (moveFirstRowsToFreshSheet(ctx, r + 1)) { return true; }
              if (ctx.isNested) {
                if (placeTallTableRow(ctx, r)) {
                  finalizeTableFragment(ctx, ctx.next);
                  return true;
                }
                ctx.next = r + 1;
                continue;
              }
              placeTallTableRow(ctx, r);
              ctx.next = r + 1;
            }
            finalizeTableFragment(ctx, ctx.next);
            return false;
          }

          // Вложенная таблица в ячейке — тот же драйвер с hostEl = ячейка. Контекст хранится в
          // state.nested[k] и переживает сегменты внешней строки. true — вложенная таблица
          // закончилась (state.nested[k] очищен); false — её фрагмент заполнил лист, внешняя
          // строка должна продолжиться новым сегментом. host()/placed внешнего листа драйвер
          // вложенной таблицы не использует: sheetBusy для неё — только её ctx.tbody.rows.
          function placeNestedTable(state, cellEl, k) {
            var inner = state.nested[k];
            if (!inner) { return true; }
            if (!inner.model.rows.length || inner.model.cols === 0) {
              cellEl.appendChild(inner.src.cloneNode(true));
              state.nested[k] = null;
              return true;
            }
            inner.fragment = null;
            inner.tbody = null;
            var more = tableNextFragment(inner, cellEl);
            if (more) { return false; }
            state.nested[k] = null;
            return true;
          }

          // Фрагментация таблицы по строкам. Группа строк, связанная rowspan, переносится на
          // новый лист целиком, если там помещается; иначе — разрыв с ячейками-продолжениями.
          // Строка, не влезающая в пустой лист, делится по содержимому ячеек (placeTallTableRow).
          function placeTable(node) {
            var ctx = tableBegin(node);
            if (!ctx.model.rows.length || ctx.model.cols === 0 || ctx.next >= ctx.model.rows.length) { placeOversized(node); return; }
            tableNextFragment(ctx, null);
          }

          // Пробует поставить блок с ужатыми картинками на лист целиком. Если даже после ужатия по полной
          // области поля и строки вокруг дают перелив, уменьшает картинку по фактическому переливу и пробует снова.
          // Возвращает null, если блок поставлен, иначе — последнюю уменьшенную копию для дальнейшей нарезки.
          function tryPlaceFitted(node, parent) {
            for (var tries = 0; tries < 8; tries++) {
              var fit = node.cloneNode(true);
              parent.appendChild(fit);
              var notes = addFootnotes(fit);
              if (fits()) { placed++; markBlockStart(); noteIds(fit, sheets.length); return null; }
              var over = content.scrollHeight - content.clientHeight;
              var available = content.clientHeight - over - 1;
              var smaller = fit;
              // Если перелив не убрать ужатием до разумного размера (длинный текст, несколько
              // картинок), оставляем текущую копию и уходим в нарезку/последнюю меру с диагностикой.
              if (over > 0 && available >= MIN_FIT_IMAGE) {
                smaller = fitImages(fit, content.clientWidth, available);
              }
              removeFootnotes(notes);
              parent.removeChild(fit);
              if (smaller === fit) { return node; }
              node = smaller;
            }
            return node;
          }

          function place(node) {
            if (node.nodeType === 3) {
              if (node.textContent.trim() !== '') { host().appendChild(node.cloneNode(true)); markBlockStart(); }
              return;
            }
            if (node.nodeType !== 1) { return; }
            var tag = node.tagName;
            if (placed > 0 && breaksBefore(node)) { nextSheet(); }
            var clone = node.cloneNode(true);
            var parent = host();
            parent.appendChild(clone);
            var notes = addFootnotes(clone);
            if (fits()) { placed++; markBlockStart(); noteIds(clone, sheets.length); return; }
            removeFootnotes(notes);
            parent.removeChild(clone);

            if (tag === 'TABLE') { placeTable(node); return; }

            if (CONTAINERS.test(tag) && hasBlockChild(node)) {
              var entry = { src: node, el: null, done: 0 };
              var w = shallow(node, entry);
              parent.appendChild(w);
              entry.el = w;
              stack.push(entry);
              noteOwnId(node, sheets.length); // обёртка без id — но цель ссылки/оглавления начинается здесь
              placeKids(node, entry);
              stack.pop();
              return;
            }

            // Слишком большая картинка / блок с ней ужимается по полезной области (ширина и высота);
            // дальше режем уже уменьшенную копию, чтобы стили не потерялись в cutAt.
            var fitted = fitImages(node, content.clientWidth, content.clientHeight);
            if (fitted !== node) {
              node = fitted;
              if (placed > 0) {
                var fit = node.cloneNode(true);
                parent.appendChild(fit);
                var fitNotes = addFootnotes(fit);
                if (fits()) { placed++; markBlockStart(); noteIds(fit, sheets.length); return; }
                removeFootnotes(fitNotes);
                parent.removeChild(fit);
                nextSheet();
                parent = host();
              }
              var remained = tryPlaceFitted(node, parent);
              if (remained === null) { return; }
              node = remained;
            }

            // Любой текстовый блок не обрезается краем листа: часть — на этом листе, остаток — на следующих.
            if (splittable(node)) {
              var rest = placeHead(node);
              while (rest) {
                if (rest === node && placed === 0) { placeOversized(node); break; } // даже первая единица не влезает в пустой лист
                if (rest === node) {
                  // В остаток листа не влезло ничего — на новый лист. Там блок может поместиться целиком
                  // (placeHead не режет, если в остаток влезло меньше minUnits), поэтому сначала пробуем весь.
                  nextSheet();
                  var freshWhole = rest.cloneNode(true);
                  host().appendChild(freshWhole);
                  var freshNotes = addFootnotes(freshWhole);
                  if (fits()) { placed++; markBlockStart(); noteIds(freshWhole, sheets.length); break; }
                  removeFootnotes(freshNotes);
                  host().removeChild(freshWhole);
                  var freshMore = placeHead(rest);
                  if (freshMore === rest) { placeOversized(rest); break; }
                  rest = freshMore;
                  continue;
                }
                nextSheet();
                var whole = rest.cloneNode(true);
                host().appendChild(whole);
                var wholeNotes = addFootnotes(whole);
                if (fits()) { placed++; markBlockStart(); noteIds(whole, sheets.length); break; }
                removeFootnotes(wholeNotes);
                host().removeChild(whole);
                var more = placeHead(rest);
                if (more === rest) { placeOversized(rest); break; }                // на пустом листе не влезает и единица
                rest = more;
              }
              return;
            }

            if (placed > 0) { nextSheet(); }
            var single = node.cloneNode(true);
            parent = host();
            parent.appendChild(single);
            var singleNotes = addFootnotes(single);
            if (fits()) { placed++; markBlockStart(); noteIds(single, sheets.length); return; }
            removeFootnotes(singleNotes);
            parent.removeChild(single);
            placeOversized(node); // не помещается даже на пустом листе и неделим
          }

          // Заголовок не остаётся один внизу листа — переносится вместе с началом следующего блока (и внутри разделов, списков, заметок).
          function keepsWithNext(heading, next) {
            var test;
            if (splittable(next)) {
              var cuts = cutOffsets(next);
              test = cutAt(next, cuts[Math.min(cuts.length, 12) - 1], true);
            } else {
              test = next.cloneNode(true);
            }
            var h = heading.cloneNode(true), p = host();
            p.appendChild(h); p.appendChild(test);
            var ok = fits();
            p.removeChild(test); p.removeChild(h);
            return ok;
          }

          function placeKids(container, entry) {
            for (var c = container.firstChild; c; c = c.nextSibling) {
              if (c.nodeType === 1 && HEADINGS.test(c.tagName) && placed > 0) {
                var next = c.nextElementSibling;
                if (next && !CONTAINERS.test(next.tagName) && !keepsWithNext(c, next)) { nextSheet(); }
              }
              place(c);
              if (entry && c.nodeType === 1) {
                if (c.tagName === 'LI') { entry.done++; }
              }
            }
          }

          // Верхний уровень: блоки srcMain нумеруются (индекс элемента), для каждого запоминаем фактические страницы
          // начала (markBlockStart) и конца; startIndex > 0 — инкрементальная перераскладка хвоста с этого блока.
          function placeWithHeadings(container, startIndex) {
            var start = startIndex || 0, idx = -1;
            for (var c = container.firstChild; c; c = c.nextSibling) {
              if (c.nodeType === 1) {
                idx++;
                if (idx < start) { continue; }
              } else if (c.nodeType === 3) {
                if (c.textContent.trim() === '') { continue; }
                if (start > 0 && idx + 1 <= start) { continue; } // текст перед переразлагаемым блоком остаётся в префиксе
                currentTop = -1;
                place(c);
                if (idx < 0) { topLeadingText = true; }
                else { blockEndPage[idx] = sheets.length; }
                continue;
              } else { continue; }
              if (HEADINGS.test(c.tagName) && placed > 0) {
                var next = c.nextElementSibling;
                if (next && !CONTAINERS.test(next.tagName) && !keepsWithNext(c, next)) { nextSheet(); }
              }
              currentTop = idx;
              place(c);
              currentTop = -1;
              blockEndPage[idx] = sheets.length;
            }
          }

          // Подстановка полей колонтитула: {page}, {pages}, {title}, {date}.
          function substitute(text, page, total) {
            return (text || '').replace(/\{page\}/g, page).replace(/\{pages\}/g, total)
              .replace(/\{title\}/g, CONFIG.title).replace(/\{date\}/g, CONFIG.date);
          }

          function mirror(align) { return align === 'left' ? 'right' : align === 'right' ? 'left' : align; }

          // Колонтитул листа: текст и картинка — каждый в своём месте (слева, по центру, справа), как в Word.
          // Первая страница при «не показывать колонтитулы на первой» получает свои тексты без картинок;
          // у разных чётных и нечётных страниц чётные — свои тексты и зеркальное выравнивание.
          function renderBar(bar, kind, page, total) {
            var cfg = CONFIG[kind];
            var text, image, align, imageAlign;
            if (CONFIG.firstNo && page === 1) {
              text = kind === 'header' ? CONFIG.firstHeader : CONFIG.firstFooter;
              image = null;
              align = cfg.align;
              imageAlign = cfg.imageAlign;
            } else if (CONFIG.oddEven && page % 2 === 0) {
              text = kind === 'header' ? CONFIG.evenHeader : CONFIG.evenFooter;
              image = cfg.image;
              align = mirror(cfg.align);
              imageAlign = mirror(cfg.imageAlign);
            } else {
              text = cfg.text;
              image = cfg.image;
              align = cfg.align;
              imageAlign = cfg.imageAlign;
            }

            bar.innerHTML = '';
            text = substitute(text, page, total);
            if (!text && !image) { return; }
            var made = {};
            var names = ['left', 'center', 'right'];
            for (var i = 0; i < names.length; i++) {
              var slot = document.createElement('span');
              slot.className = 'slot ' + names[i];
              made[names[i]] = slot;
              bar.appendChild(slot);
            }

            if (image) {
              var img = document.createElement('img');
              img.src = image;
              img.style.height = (cfg.imageHeight || 10) + 'mm';
              made[imageAlign].appendChild(img);
            }

            if (text) {
              made[align].appendChild(document.createTextNode(text));
            }
          }

          // Номера страниц в оглавлении: слева название, справа номер листа, где начинается глава (как поле TOC в Word).
          function fillTocPages() {
            var entries = pagesEl.querySelectorAll('.toc li');
            for (var i = 0; i < entries.length; i++) {
              var a = entries[i].querySelector('a.text');
              var pageEl = entries[i].querySelector('.page');
              if (!a || !pageEl) { continue; }
              var href = a.getAttribute('href') || '';
              var id = href.charAt(0) === '#' ? href.slice(1) : '';
              pageEl.textContent = id && (id in anchorPages) ? String(anchorPages[id]) : '';
            }
          }

          function fill() {
            var total = sheets.length;
            for (var i = 0; i < sheets.length; i++) {
              renderBar(sheets[i].querySelector('.head'), 'header', i + 1, total);
              renderBar(sheets[i].querySelector('.foot'), 'footer', i + 1, total);
            }
            document.documentElement.setAttribute('data-pages', String(total));
          }

          // Верхняя видимая страница и смещение внутри неё (0..1) — по прокрутке окна и границам листов.
          // offsetTop/offsetHeight не учитывают CSS-масштаб, а прокрутка окна — учитывает: переводим в пиксели прокрутки
          // через фактически применённый zoom (иначе при zoom ≠ 1 переход к странице и восстановление позиции расходятся).
          function sheetTop(s) { return s.offsetTop * appliedZoom; }
          function sheetHeight(s) { return s.offsetHeight * appliedZoom; }
          function topPageInfo() {
            var top = window.pageYOffset + 1, best = 0, offset = 0;
            for (var i = 0; i < sheets.length; i++) {
              var s = sheets[i], y = sheetTop(s), h = sheetHeight(s);
              if (top >= y && top < y + h) { best = i; offset = (top - y) / Math.max(1, h); break; }
              if (y <= top) { best = i; offset = 0; }
            }
            return { page: best + 1, offset: offset };
          }

          // Масштаб листов: режим 'fit' — по ширине окна, чтобы не было горизонтальной прокрутки; ручной — число от 0.25 до 3.
          function applyZoom() {
            if (zoomMode === 'fit') {
              pagesEl.style.zoom = 1;
              var w = sheets.length ? sheets[0].offsetWidth : 0;
              var k = w > 0 ? Math.min(1, (document.documentElement.clientWidth - 24) / w) : 1;
              appliedZoom = k > 0.1 ? k : 0.1;
            } else {
              appliedZoom = Math.max(0.25, Math.min(3, manualZoom));
            }
            pagesEl.style.zoom = appliedZoom;
          }

          // Лист шире окна (узкая панель рядом с текстом) — пересчёт ширины нужен только в режиме 'fit'.
          function fit() { applyZoom(); }

          // Снимок верхнеуровневых блоков после раскладки: html, страница начала и признак «страница начата с чистого
          // листа именно этим блоком» — такой блок годится в точку перезапуска инкрементальной раскладки.
          function rememberSourceBlocks() {
            var sourceBlocks = [], kids = elementChildren(srcMain);
            for (var i = 0; i < kids.length; i++) {
              var page = blockPages[i] || 1, prevEnd = i > 0 ? (blockEndPage[i - 1] || 1) : 0;
              sourceBlocks.push({ html: kids[i].outerHTML, page: page, fresh: i === 0 ? !topLeadingText : page > prevEnd });
            }
            lastTopBlocks = sourceBlocks;
          }

          // Восстановление верхней видимой страницы и смещения внутри неё после раскладки.
          function restorePosition(pos) {
            var target = sheets.length ? sheets[Math.min(pos.page - 1, sheets.length - 1)] : null;
            if (target) { window.scrollTo(0, sheetTop(target) + pos.offset * sheetHeight(target)); }
          }

          // Полная раскладка: существующие .sheet уходят в пул и переиспользуются (новые создаются только при нехватке),
          // снимок блоков обновляется, позиция и масштаб сохраняются. Ручной window.ditaPaginate() идёт этим путём.
          function paginate() {
            var pos = topPageInfo();
            pagesEl.style.zoom = 1; // измерения — в натуральную величину
            appliedZoom = 1;
            sheetPool = Array.prototype.slice.call(pagesEl.querySelectorAll(':scope > .sheet'));
            for (var p = 0; p < sheetPool.length; p++) {
              if (sheetPool[p].parentNode === pagesEl) { pagesEl.removeChild(sheetPool[p]); }
            }
            poolIndex = 0;
            sheets = []; stack = []; blockPages = []; blockEndPage = []; lastTopBlocks = [];
            currentTop = -1; topLeadingText = false;
            anchorPages = {};
            extractFootnotes();
            startSheet();
            placeWithHeadings(srcMain, 0);
            fill();
            fillTocPages();
            applyZoom();
            rememberSourceBlocks();
            restorePosition(pos);
          }

          // Инкрементальная перераскладка после подмены текста: изменился ровно один верхнеуровневый блок — сохраняем
          // листы до ближайшего к нему блока, начавшего чистый лист, и раскладываем только хвост. Сноски, другое число
          // блоков, несколько правок или страница-продолжение — отказ (false) и полный пересчёт.
          function incrementalLayout(forceFrom) {
            var newBlocks = elementChildren(srcMain);
            if (!newBlocks.length || lastTopBlocks.length !== newBlocks.length) { return false; }
            // Значимый текст верхнего уровня (не блок) не входит в снимок блоков — с ним только полный пересчёт.
            for (var t = srcMain.firstChild; t; t = t.nextSibling) {
              if (t.nodeType === 3 && t.textContent.trim() !== '') { return false; }
            }
            if (srcMain.querySelector('.footnotes') || srcMain.querySelector('a.fn-ref') ||
                (footnotes && Object.keys(footnotes).length)) { return false; }
            var k = -1, diffs = 0;
            for (var i = 0; i < newBlocks.length; i++) {
              if (newBlocks[i].outerHTML !== lastTopBlocks[i].html) { diffs++; k = i; }
            }
            if (diffs > 1) { return false; }
            if (forceFrom !== undefined) {
              if (!lastTopBlocks.length || forceFrom < 0 || forceFrom >= newBlocks.length) { return false; }
              k = k < 0 ? forceFrom : Math.min(k, forceFrom); // ранний из правки и ресурса — не терять правку
            }
            if (k < 0) { return false; }
            var fromBlock = -1;
            for (var f = k; f >= 0; f--) {
              if (lastTopBlocks[f].fresh) { fromBlock = f; break; }
            }
            if (fromBlock < 0) { return false; }
            var page = lastTopBlocks[fromBlock].page;
            if (page <= 1 || page > sheets.length) { return false; }
            var keepPages = page - 1, pos = topPageInfo();
            pagesEl.style.zoom = 1; // измерения — в натуральную величину, как при полной раскладке
            appliedZoom = 1;
            // Листы после сохранённого префикса уходят в пул (и из DOM), лишние на странице не остаются.
            sheetPool = Array.prototype.slice.call(pagesEl.querySelectorAll(':scope > .sheet')).slice(keepPages);
            for (var r = 0; r < sheetPool.length; r++) {
              if (sheetPool[r].parentNode === pagesEl) { pagesEl.removeChild(sheetPool[r]); }
            }
            poolIndex = 0;
            sheets = sheets.slice(0, keepPages);
            stack = [];
            for (var b = fromBlock; b < blockPages.length; b++) { blockPages[b] = 0; blockEndPage[b] = 0; }
            if (fromBlock === 0) { topLeadingText = false; }
            // Номера страниц (оглавление/якоря) сохранённого префикса остаются, остальные пересчитаются заново.
            var keptAnchors = {};
            for (var id in anchorPages) { if (anchorPages[id] < page) { keptAnchors[id] = anchorPages[id]; } }
            anchorPages = keptAnchors;
            startSheet();
            placeWithHeadings(srcMain, fromBlock);
            fill();
            fillTocPages();
            applyZoom();
            rememberSourceBlocks();
            restorePosition(pos);
            return true;
          }

          window.addEventListener('resize', fit);

          // События картинок в #src: load/error не всплывают, но фаза захвата на предке их видит.
          srcMain.addEventListener('load', function (e) {
            if (e.target && e.target.tagName === 'IMG') { resourceChanged(e.target); }
          }, true);
          srcMain.addEventListener('error', function (e) {
            if (e.target && e.target.tagName === 'IMG') { resourceChanged(e.target); }
          }, true);
          if (document.fonts && document.fonts.addEventListener) {
            document.fonts.addEventListener('loadingdone', function () { resourceChanged(null); });
          }

          function topBlockOf(el) {
            while (el && el.parentNode !== srcMain) { el = el.parentNode; }
            if (!el || el.nodeType !== 1) { return -1; }
            return Array.prototype.indexOf.call(elementChildren(srcMain), el);
          }

          // Поздний ресурс: картинка — с её верхнеуровневого блока; шрифт/неизвестное — весь документ.
          function resourceChanged(img) {
            var k = img ? topBlockOf(img) : -1;
            if (k < 0) { invalidFrom = -2; }
            else if (invalidFrom !== -2 && (invalidFrom < 0 || k < invalidFrom)) { invalidFrom = k; }
            if (!layoutPending) { scheduleLayout(); }
          }

          // Ждём document.fonts.ready и load|error каждой ещё не готовой картинки дерева.
          // error тоже разрешает ожидание — сломанная картинка не вешает раскладку.
          function requestResources() {
            var waits = [], imgs = srcMain.querySelectorAll('img'), pending = 0;
            if (document.fonts && document.fonts.ready) { waits.push(document.fonts.ready); }
            for (var i = 0; i < imgs.length; i++) {
              if (imgs[i].complete) { continue; }
              pending++;
              waits.push(new Promise((function (img) {
                return function (resolve) {
                  function done() {
                    img.removeEventListener('load', done);
                    img.removeEventListener('error', done);
                    resolve();
                  }
                  img.addEventListener('load', done);
                  img.addEventListener('error', done);
                };
              })(imgs[i])));
            }
            if (pending > 0) { lastWaitedImages = pending; } // проход без ожидания не затирает факт ожидания
            return Promise.all(waits);
          }

          function layoutNow() {
            var from = invalidFrom;
            invalidFrom = -1;
            var hadWarnings = layoutWarnings.length > 0; // увеличенный лист мог остаться в сохранённом префиксе
            layoutWarnings = [];
            var started = performance.now();
            layoutCount++;
            if (from === -2 || hadWarnings || !incrementalLayout(from >= 0 ? from : undefined)) {
              paginate();
            }
            lastLayoutMs = Math.round(performance.now() - started);
          }

          // Один проход: дождаться ресурсов, затем разложить. Пока ждём, новые события только
          // обновляют invalidFrom (и, если нужно, ждут уже все незагруженные картинки) — это и есть
          // объединение: сколько бы событий ни пришло до раскладки, проход будет один.
          function scheduleLayout() {
            layoutPending = true;
            var generation = ++layoutWait;
            requestResources().then(function () {
              if (generation !== layoutWait) { return; } // более новый ditaSetContent отменил этот проход
              layoutPending = false;
              layoutNow();
              if (invalidFrom !== -1) { scheduleLayout(); }
            });
          }

          window.ditaLayoutReport = function () {
            return { layouts: layoutCount, lastMs: lastLayoutMs, pending: layoutPending, waitedImages: lastWaitedImages,
              overflow: layoutWarnings.slice() };
          };

          // Публичное JS-API страниц: панель предпросмотра меняет масштаб, переходит к странице или якорю, узнаёт страницу и число листов.
          window.ditaSetContent = function (html) {
            if (html === lastContent) { return; } // неизменившееся тело — без пересчёта
            lastContent = html;
            invalidFrom = -1;
            footnotes = null; // новый текст — карта сносок извлечётся заново из .footnotes; поздний ресурс её не теряет
            srcMain.innerHTML = html;
            scheduleLayout();
          };
          window.ditaSetZoom = function (value) {
            if (value === 'fit') { zoomMode = 'fit'; } else { zoomMode = 'manual'; manualZoom = Number(value) || 1; }
            applyZoom();
          };
          window.ditaGoToPage = function (page) {
            var n = Math.max(1, Math.min(sheets.length, Number(page) || 1));
            if (sheets.length) { window.scrollTo(0, sheetTop(sheets[n - 1])); }
            return n;
          };
          window.ditaCurrentPage = function () { return topPageInfo().page; };
          window.ditaPageCount = function () { return sheets.length; };
          window.ditaScrollToAnchor = function (id) {
            // Ищем цель только на видимых листах (#pages): document.getElementById вернул бы скрытую копию из #src.
            var all = pagesEl.querySelectorAll('[id]');
            for (var i = 0; i < all.length; i++) {
              if (all[i].id === id) { all[i].scrollIntoView({ block: 'start' }); return true; }
            }
            // У контейнеров (div, списки, таблицы) id снимается при раскладке — переходим к листу, где он начался.
            if (id in anchorPages) { ditaGoToPage(anchorPages[id]); return true; }
            return false;
          };
          window.ditaPaginate = paginate;
          window.ditaSetContent(INITIAL);
        })();
        """;
}
