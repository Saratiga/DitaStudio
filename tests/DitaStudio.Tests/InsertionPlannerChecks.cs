using DitaStudio.Core.Editing;
using DitaStudio.Core.Model;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void InsertionPlannerTests()
    {
        Section("Точная позиция вставки и правило абзаца после списка");

        var document = DitaDocument.Parse("""
            <concept id="c"><title>Т</title><conbody>
              <p>Первый.</p><p>Второй.</p>
              <ul><li><p>Вложенный абзац.</p></li><li>Соседний.</li></ul>
            </conbody></concept>
            """);
        var body = document.Root.FirstElement("conbody")!;
        var first = body.ElementChildren().First();
        var ul = body.FirstElement("ul")!;
        var item = ul.ElementChildren().First();
        var nested = item.FirstElement("p")!;

        var before = InsertionPlanner.PlaceBlock(first, "note", new InsertPoint(first, body, 0, Before: true));
        Check(before is { ElementIndex: 0 } && ReferenceEquals(before.Value.Parent, body),
            "перед первым блоком сохраняется точный индекс 0");
        Check(InsertionPlanner.InsertBlock(first, "note", new InsertPoint(first, body, 0, Before: true))?.Parent == body,
            "InsertBlock вставляет note точно перед якорем");

        var afterList = InsertionPlanner.PlaceBlock(item, "table");
        Check(afterList is { } table && ReferenceEquals(table.Parent, body) &&
              table.ElementIndex == EditCommands.ElementIndexOf(body, ul) + 1,
            "таблица после li встаёт после всего ul, а не внутрь списка");

        var escaped = InsertionPlanner.InsertBlock(nested, "p");
        Check(escaped?.Parent == body && ReferenceEquals(escaped, body.ElementChildren().Last()),
            "обычный абзац из li>p уходит после внешнего списка");

        var explicitP = InsertionPlanner.InsertBlock(item, "p",
            new InsertPoint(item, item, 0, Before: true), ParagraphPlacement.InsideListItem);
        Check(explicitP?.Parent == item,
            "только явное размещение InsideListItem создаёт второй p внутри li");

        var emptyListSlot = new InsertPoint(body, ul, 1);
        Check(InsertionPlanner.DefaultTextBlock(emptyListSlot) == "li",
            "в слот списка без текстового блока выбирается допустимый li, а не p");
        var firstOfList = InsertionPlanner.InsertDefaultBlock(emptyListSlot);
        Check(firstOfList?.Name == "li" && firstOfList.Parent == ul &&
              ReferenceEquals(ul.ElementChildren().ElementAt(emptyListSlot.Index), firstOfList),
            "InsertDefaultBlock создаёт выбранный li точно в слоте");

        Check(InsertionPlanner.NextListItem(nested) is { } next &&
              ReferenceEquals(next.Parent, ul) && next.ElementIndex == EditCommands.ElementIndexOf(ul, item) + 1,
            "NextListItem указывает следующий li того же уровня сразу после текущего li");
        Check(InsertionPlanner.NextListItem(item) is null, "у li без вложенного p продолжения списка нет");

        var impossible = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><p>Текст.</p></conbody></concept>");
        Check(InsertionPlanner.PlaceBlock(impossible.Root.FirstElement("conbody")!.FirstElement("p")!, "li") is null,
            "недопустимый блок не подменяется вставкой в чужой абзац или контейнер");

        // Явный допустимый слот сильнее правила выхода абзаца из списка.
        var slotted = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Один.</p></li><li><p>Два.</p></li></ul></conbody></concept>");
        var slottedBody = slotted.Root.FirstElement("conbody")!;
        var slottedList = slottedBody.FirstElement("ul")!;
        var slottedItem = slottedList.ElementChildren().First();
        var slottedParagraph = slottedItem.FirstElement("p")!;

        var defaultSlot = InsertionPlanner.PlaceBlock(slottedParagraph, "p",
            new InsertPoint(slottedParagraph, slottedItem, 0));
        Check(defaultSlot is { ElementIndex: 0 } && ReferenceEquals(defaultSlot.Value.Parent, slottedItem),
            "явный допустимый слот для абзаца сохраняется внутри li и при обычном размещении");
        var slottedInsert = InsertionPlanner.InsertBlock(slottedParagraph, "p",
            new InsertPoint(slottedParagraph, slottedItem, 1));
        Check(slottedInsert?.Parent == slottedItem && EditCommands.ElementIndexOf(slottedItem, slottedInsert) == 1,
            "InsertBlock с явным слотом ставит второй p в li, а не после списка");
        var escapedDefault = InsertionPlanner.PlaceBlock(slottedParagraph, "p");
        Check(escapedDefault is { } escapedPlace && ReferenceEquals(escapedPlace.Parent, slottedBody) &&
              escapedPlace.ElementIndex == EditCommands.ElementIndexOf(slottedBody, slottedList) + 1,
            "без слота обычный абзац по-прежнему уходит после списка");

        // Таблица и ячейка внутри li — граница контекста списка: абзац ячейки остаётся в entry.
        var inTable = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><p>Пункт.</p>" +
            "<table><tgroup cols=\"1\"><tbody><row><entry><p>В ячейке.</p></entry></row></tbody></tgroup></table>" +
            "</li></ul></conbody></concept>");
        var cellEntry = inTable.Root.Descendants().First(n => n.Name == "entry");
        var cellParagraph = cellEntry.FirstElement("p")!;
        var cellPlace = InsertionPlanner.PlaceBlock(cellParagraph, "p");
        Check(cellPlace is { ElementIndex: 1 } && ReferenceEquals(cellPlace.Value.Parent, cellEntry),
            "таблица внутри li не выносит абзац ячейки за список: абзац остаётся в entry");
        var cellInserted = InsertionPlanner.InsertBlock(cellParagraph, "p");
        Check(cellInserted?.Parent == cellEntry && EditCommands.ElementIndexOf(cellEntry, cellInserted) == 1,
            "InsertBlock абзаца в ячейке таблицы внутри li вставляет его в ту же ячейку");

        // Вложенный список через обёртку div внутри li: берётся самый внешний список.
        var wrapped = DitaDocument.Parse(
            "<concept id=\"c\"><title>Т</title><conbody><ul><li><div><ul><li><p>Глубокий абзац.</p></li></ul></div></li></ul></conbody></concept>");
        var wrappedBody = wrapped.Root.FirstElement("conbody")!;
        var wrappedOuter = wrappedBody.FirstElement("ul")!;
        var wrappedParagraph = wrapped.Root.Descendants().First(n => n.Name == "p");
        var wrappedPlace = InsertionPlanner.PlaceBlock(wrappedParagraph, "p");
        Check(wrappedPlace is { } outerPlace && ReferenceEquals(outerPlace.Parent, wrappedBody) &&
              outerPlace.ElementIndex == EditCommands.ElementIndexOf(wrappedBody, wrappedOuter) + 1,
            "список через обёртку div: обычный абзац уходит после самого внешнего списка");
        var wrappedInserted = InsertionPlanner.InsertBlock(wrappedParagraph, "p");
        Check(wrappedInserted?.Parent == wrappedBody && ReferenceEquals(wrappedInserted, wrappedBody.ElementChildren().Last()),
            "InsertBlock абзаца из li>div>ul>li>p встаёт после внешнего списка");
    }
}
