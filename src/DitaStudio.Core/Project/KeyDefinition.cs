using DitaStudio.Core.Model;

namespace DitaStudio.Core.Project;

/// <summary>Тип ключа — что стоит за именем в <c>keydef</c>.</summary>
public enum KeyKind
{
    Text,
    Topic,
    External,
    Image,
    Glossary
}

/// <summary>Определение ключа из карты (keydef или topicref с @keys).</summary>
public sealed class KeyDefinition
{
    public KeyDefinition(string key, string? href, string? resolvedPath, DitaNode source, string sourceMap, string? scope, string? format)
    {
        Key = key;
        Href = href;
        ResolvedPath = resolvedPath;
        Source = source;
        SourceMap = sourceMap;
        Scope = scope;
        Format = format;
    }

    public string Key { get; }

    public string? Href { get; }

    public string? ResolvedPath { get; }

    public DitaNode Source { get; }

    public string SourceMap { get; }

    public string? Scope { get; }

    public string? Format { get; }

    /// <summary>
    /// Видимый текст ключа, подставляемый вместо keyref. Для ссылки на топик это navtitle
    /// (как в диалоге), а при его отсутствии — keywords/keyword; для остальных ключей keyword
    /// важнее запасного navtitle.
    /// </summary>
    public string? KeyText
    {
        get
        {
            var meta = Source.FirstElement("topicmeta");
            var keywords = meta?.FirstElement("keywords");
            var keyword = keywords?.FirstElement("keyword");
            var keywordText = keyword?.InnerText.Trim();
            var navTitle = meta?.FirstElement("navtitle")?.InnerText.Trim();
            if (IsTopicLink && !string.IsNullOrEmpty(navTitle))
            {
                return navTitle;
            }

            if (!string.IsNullOrEmpty(keywordText))
            {
                return keywordText;
            }

            return string.IsNullOrEmpty(navTitle) ? null : navTitle;
        }
    }

    /// <summary>Тот же признак, по которому <see cref="KeyDefinitionEditor.KindOf"/> относит ключ к Topic.</summary>
    private bool IsTopicLink =>
        !string.IsNullOrEmpty(Href) && Scope != "external" &&
        Format is not ("png" or "jpg" or "jpeg" or "gif" or "svg" or "bmp");

    /// <summary>Описание ключа из topicmeta/shortdesc — показывается под именем ключа.</summary>
    public string? Description
    {
        get
        {
            var text = Source.FirstElement("topicmeta")?.FirstElement("shortdesc")?.InnerText.Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }
    }

    public DitaNode? KeyContent
    {
        get
        {
            var meta = Source.FirstElement("topicmeta");
            return meta?.FirstElement("keywords")?.FirstElement("keyword");
        }
    }

    /// <summary>Ключ ведёт на изображение: <c>format</c> или расширение <c>href</c> — картинка.</summary>
    public bool IsImage =>
        Format is "png" or "jpg" or "jpeg" or "gif" or "svg" or "bmp" ||
        (Href is not null && ImageFormatOf(Href) is not null);

    /// <summary>Элемент, которым ссылаются на этот ключ в тексте топика: <c>keyword</c> (текст),
    /// <c>image</c> (картинка) или <c>xref</c> (ссылка на топик/адрес).</summary>
    public string ReferenceElement => string.IsNullOrEmpty(Href) ? "keyword" : IsImage ? "image" : "xref";

    public override string ToString() => $"{Key} -> {Href}";

    /// <summary>
    /// Собирает узел <c>&lt;keydef&gt;</c> для карты. <paramref name="keyword"/> — текст ключа
    /// (<c>topicmeta/keywords/keyword</c>), <paramref name="navtitle"/> — заголовок ссылки
    /// (<c>topicmeta/navtitle</c>), <paramref name="description"/> — описание ключа
    /// (<c>topicmeta/shortdesc</c>); остальные параметры пишутся атрибутами напрямую, пустые пропускаются.
    /// </summary>
    public static DitaNode CreateKeydef(string keys, string? href = null, string? scope = null,
        string? format = null, string? keyword = null, string? navtitle = null, string? description = null)
    {
        var keydef = DitaNode.Element("keydef");
        keydef.SetAttribute("keys", keys);
        if (!string.IsNullOrWhiteSpace(href))
        {
            keydef.SetAttribute("href", href);
        }

        if (!string.IsNullOrWhiteSpace(scope))
        {
            keydef.SetAttribute("scope", scope);
        }

        if (!string.IsNullOrWhiteSpace(format))
        {
            keydef.SetAttribute("format", format);
        }

        var meta = DitaNode.Element("topicmeta");
        if (!string.IsNullOrWhiteSpace(navtitle))
        {
            var title = DitaNode.Element("navtitle");
            title.SetText(navtitle);
            meta.Add(title);
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            var shortdesc = DitaNode.Element("shortdesc");
            shortdesc.SetText(description.Trim());
            meta.Add(shortdesc);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var keywords = DitaNode.Element("keywords");
            var word = DitaNode.Element("keyword");
            word.SetText(keyword);
            keywords.Add(word);
            meta.Add(keywords);
        }

        if (meta.Children.Count > 0)
        {
            keydef.Add(meta);
        }

        return keydef;
    }

    /// <summary>
    /// Собирает <c>keydef</c> по типу ключа. <paramref name="href"/> — путь файла («Топик»/«Изображение»/
    /// «Глоссарий», пересчитывается относительно <paramref name="mapPath"/>, если задан абсолютным) или внешний адрес;
    /// <paramref name="text"/> — текст ключа («Текст»), заголовок ссылки («Топик») или текст внешней ссылки;
    /// <paramref name="description"/> — необязательное описание ключа (<c>topicmeta/shortdesc</c>).
    /// </summary>
    public static DitaNode CreateKeydef(KeyKind kind, string keys, string? href, string? text, string? mapPath,
        string? description = null)
    {
        string? h = null, scope = null, format = null, keyword = null, navtitle = null;
        switch (kind)
        {
            case KeyKind.Text:
                keyword = text;
                break;
            case KeyKind.Topic:
                h = Relativize(mapPath, href);
                navtitle = EmptyToNull(text);
                break;
            case KeyKind.External:
                h = href;
                scope = "external";
                format = "html";
                keyword = EmptyToNull(text);
                break;
            case KeyKind.Image:
                h = Relativize(mapPath, href);
                format = ImageFormatOf(href);
                break;
            case KeyKind.Glossary:
                h = Relativize(mapPath, href);
                break;
        }

        return CreateKeydef(keys, h, scope, format, keyword, navtitle, description);
    }

    private static string? Relativize(string? mapPath, string? href)
    {
        if (string.IsNullOrWhiteSpace(href) || string.IsNullOrWhiteSpace(mapPath) || RefResolver.IsExternal(href))
        {
            return href;
        }

        return System.IO.Path.IsPathRooted(href) ? RefResolver.MakeRelative(mapPath, href) : href;
    }

    private static string? EmptyToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static string? ImageFormatOf(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return null;
        }

        var ext = System.IO.Path.GetExtension(href).TrimStart('.').ToLowerInvariant();
        return ext is "png" or "jpg" or "jpeg" or "gif" or "svg" or "bmp" ? ext : null;
    }
}
