using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;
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
    }

    private static BlockSpan RetagSpan(DitaNode first, DitaNode last)
    {
        var parent = first.Parent!;
        return ReferenceEquals(first, last)
            ? new BlockSpan(parent, first.IndexInParent, first.IndexInParent)
            : BlockRanges.Between(first, last)!;
    }
}
