using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
using DitaStudio.Core.Publishing;
using DitaStudio.Core.Schema;
using DitaStudio.Core.Validation;

namespace DitaStudio.Tests;

// Д5: диапазон соседних блоков по двум узлам (выделение протяжкой мыши) и список элементов для «Обернуть в…».
internal static partial class CoreChecks
{
    internal static void BlockRangeTests()
    {
        Section("Выделение блоков и «Обернуть в…»");

        var document = DitaDocument.Parse("""
            <concept id="c"><title>Т</title><conbody>
            <p>А</p><p>Б</p><note><p>В</p></note><p>Г</p>
            <ul><li>Один</li><li>Два</li></ul>
            <table><tgroup cols="2"><tbody><row><entry><p>х1</p><p>х2</p></entry><entry><p>у</p></entry></row></tbody></tgroup></table>
            </conbody></concept>
            """);
        var body = document.Root.FirstElement("conbody")!;
        var ps = body.ElementChildren().Where(n => n.Name == "p").ToList();
        var note = body.FirstElement("note")!;
        var inNote = note.FirstElement("p")!;
        var ul = body.FirstElement("ul")!;
        var table = body.FirstElement("table")!;
        var entries = table.DescendantsAndSelf().Where(n => n.Name == "entry").ToList();

        List<string> Names(BlockSpan? span) => span is null ? new List<string> { "—" } : span.Blocks.Select(n => n.Kind == NodeKind.Element ? n.Name + ":" + n.InnerText : "#").ToList();

        // Диапазон между двумя абзацами и в обратном порядке; «Г» — после заметки.
        var forward = BlockRanges.Between(ps[0], ps[2]);
        Check(forward is not null && ReferenceEquals(forward.Parent, body) && string.Join(",", Names(forward)) == "p:А,p:Б,note:В,p:Г", "диапазон от первого абзаца до последнего захватывает блоки между ними, заметку — целиком");
        var backward = BlockRanges.Between(ps[2], ps[0]);
        Check(backward is not null && backward.First == forward!.First && backward.Last == forward.Last, "направление протяжки (вверх или вниз) диапазон не меняет");
        Check(BlockRanges.Between(ps[0], ps[0]) is null, "один и тот же блок — диапазона нет");

        // Из абзаца внутри заметки в абзац снаружи: заметка берётся целиком.
        var mixed = BlockRanges.Between(ps[1], inNote);
        Check(mixed is not null && string.Join(",", Names(mixed)) == "p:Б,note:В", "от абзаца к абзацу внутри заметки — абзац и вся заметка");

        // Блок и его потомок — внешний блок.
        var outer = BlockRanges.Between(note, inNote);
        Check(outer is not null && string.Join(",", Names(outer)) == "note:В", "блок и его вложенный блок — один внешний блок");

        // Пункты списка и заголовок с телом.
        var items = ul.ElementChildren().ToList();
        Check(string.Join(",", Names(BlockRanges.Between(items[0], items[1]))) == "li:Один,li:Два", "два пункта списка");
        var wide = BlockRanges.Between(document.Root.FirstElement("title")!, ps[0]);
        Check(wide is not null && ReferenceEquals(wide.Parent, document.Root) && string.Join(",", Names(wide)).StartsWith("title:Т,conbody:"), "от заголовка в тело — соседи корня");

        // Таблица: между ячейками — выделение ячеек (не блоков), внутри одной ячейки — блоки.
        Check(BlockRanges.Between(entries[0].FirstElement("p")!, entries[1].FirstElement("p")!) is null, "абзацы в разных ячейках — не диапазон блоков (это выделение ячеек)");
        var inCell = BlockRanges.Between(entries[0].ElementChildren().First(), entries[0].ElementChildren().Last());
        Check(inCell is not null && ReferenceEquals(inCell.Parent, entries[0]) && string.Join(",", Names(inCell)) == "p:х1,p:х2", "абзацы в одной ячейке — диапазон блоков");

        // Допустимые обёртки: для двух абзацев — контейнеры, принимающие абзацы, и только они.
        var first = forward!;
        var candidates = BlockRanges.WrapCandidates(first.Parent, 0, 1).Select(d => d.Name).ToList();
        Check(candidates.Contains("note") && candidates.Contains("div") && candidates.Contains("section") && candidates.Contains("fig") && candidates.Contains("example"), $"два абзаца можно обернуть в note, div, section, fig, example ({string.Join(" ", candidates.Take(12))}…)");
        Check(!candidates.Contains("ul") && !candidates.Contains("li") && !candidates.Contains("table") && !candidates.Contains("entry") && !candidates.Contains("b"),
            $"в ul, li, table, entry и фразы абзацы не оборачиваются ({string.Join(" ", candidates)})");
        Check(candidates.SequenceEqual(candidates.OrderBy(n => n, StringComparer.Ordinal)), "список упорядочен по имени");

        // Пункты списка в note не вкладываются (у ul другие дети); а несколько абзацев внутри пункта — можно.
        var itemWrap = BlockRanges.WrapCandidates(ul, 0, 1).Select(d => d.Name).ToList();
        Check(!itemWrap.Contains("note") && !itemWrap.Contains("div"), "два пункта списка в note или div не оборачиваются: список принимает только li");
        Check(BlockRanges.WrapCandidates(body, 5, 5).Any(d => d.Name == "div"), "таблицу можно обернуть в div");
        Check(BlockRanges.WrapCandidates(body, -1, 2).Count == 0 && BlockRanges.WrapCandidates(body, 3, 99).Count == 0, "диапазон вне родителя — пустой список");

        // Обёртка по выбранному кандидату действительно даёт допустимый документ.
        var wrapped = EditCommands.Wrap(first.Parent, 0, 1, "note");
        Check(wrapped is not null && wrapped.Name == "note" && wrapped.ElementChildren().Select(n => n.InnerText).SequenceEqual(new[] { "А", "Б" }) &&
              new DitaStudio.Core.Validation.DitaValidator { CheckStyleRules = false }.Validate(document).All(i => i.Severity != DitaStudio.Core.Validation.IssueSeverity.Error),
            "после «Обернуть в note» блоки внутри, документ допустим по контент-модели");
    }

