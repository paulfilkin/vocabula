using System.Net;
using System.Text;

namespace Vocabula.Terminology.Exchange;

/// <summary>
/// A table written as Excel (.xlsx), CSV or HTML by the file's extension (#20: the change history report).  The headings
/// and cells are the caller's, already worded; the HTML page carries <paramref name="language"/> and its direction.
/// </summary>
public static class TableExport
{
    public static void Write(string path, string title, IReadOnlyList<string> headers, IReadOnlyList<string[]> rows, string language = "en", bool rightToLeft = false)
    {
        var temp = path + ".part";
        try
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".xlsx":
                    Spreadsheet.WriteExcel(temp, headers, null, rows, group: false, sheet: SheetName(title));
                    break;
                case ".csv":
                    Spreadsheet.WriteDelimited(temp, headers, rows, ',');
                    break;
                default:
                    File.WriteAllText(temp, Html(title, headers, rows, language, rightToLeft), new UTF8Encoding(false));
                    break;
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>A worksheet name: at most 31 characters, without the ones Excel refuses.</summary>
    private static string SheetName(string title)
    {
        var name = new string(title.Where(c => c is not ('\\' or '/' or '?' or '*' or '[' or ']' or ':')).ToArray()).Trim();
        return name.Length == 0 ? "Sheet1" : name.Length > 31 ? name[..31] : name;
    }

    /// <summary>A plain HTML page: the title and the table, with a little styling of its own and line breaks kept.</summary>
    public static string Html(string title, IReadOnlyList<string> headers, IEnumerable<string[]> rows, string language = "en", bool rightToLeft = false)
    {
        static string E(string text) => WebUtility.HtmlEncode(text).Replace("\r\n", "<br>").Replace("\n", "<br>");
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html>\n<html lang=\"").Append(E(language)).Append('"').Append(rightToLeft ? " dir=\"rtl\"" : "").Append(">\n<head>\n<meta charset=\"utf-8\">\n<title>")
            .Append(E(title)).Append("</title>\n<style>\n")
            .Append("body{font-family:'Segoe UI',sans-serif;font-size:14px;margin:24px;color:#1d2b28}\n")
            .Append("h1{font-size:20px;font-weight:600}\n")
            .Append("table{border-collapse:collapse;width:100%}\n")
            .Append("th,td{border:1px solid #c9d6d3;padding:4px 8px;text-align:start;vertical-align:top}\n")
            .Append("th{background:#e3efec;position:sticky;top:0}\n")
            .Append("tr:nth-child(even) td{background:#f6f9f8}\n")
            .Append("</style>\n</head>\n<body>\n<h1>").Append(E(title)).Append("</h1>\n<table>\n<thead><tr>");
        foreach (var h in headers) html.Append("<th>").Append(E(h)).Append("</th>");
        html.Append("</tr></thead>\n<tbody>\n");
        foreach (var row in rows)
        {
            html.Append("<tr>");
            foreach (var cell in row) html.Append("<td>").Append(E(cell)).Append("</td>");
            html.Append("</tr>\n");
        }
        html.Append("</tbody>\n</table>\n</body>\n</html>\n");
        return html.ToString();
    }
}
