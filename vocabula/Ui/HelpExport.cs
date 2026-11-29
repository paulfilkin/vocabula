using System.Net;
using System.Text;

namespace Vocabula.Ui;

/// <summary>
/// The help pages as HTML for the website (TDD 11): <c>--export-help &lt;folder&gt;</c> writes a page for each, with the
/// contents beside it, and a stylesheet.  Links between pages lead to the .html files.  The keyboard shortcuts page
/// lists the defaults.  Uploading is left to the person.
/// </summary>
public static class HelpExport
{
    public static void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        var pages = HelpContent.Pages().Select(p => (Page: p, Loaded: HelpContent.Load(p, currentShortcuts: false)))
            .Where(p => p.Loaded is not null).Select(p => (p.Page, Markdown: p.Loaded!.Value.Markdown, p.Loaded!.Value.Language)).ToList();
        var nav = new StringBuilder("<nav><ul>");
        foreach (var (page, markdown, _) in pages)
            nav.Append($"<li><a href=\"{page}.html\">{Encode(HelpMarkdown.Title(markdown) ?? page)}</a></li>");
        nav.Append("</ul></nav>");

        foreach (var (page, markdown, language) in pages)
        {
            var title = HelpMarkdown.Title(markdown) ?? page;
            var html = new StringBuilder();
            html.Append($"<!DOCTYPE html>\n<html lang=\"{language}\">\n<head>\n<meta charset=\"utf-8\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
            html.Append($"<title>{Encode(title)}</title>\n<link rel=\"stylesheet\" href=\"help.css\">\n</head>\n<body>\n");
            html.Append(nav).Append("\n<main>\n").Append(Body(markdown, page)).Append("</main>\n</body>\n</html>\n");
            File.WriteAllText(Path.Combine(folder, page + ".html"), html.ToString(), new UTF8Encoding(false));
        }
        File.WriteAllText(Path.Combine(folder, "help.css"), Css, new UTF8Encoding(false));
    }

    private static string Body(string markdown, string page)
    {
        var html = new StringBuilder();
        foreach (var block in HelpMarkdown.Parse(markdown))
        {
            switch (block)
            {
                case HelpHeading h:
                    html.Append($"<h{h.Level} id=\"{h.Id}\">{Inline(h.Text, page)}</h{h.Level}>\n");
                    break;
                case HelpParagraph p:
                    html.Append($"<p>{Inline(p.Text, page)}</p>\n");
                    break;
                case HelpNote n:
                    html.Append($"<aside>{Inline(n.Text, page)}</aside>\n");
                    break;
                case HelpList l:
                    var tag = l.Ordered ? "ol" : "ul";
                    html.Append($"<{tag}>");
                    foreach (var item in l.Items) html.Append($"<li>{Inline(item, page)}</li>");
                    html.Append($"</{tag}>\n");
                    break;
                case HelpTable t:
                    html.Append("<table>");
                    for (var r = 0; r < t.Rows.Count; r++)
                    {
                        var cell = t.Header && r == 0 ? "th" : "td";
                        html.Append("<tr>");
                        foreach (var c in t.Rows[r]) html.Append($"<{cell}>{Inline(c, page)}</{cell}>");
                        html.Append("</tr>");
                    }
                    html.Append("</table>\n");
                    break;
            }
        }
        return html.ToString();
    }

    private static string Inline(string text, string page)
    {
        var html = new StringBuilder();
        var at = 0;
        foreach (System.Text.RegularExpressions.Match m in HelpMarkdown.Inline().Matches(text))
        {
            if (m.Index > at) html.Append(Encode(text[at..m.Index]));
            if (m.Groups["target"].Success)
            {
                var target = m.Groups["target"].Value;
                var href = HelpMarkdown.Target(target, page) is { } inside
                    ? inside.Page + ".html" + (inside.Anchor is null ? "" : "#" + inside.Anchor)
                    : target;
                html.Append($"<a href=\"{Encode(href)}\">{Encode(m.Groups["text"].Value)}</a>");
            }
            else if (m.Groups["bold"].Success) html.Append($"<strong>{Inline(m.Groups["bold"].Value, page)}</strong>");
            else if (m.Groups["italic"].Success) html.Append($"<em>{Inline(m.Groups["italic"].Value, page)}</em>");
            else if (m.Groups["code"].Success) html.Append($"<code>{Encode(m.Groups["code"].Value)}</code>");
            at = m.Index + m.Length;
        }
        if (at < text.Length) html.Append(Encode(text[at..]));
        return html.ToString();
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);

    /// <summary>vocabula's light palette (Ui/Themes/Light.xaml), for pages the website can restyle.</summary>
    private const string Css = """
        body { margin: 0; display: flex; font-family: "Segoe UI", system-ui, sans-serif; font-size: 16px; line-height: 1.55; color: #13201F; background: #FFFFFF; }
        nav { flex: 0 0 240px; padding: 24px 16px; border-right: 1px solid #DAE3E1; }
        nav ul { list-style: none; margin: 0; padding: 0; }
        nav li { margin: 0 0 6px 0; }
        main { flex: 1; max-width: 46em; padding: 24px 40px 48px 40px; }
        a { color: #0E6E6E; }
        h1 { font-size: 1.8em; margin-top: 0; }
        h2 { font-size: 1.3em; margin-top: 1.6em; }
        table { border-collapse: collapse; margin: 0.5em 0 1em 0; }
        th, td { border: 1px solid #DAE3E1; padding: 4px 10px; text-align: left; vertical-align: top; }
        th { background: #F7FAF9; }
        code { font-family: "Cascadia Mono", Consolas, monospace; background: #F7FAF9; padding: 0 3px; }
        aside { border-left: 3px solid #0E6E6E; background: #F7FAF9; padding: 8px 12px; margin: 0.5em 0 1em 0; }
        @media (max-width: 720px) { body { display: block; } nav { border-right: none; border-bottom: 1px solid #DAE3E1; } main { padding: 16px; } }
        """;
}