    internal static void BlockRetagTests()
    {
        Section("Переназначение блоков: кандидаты и модель");

        var document = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><p>Первый.</p><p>Второй.</p><p>Третий.</p>" +
            "<ul><li>Один</li><li>Два</li></ul></conbody></concept>");
        var body = document.Root.FirstElement("conbody")!;
        var ps = body.ElementChildren().Where(n => n.Name == "p").ToList();
        var one = RetagSpan(ps[1], ps[1]);

        var options = BlockRetag.Candidates(one).Select(d => d.Name).ToList();
        Check(options.Contains("note") && options.Contains("div") && options.Contains("section"),
            "обычный блочный тип с подходящей моделью предложен");
        Check(!options.Contains("p"), "цель, совпадающая с единственным исходным именем, ничего не изменила бы и не предложена");
        Check(!options.Contains("b") && !options.Contains("table") && !options.Contains("pre") &&
              !options.Contains("image") && !options.Contains("ph"),
            "фразовые, табличные, preformatted, пустые и мета-цели не предложены");
        Check(options.SequenceEqual(options.OrderBy(n => n, StringComparer.Ordinal)), "цели упорядочены по имени");
        var before = document.ToXmlString();
        Check(BlockRetag.Prepare(one, "b") is null && document.ToXmlString() == before,
            "недопустимая цель не меняет XML");

        var ul = body.FirstElement("ul")!;
        var listOptions = BlockRetag.Candidates(RetagSpan(ul, ul)).Select(d => d.Name).ToList();
        Check(listOptions.Contains("ol") && !listOptions.Contains("p"),
            "ul → ol допустим, а ul → p отклонён: li не входит в модель p");

        var figDocument = DitaDocument.Parse(
            "<concept id=\"f\"><title>Т</title><conbody><fig><p>Один.</p><p>Два.</p></fig></conbody></concept>");
        var fig = figDocument.Root.FirstElement("conbody")!.FirstElement("fig")!;
        var figPs = fig.ElementChildren().Where(n => n.Name == "p").ToList();
        Check(BlockRetag.Candidates(RetagSpan(figPs[0], figPs[0])).Any(d => d.Name == "title"),
            "один p в fig может стать единственным title");
        Check(BlockRetag.Candidates(RetagSpan(figPs[0], figPs[1])).All(d => d.Name != "title"),
            "два p в fig не могут стать двумя title: проверена итоговая последовательность у родителя");

