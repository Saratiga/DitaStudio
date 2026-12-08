using DitaStudio.Core.Model;

namespace DitaStudio.Core.Project;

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

    /// <summary>Текст ключа из topicmeta/keywords/keyword — подставляется вместо keyref.</summary>
    public string? KeyText
    {
        get
        {
            var meta = Source.FirstElement("topicmeta");
            var keywords = meta?.FirstElement("keywords");
            var keyword = keywords?.FirstElement("keyword");
            var text = keyword?.InnerText.Trim();
            if (!string.IsNullOrEmpty(text))
            {
                return text;
            }

            var navtitle = meta?.FirstElement("navtitle")?.InnerText.Trim();
            return string.IsNullOrEmpty(navtitle) ? null : navtitle;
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

    public override string ToString() => $"{Key} -> {Href}";

    /// <summary>
    /// Собирает узел <c>&lt;keydef&gt;</c> для карты. <paramref name="keyword"/> — текст ключа
    /// (<c>topicmeta/keywords/keyword</c>), <paramref name="navtitle"/> — заголовок ссылки
    /// (<c>topicmeta/navtitle</c>); остальные параметры пишутся атрибутами напрямую, пустые пропускаются.
    /// </summary>
    public static DitaNode CreateKeydef(string keys, string? href = null, string? scope = null,
        string? format = null, string? keyword = null, string? navtitle = null)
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

        if (string.IsNullOrWhiteSpace(keyword) && string.IsNullOrWhiteSpace(navtitle))
        {
            return keydef;
        }

        var meta = DitaNode.Element("topicmeta");
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var keywords = DitaNode.Element("keywords");
            var word = DitaNode.Element("keyword");
            word.SetText(keyword);
            keywords.Add(word);
            meta.Add(keywords);
        }

        if (!string.IsNullOrWhiteSpace(navtitle))
        {
            var title = DitaNode.Element("navtitle");
            title.SetText(navtitle);
            meta.Add(title);
        }

        keydef.Add(meta);
        return keydef;
    }
}
