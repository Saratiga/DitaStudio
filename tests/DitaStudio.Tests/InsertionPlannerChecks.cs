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
    }
}