        var reference = DitaDocument.Parse(
            "<concept id=\"r\"><title>Т</title><conbody><p conref=\"other.dita#t/p\">Текст.</p>" +
            "<p conkeyref=\"k\">Ещё.</p></conbody></concept>").Root.FirstElement("conbody")!;
        foreach (var block in reference.ElementChildren().Where(n => n.Name == "p"))
        {
            Check(BlockRetag.Candidates(RetagSpan(block, block)).Count == 0,
                "элемент с conref/conkeyref не переназначается");
        }

        // Исходник тоже обязан быть Block/Container: фразы, таблицы, pre, пустые и мета-элементы не меняют тип.
        var wrongKindDocument = DitaDocument.Parse(
            "<concept id=\"k\"><title>Т</title><prolog><author>Иван</author></prolog><conbody>" +
            "<p>Текст <b>жирный</b> и <ph>фраза</ph>.</p>" +
            "<table><tgroup cols=\"1\"><tbody><row><entry>Ячейка</entry></row></tbody></tgroup></table>" +
            "<pre>Код</pre><image href=\"a.png\"/></conbody></concept>");
        var wrongKindRoot = wrongKindDocument.Root;
        foreach (var forbiddenName in new[] { "b", "ph", "table", "pre", "image", "prolog" })
        {
            var forbiddenSource = wrongKindRoot.DescendantsAndSelf().First(n => n.Name == forbiddenName);
            var forbiddenSpan = RetagSpan(forbiddenSource, forbiddenSource);
            var beforeForbidden = wrongKindDocument.ToXmlString();
            Check(BlockRetag.Candidates(forbiddenSpan).Count == 0 &&
                  BlockRetag.Prepare(forbiddenSpan, "note") is null &&
                  wrongKindDocument.ToXmlString() == beforeForbidden,
                $"источник <{forbiddenName}> запрещённого вида не предлагает целей и не меняет XML");
        }

        Check(BlockRetag.Prepare(RetagSpan(ps[1], ps[1]), "note") is not null,
            "Block-источник p по-прежнему разрешён");
        Check(BlockRetag.Prepare(RetagSpan(ul, ul), "ol") is not null,
            "Container-источник ul по-прежнему разрешён");

        // Активный каталог и обязательный атрибут специализации.
        var pDef = DitaCatalog.Builtin.Get("p")!;
        var attributes = new Dictionary<string, AttributeDef>(pDef.Attributes)
        {
            ["label"] = new AttributeDef("label", AttrType.CData, Array.Empty<string>(), true, null, "Метка")
        };
        var callout = new ElementDef("callout", "- topic/p ", DisplayKind.Block, pDef.ModelText, attributes, "Выноска");
        var manual = new ElementDef("manual", "- topic/topic ", DisplayKind.Topic, "(p | callout)+",
            new Dictionary<string, AttributeDef>(), "Тестовая оболочка");
        DitaCatalog.Activate(DitaCatalog.Builtin.WithElements(new[] { manual, callout }));
        try
        {
            var withLabel = DitaDocument.Parse("<manual><p label=\"ok\">Текст.</p></manual>");
            var labelledP = withLabel.Root.FirstElement("p")!;
            Check(BlockRetag.Candidates(RetagSpan(labelledP, labelledP)).Any(d => d.Name == "callout"),
                "цель из активного DTD участвует в выборе");
            Check(BlockRetag.Prepare(RetagSpan(labelledP, labelledP), "callout") is not null,
                "обязательный атрибут цели уже есть — переназначение допустимо");

            var noLabel = DitaDocument.Parse("<manual><p>Текст.</p></manual>");
            var bareP = noLabel.Root.FirstElement("p")!;
            Check(BlockRetag.Candidates(RetagSpan(bareP, bareP)).All(d => d.Name != "callout"),
                "без обязательного атрибута цели специализация не предложена");
        }
        finally
        {
            DitaCatalog.Activate(null);
        }

        Section("Переназначение блоков: атрибуты, дети и список");

