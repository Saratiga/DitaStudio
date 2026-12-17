using DitaStudio.Core.Model;
using DitaStudio.Core.Project;

namespace DitaStudio.Tests;

internal static partial class CoreChecks
{
    internal static void KeyDescriptionTests()
    {
        Section("Ключ: описание в topicmeta/shortdesc");

        var node = KeyDefinition.CreateKeydef(
            "product", href: "product.dita", navtitle: "Продукт",
            keyword: "Изделие", description: "  Полное описание ключа  ");
        var meta = node.FirstElement("topicmeta")!;
        var order = meta.ElementChildren().Select(n => n.Name).ToArray();
        Check(order.SequenceEqual(new[] { "navtitle", "shortdesc", "keywords" }),
            "topicmeta записан в порядке контент-модели DITA: " + string.Join(",", order));
        Check(meta.FirstElement("shortdesc")?.InnerText == "Полное описание ключа",
            "shortdesc хранит обрезанное описание");

        var definition = new KeyDefinition("product", "product.dita", "product.dita", node, "map.ditamap", null, null);
        Check(definition.Description == "Полное описание ключа", "KeyDefinition.Description читает shortdesc");

        var topic = KeyDefinition.CreateKeydef(
            KeyKind.Topic, "install", "tasks/install.dita", "Установка", "map.ditamap",
            "Куда установить продукт");
        Check(topic.FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText == "Куда установить продукт",
            "KeyKind.Topic передаёт описание в shortdesc");

        var empty = KeyDefinition.CreateKeydef("x", description: "   ");
        Check(empty.FirstElement("topicmeta") is null, "пустое описание не создаёт topicmeta");
        Check(KeyDefinition.CreateKeydef("y", description: "Описание")
                .FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText == "Описание",
            "одиночное описание создаёт topicmeta/shortdesc");
    }
}