        var renameDocument = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody>" +
            "<p id=\"p1\" class=\"- topic/p \" product=\"A\" audience=\"b\" bogus=\"x\" " +
            "outputclass=\"first-line-1_5 align-center keep\"><b>Жирный</b> и <ph>текст</ph></p>" +
            "</conbody></concept>");
        var renameBody = renameDocument.Root.FirstElement("conbody")!;
        var renameP = renameBody.FirstElement("p")!;
        var oldChildren = renameP.Children.ToList();
        var renamePlan = BlockRetag.Prepare(RetagSpan(renameP, renameP), "note");
        Check(renamePlan is not null, "p с текстом и фразовым содержимым можно сделать note");
        var renamed = BlockRetag.Apply(renameDocument, renamePlan!);
        Check(renamed.Count == 1 && ReferenceEquals(renamed[0], renameP) && renameP.Name == "note",
            "обычное переназначение меняет имя на месте");
        Check(renameP.Children.SequenceEqual(oldChildren), "дети и их порядок сохранены");
        Check(renameP.GetAttribute("id") == "p1" && renameP.GetAttribute("product") == "A" &&
              renameP.GetAttribute("audience") == "b", "разрешённые атрибуты и id сохранены");
        Check(renameP.GetAttribute("bogus") is null, "атрибут, недопустимый новым типом, снят");
        Check(renameP.GetAttribute("class") == DitaCatalog.Default.Get("note")!.ClassAttr,
            "явный @class заменён классом нового типа");
        Check(renameP.GetAttribute("outputclass") == "align-center keep",
            "first-line снят при p → note, остальные токены сохранены");
        Check(!new DitaValidator { CheckStyleRules = false }.Validate(renameDocument)
            .Any(i => i.Severity == IssueSeverity.Error), "результат валиден по контейнерам DITA");

        var titleDocument = DitaDocument.Parse(
            "<concept id=\"t\"><title>Т</title><conbody><section>" +
            "<title outputclass=\"first-line-3_0 keep\">Старый заголовок</title><p>Текст.</p>" +
            "</section></conbody></concept>");
        var oldTitle = titleDocument.Root.FirstElement("conbody")!.FirstElement("section")!.FirstElement("title")!;
        var titlePlan = BlockRetag.Prepare(RetagSpan(oldTitle, oldTitle), "note");
        Check(titlePlan is not null, "title → note допустим в section");
        BlockRetag.Apply(titleDocument, titlePlan!);
        Check(oldTitle.Name == "note" && oldTitle.GetAttribute("outputclass") == "keep",
            "у title → note first-line тоже снимается");

        var listDocument = DitaDocument.Parse("""
            <concept id="l"><title>Т</title><conbody>
            <p id="p1" class="- topic/p " product="A" rev="r1" bogus="x" outputclass="first-line-1_5 align-center keep"><b>Жирный</b> и <ph>текст</ph></p>
            <p id="p2" product="B" outputclass="first-line-3_0"><i>Курсив</i></p>
            </conbody></concept>
            """);
        var listBody = listDocument.Root.FirstElement("conbody")!;
        var listPs = listBody.ElementChildren().Where(n => n.Name == "p").ToList();
        var listSpan = RetagSpan(listPs[0], listPs[1]);
        var listCandidates = BlockRetag.Candidates(listSpan).Select(d => d.Name).ToList();
        Check(listCandidates.Contains("ul") && listCandidates.Contains("ol"),
            "несколько p предлагают один ul и один ol");
        var p1Children = listPs[0].Children.ToList();
        var p2Children = listPs[1].Children.ToList();
        var listPlan = BlockRetag.Prepare(listSpan, "ul");
        Check(listPlan is not null, "два p можно превратить в один ul");
        var converted = BlockRetag.Apply(listDocument, listPlan!);
        Check(converted.Count == 1 && converted[0].Name == "ul" &&
              ReferenceEquals(converted[0].Parent, listBody), "на месте диапазона один новый список");
        Check(listBody.ElementChildren().Select(n => n.Name).SequenceEqual(new[] { "ul" }),
            "прежние p заменены одним ul");
        var list = converted[0];
        var items = list.ElementChildren().ToList();
        Check(items.Count == 2 && items.All(n => n.Name == "li"), "каждый p стал отдельным li");
        Check(ReferenceEquals(items[0], listPs[0]) && ReferenceEquals(items[1], listPs[1]),
            "пункты используют узлы абзацев, а не создают новые id");
        Check(items[0].Children.SequenceEqual(p1Children) && items[1].Children.SequenceEqual(p2Children),
            "текст, фразы и вложенные дети перенесены в том же порядке");
        Check(items[0].GetAttribute("id") == "p1" && items[0].GetAttribute("product") == "A" &&
              items[0].GetAttribute("rev") == "r1" && items[1].GetAttribute("id") == "p2", "id и разрешённые атрибуты li сохранены");
        Check(items[0].GetAttribute("outputclass") == "align-center keep" &&
              items[1].GetAttribute("outputclass") is null, "из outputclass li удалены только first-line-токены");
        Check(items[0].GetAttribute("class") == DitaCatalog.Default.Get("li")!.ClassAttr &&
              !items[1].HasAttribute("class"), "явный class заменён, отсутствовавший не добавлен");
        Check(items[0].GetAttribute("bogus") is null && !list.HasAttribute("id") && !list.HasAttribute("class"),
            "недопустимые атрибуты сняты, новый список не получил лишних id/class");
        Check(listDocument.Root.DescendantsAndSelf().Where(n => n.Kind == NodeKind.Element)
            .Select(n => n.GetAttribute("id")).Where(id => id is not null).Distinct().Count() ==
              listDocument.Root.DescendantsAndSelf().Where(n => n.Kind == NodeKind.Element)
                  .Select(n => n.GetAttribute("id")).Count(id => id is not null), "дублирующихся id нет");
        Check(!new DitaValidator { CheckStyleRules = false }.Validate(listDocument)
            .Any(i => i.Severity == IssueSeverity.Error), "список и его пункты валидны по DITA");

        var mixedDocument = DitaDocument.Parse(
            "<concept id=\"m\"><title>Т</title><conbody><p>Абзац.</p><note><p>Заметка.</p></note></conbody></concept>");
        var mixedBody = mixedDocument.Root.FirstElement("conbody")!;
        var mixedSpan = RetagSpan(mixedBody.FirstElement("p")!, mixedBody.FirstElement("note")!);
        var mixedNames = BlockRetag.Candidates(mixedSpan).Select(d => d.Name).ToList();
        Check(!mixedNames.Contains("ul") && !mixedNames.Contains("ol") && BlockRetag.Prepare(mixedSpan, "ul") is null,
            "смешанное выделение не превращается в список");

        var refListDocument = DitaDocument.Parse(
            "<concept id=\"r2\"><title>Т</title><conbody>" +
            "<p conref=\"other.dita#t/p\">А.</p><p>Б.</p></conbody></concept>");
        var refListBody = refListDocument.Root.FirstElement("conbody")!;
        var refListPs = refListBody.ElementChildren().Where(n => n.Name == "p").ToList();
        var refListSpan = RetagSpan(refListPs[0], refListPs[1]);
        Check(BlockRetag.Candidates(refListSpan).Count == 0 && BlockRetag.Prepare(refListSpan, "ul") is null,
            "p с conref не превращается в список");

        var ordered = DitaDocument.Parse(
            "<concept id=\"o\"><title>Т</title><conbody><ul compact=\"yes\" class=\"- topic/ul \">" +
            "<li id=\"i1\">Один.</li><li id=\"i2\">Два.</li></ul></conbody></concept>");
        var orderedBody = ordered.Root.FirstElement("conbody")!;
        var ulNode = orderedBody.FirstElement("ul")!;
        var orderedChildren = ulNode.ElementChildren().ToList();
        var orderedPlan = BlockRetag.Prepare(RetagSpan(ulNode, ulNode), "ol")!;
        BlockRetag.Apply(ordered, orderedPlan);
        Check(ulNode.Name == "ol" && ulNode.GetAttribute("compact") == "yes" &&
              ulNode.GetAttribute("class") == DitaCatalog.Default.Get("ol")!.ClassAttr &&
              ulNode.ElementChildren().SequenceEqual(orderedChildren), "ul → ol сохраняет li и разрешённые атрибуты");
        var backPlan = BlockRetag.Prepare(RetagSpan(ulNode, ulNode), "ul")!;
        BlockRetag.Apply(ordered, backPlan);
        Check(ulNode.Name == "ul" && ulNode.GetAttribute("class") == DitaCatalog.Default.Get("ul")!.ClassAttr &&
              ulNode.ElementChildren().SequenceEqual(orderedChildren), "ol → ul сохраняет li и разрешённые атрибуты");

        // Родитель, принимающий только p, не даёт преобразовать диапазон p в ul/ol.
        var onlyPManual = new ElementDef("manual", "- topic/topic ", DisplayKind.Topic, "(p+)",
            new Dictionary<string, AttributeDef>(), "Тестовая оболочка");
        DitaCatalog.Activate(DitaCatalog.Builtin.WithElements(new[] { onlyPManual }));
        try
        {
            var onlyP = DitaDocument.Parse("<manual><p>Один.</p><p>Два.</p></manual>");
            var onlyPs = onlyP.Root.ElementChildren().Where(n => n.Name == "p").ToList();
            var onlySpan = RetagSpan(onlyPs[0], onlyPs[1]);
            Check(!BlockRetag.Candidates(onlySpan).Any(d => d.Name is "ul" or "ol") &&
                  BlockRetag.Prepare(onlySpan, "ul") is null, "родитель не принимает один список");
        }
        finally
        {
            DitaCatalog.Activate(null);
        }

        Section("Переназначение блоков: документный first-line");

        var uniform = DitaDocument.Parse(
            "<concept id=\"u\"><title outputclass=\"first-line-1_5\">Т</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Существующий.</p>" +
            "<note id=\"n1\" outputclass=\"keep\"><p outputclass=\"first-line-1_5\">Внутри.</p></note>" +
            "</conbody></concept>");
        var uniformBody = uniform.Root.FirstElement("conbody")!;
        var uniformNote = uniformBody.FirstElement("note")!;
        var uniformPlan = BlockRetag.Prepare(RetagSpan(uniformNote, uniformNote), "p");
        Check(uniformPlan is not null, "note → p допустим");
        var newParagraph = BlockRetag.Apply(uniform, uniformPlan!)[0];
        Check(TextFormatting.Token(newParagraph, ParagraphFormatting.FirstLinePrefix) == "first-line-1_5" &&
              newParagraph.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
            "при едином значении документа новый p получает first-line-1_5, сохраняя прочий outputclass");
        Check(!new DitaValidator { CheckStyleRules = false }.Validate(uniform)
            .Any(i => i.Severity == IssueSeverity.Error), "результат с унаследованным first-line валиден");

        var uniformReplaces = DitaDocument.Parse(
            "<concept id=\"v\"><title outputclass=\"first-line-1_5\">Т</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Существующий.</p>" +
            "<note outputclass=\"first-line-3_0 keep\"><p outputclass=\"first-line-1_5\">Внутри.</p></note>" +
            "</conbody></concept>");
        var uniformReplacesNote = uniformReplaces.Root.FirstElement("conbody")!.FirstElement("note")!;
        var uniformReplacesPlan = BlockRetag.Prepare(RetagSpan(uniformReplacesNote, uniformReplacesNote), "p")!;
        var replaced = BlockRetag.Apply(uniformReplaces, uniformReplacesPlan)[0];
        Check(TextFormatting.Token(replaced, ParagraphFormatting.FirstLinePrefix) == "first-line-1_5" &&
              !(replaced.GetAttribute("outputclass") ?? string.Empty).Contains("first-line-3_0", StringComparison.Ordinal),
            "uniform 1_5 у остальных p/title заменяет собственный 3_0 у переназначенного узла");

        var mixedKeeps = DitaDocument.Parse(
            "<concept id=\"x\"><title>Т</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Первый.</p><p>Второй.</p>" +
            "<note outputclass=\"first-line-3_0 keep\"><p>Внутри.</p></note>" +
            "</conbody></concept>");
        var mixedKeepsNote = mixedKeeps.Root.FirstElement("conbody")!.FirstElement("note")!;
        var mixedKeepsPlan = BlockRetag.Prepare(RetagSpan(mixedKeepsNote, mixedKeepsNote), "p")!;
        var mixedKept = BlockRetag.Apply(mixedKeeps, mixedKeepsPlan)[0];
        Check(TextFormatting.Token(mixedKept, ParagraphFormatting.FirstLinePrefix) == "first-line-3_0" &&
              mixedKept.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
            "при разнородных p/title и собственном 3_0 helper сохраняет 3_0 и остальные токены");

        var mixedPlain = DitaDocument.Parse(
            "<concept id=\"y\"><title>Т</title><conbody>" +
            "<p outputclass=\"first-line-1_5\">Первый.</p><p>Второй.</p>" +
            "<note outputclass=\"keep\"><p>Внутри.</p></note>" +
            "</conbody></concept>");
        var mixedPlainNote = mixedPlain.Root.FirstElement("conbody")!.FirstElement("note")!;
        var mixedPlainPlan = BlockRetag.Prepare(RetagSpan(mixedPlainNote, mixedPlainNote), "p")!;
        var mixedPlainResult = BlockRetag.Apply(mixedPlain, mixedPlainPlan)[0];
        Check(TextFormatting.Token(mixedPlainResult, ParagraphFormatting.FirstLinePrefix) is null &&
              mixedPlainResult.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
            "при разнородных p/title и отсутствии собственного first-line новый p остаётся без токена");

        var noDefault = DitaDocument.Parse(
            "<concept id=\"w\"><title>Т</title><conbody><p>Первый.</p>" +
            "<note outputclass=\"first-line-3_0 keep\"><p>Внутри.</p></note></conbody></concept>");
        var noDefaultNote = noDefault.Root.FirstElement("conbody")!.FirstElement("note")!;
        var noDefaultPlan = BlockRetag.Prepare(RetagSpan(noDefaultNote, noDefaultNote), "p")!;
        var kept = BlockRetag.Apply(noDefault, noDefaultPlan)[0];
        Check(TextFormatting.Token(kept, ParagraphFormatting.FirstLinePrefix) == "first-line-3_0" &&
              (kept.GetAttribute("outputclass") ?? string.Empty).Split(' ').Contains("keep"),
            "когда у остальных p/title значения отсутствуют, собственный 3_0 и прочие токены не меняются");

        // Ни одного другого p/title в документе: helper не имеет документного значения и ничего не меняет.
        var retagManual = new ElementDef("manual", "- topic/topic ", DisplayKind.Topic, "(note|p)",
            new Dictionary<string, AttributeDef>(), "Тестовая оболочка");
        DitaCatalog.Activate(DitaCatalog.Builtin.WithElements(new[] { retagManual }));
        try
        {
            var noOtherWithToken = DitaDocument.Parse(
                "<manual><note outputclass=\"first-line-3_0 keep\">Текст.</note></manual>");
            var noOtherWithTokenNote = noOtherWithToken.Root.FirstElement("note")!;
            Check(BlockRetag.Prepare(RetagSpan(noOtherWithTokenNote, noOtherWithTokenNote), "p") is not null,
                "note → p без других p/title допустим");
            var onlyToken = BlockRetag.Apply(noOtherWithToken,
                BlockRetag.Prepare(RetagSpan(noOtherWithTokenNote, noOtherWithTokenNote), "p")!)[0];
            Check(TextFormatting.Token(onlyToken, ParagraphFormatting.FirstLinePrefix) == "first-line-3_0" &&
                  onlyToken.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
                "без других p/title собственный 3_0 сохраняется");

            var noOtherPlain = DitaDocument.Parse("<manual><note outputclass=\"keep\">Текст.</note></manual>");
            var noOtherPlainNote = noOtherPlain.Root.FirstElement("note")!;
            var noOtherPlainPlan = BlockRetag.Prepare(RetagSpan(noOtherPlainNote, noOtherPlainNote), "p")!;
            var onlyPlain = BlockRetag.Apply(noOtherPlain, noOtherPlainPlan)[0];
            Check(TextFormatting.Token(onlyPlain, ParagraphFormatting.FirstLinePrefix) is null &&
                  onlyPlain.GetAttribute("outputclass")!.Split(' ').Contains("keep"),
                "без других p/title и без собственного токена новый p остаётся без first-line");
        }
        finally
        {
            DitaCatalog.Activate(null);
        }
    }

    private static BlockSpan RetagSpan(DitaNode first, DitaNode last)
    {
        var parent = first.Parent!;
        return ReferenceEquals(first, last)
            ? new BlockSpan(parent, first.IndexInParent, first.IndexInParent)
            : BlockRanges.Between(first, last)!;
    }
}
