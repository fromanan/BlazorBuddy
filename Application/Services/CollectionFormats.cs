using System.Net;
using System.Text.RegularExpressions;
using Application.Data.Models;

namespace Application.Services;

internal static class CollectionFormats
{
    public static (string Extension, string Mime, string Contents) Export(string format, List<Session> sessions)
    {
        var tabs = sessions.SelectMany(session => session.Windows).SelectMany(window => window.Tabs).ToList();
        return format switch
        {
            "csv" => ("csv", "text/csv", "Collection,Folder,Title,URL,favIconUrl\r\n" + string.Join("\r\n",
                sessions.SelectMany(session => session.Windows.SelectMany(window => window.Tabs.Select(tab =>
                    string.Join(",", Csv(session.Title), Csv(window.Title), Csv(tab.Title), Csv(tab.Url), "")))))),
            "markdown" => ("md", "text/markdown", Group(sessions, title => "# " + Line(title),
                title => "## " + Line(title), tab => $"- [{Line(tab.Title ?? tab.Url).Replace("[", "\\[").Replace("]", "\\]")}](<{MarkdownUrl(tab.Url)}>)")),
            "html" => ("html", "text/html", "<!doctype html><meta charset=\"utf-8\"><title>BlazorBuddy collections</title>\n" +
                Group(sessions, title => $"<h1>{Encode(title)}</h1>", title => $"<h2>{Encode(title)}</h2>",
                    tab => FileService.CanNavigate(tab.Url)
                        ? $"<div><a href=\"{Encode(tab.Url)}\">{Encode(tab.Title ?? tab.Url)}</a></div>"
                        : $"<div>{Encode(tab.Title)} {Encode(tab.Url)}</div>")),
            "urls" => ("txt", "text/plain", string.Join("\n", tabs.Select(tab => tab.Url))),
            "titles" => ("txt", "text/plain", string.Join("\n\n", tabs.Select(tab => $"{Line(tab.Title)}\n{tab.Url}"))),
            "spaced-urls" => ("txt", "text/plain", string.Join("\n\n", sessions.SelectMany(session => session.Windows)
                .Select(window => string.Join("\n", window.Tabs.Select(tab => tab.Url))))),
            "named-urls" => ("txt", "text/plain", string.Join("\n\n", sessions.SelectMany(session => session.Windows)
                .Select(window => Line(window.Title) + "\n\n" + string.Join("\n", window.Tabs.Select(tab => tab.Url))))),
            "named-pairs" => ("txt", "text/plain", string.Join("\n\n", sessions.SelectMany(session => session.Windows)
                .Select(window => Line(window.Title) + "\n\n" + string.Join("\n\n", window.Tabs.Select(tab => $"{Line(tab.Title)}\n{tab.Url}"))))),
            "grouped" => ("txt", "text/plain", Group(sessions, Line, title => "  " + Line(title),
                tab => $"    {Line(tab.Title)}\n    {tab.Url}", "\n\n")),
            "grouped-urls" => ("txt", "text/plain", Group(sessions, Line, title => "  " + Line(title),
                tab => "    " + tab.Url)),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
    }

    public static List<Session> ReadText(string input, DateTime now, bool? titleUrlPairs = null)
    {
        var text = input.Replace("\r\n", "\n");
        var groups = Regex.Split(text, @"\n[ \t]*\n+").Select(group => group.Split('\n')
            .Where(line => !string.IsNullOrWhiteSpace(line)).ToArray()).Where(group => group.Length > 0).ToArray();
        var lines = text.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        if (lines.Length == 0 || lines.Any(line => line.Contains("](") || line.Contains('<')))
            return new();

        var indent = lines.Skip(1).FirstOrDefault()?.TakeWhile(char.IsWhiteSpace).ToArray();
        if (indent is { Length: > 0 } && !char.IsWhiteSpace(lines[0][0]))
        {
            var prefix = new string(indent);
            var maxIndent = lines.Max(line => line.TakeWhile(char.IsWhiteSpace).Count());
            var linkBlocks = groups.Select(group => group.Where(line =>
                line.TakeWhile(char.IsWhiteSpace).Count() == maxIndent).ToArray()).Where(group => group.Length > 0).ToArray();
            var pairs = titleUrlPairs ?? (linkBlocks.All(group => group.Length == 2 && IsUrl(group[1])) &&
                        linkBlocks.Any(group => !IsUrl(group[0])));
            var indented = ReadIndented(lines, prefix, now, pairs, titleUrlPairs == false);
            if (indented.Count > 0) return indented;
        }

        var session = NewSession("Imported links", now);
        Window? named = null;
        var allPairs = titleUrlPairs ?? (groups.All(group => group.Length == 2 && IsUrl(group[1])) &&
                       groups.Any(group => !IsUrl(group[0])));
        foreach (var group in groups)
        {
            if (group.Length == 1 && !IsUrl(group[0]))
            {
                if (group[0].Contains("://") || named?.Tabs.Count == 0) return new();
                named = new Window { Title = group[0].Trim() };
                session.Windows.Add(named);
                continue;
            }

            var links = ReadTabLines(group, allPairs, titleUrlPairs == false);
            if (links.Count == 0) return new();
            if (named is not null)
                named.Tabs.AddRange(links);
            else if (allPairs && session.Windows.Count > 0)
                session.Windows[0].Tabs.AddRange(links);
            else
                session.Windows.Add(new Window { Tabs = links });
        }

        return session.TabCount > 0 && named?.Tabs.Count != 0 ? new() { session } : new();
    }

    private static List<Session> ReadIndented(string[] lines, string prefix, DateTime now, bool pairs, bool urlsOnly)
    {
        var twoLevels = lines.Any(line => line.StartsWith(prefix + prefix, StringComparison.Ordinal));
        var sessions = new List<Session>();
        var session = NewSession("Imported links", now);
        if (!twoLevels) sessions.Add(session);
        Window? folder = null;
        var tabLines = new List<string>();
        var depth = twoLevels ? 2 : 1;
        foreach (var line in lines)
        {
            var content = line;
            var level = 0;
            while (content.StartsWith(prefix, StringComparison.Ordinal))
            {
                content = content[prefix.Length..];
                level++;
            }
            if (level > depth || char.IsWhiteSpace(content[0])) return new();
            if (level == depth)
            {
                tabLines.Add(content);
                continue;
            }
            if (folder is not null)
            {
                folder.Tabs = ReadTabLines(tabLines, pairs, urlsOnly);
                if (folder.Tabs.Count == 0) return new();
                tabLines.Clear();
            }
            if (twoLevels && level == 0)
            {
                session = NewSession(content, now);
                sessions.Add(session);
                folder = null;
            }
            else
            {
                folder = new Window { Title = content };
                session.Windows.Add(folder);
            }
        }
        if (folder is null) return new();
        folder.Tabs = ReadTabLines(tabLines, pairs, urlsOnly);
        return folder.Tabs.Count > 0 ? sessions.Where(entry => entry.TabCount > 0).ToList() : new();
    }

    private static List<Tab> ReadTabLines(IEnumerable<string> lines, bool pairs, bool urlsOnly)
    {
        if (pairs)
        {
            var result = new List<Tab>();
            foreach (var pair in lines.Chunk(2))
            {
                if (pair.Length != 2 || !IsUrl(pair[1])) return new();
                result.Add(new Tab { Title = pair[0].Trim(), Url = pair[1].Trim() });
            }
            return result;
        }

        var tabs = new List<Tab>();
        string? title = null;
        foreach (var line in lines.Select(line => line.Trim()))
        {
            if (IsUrl(line))
            {
                tabs.Add(new Tab { Title = title ?? line, Url = line });
                title = null;
            }
            else if (!urlsOnly && title is null && !line.Contains("://"))
                title = line;
            else
                return new();
        }
        return title is null ? tabs : new();
    }

    private static bool IsUrl(string line)
    {
        var value = line.Trim();
        return !value.Any(char.IsWhiteSpace) && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" or "ftp" or "file" or "about" or "chrome" or "edge" or
                "chrome-extension" or "edge-extension" or "moz-extension";
    }

    private static Session NewSession(string title, DateTime now) => new()
    {
        Title = title, Created = now, LastChange = now, SessionType = Application.Data.SessionType.Saved
    };

    public static List<Tab> ReadMarkup(string input)
    {
        var tabs = ReadLinks(input, """<a\b[^>]*?\bhref\s*=\s*["'](?<url>[^"']+)["'][^>]*>(?<title>.*?)</a\s*>""",
            value => WebUtility.HtmlDecode(Regex.Replace(value, "<[^>]*>", "")), WebUtility.HtmlDecode);
        return tabs.Count > 0 ? tabs : ReadLinks(input, """\[(?<title>(?:\\.|[^\]\\])*)\]\((?:<(?<url>https?://[^\s>]+)>|(?<url>https?://[^\s)]+))\)""",
            value => Regex.Replace(value, @"\\([\[\]])", "$1"), value => value);
    }

    private static List<Tab> ReadLinks(string input, string pattern, Func<string, string> title,
        Func<string, string> url) => Regex.Matches(input, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline,
            TimeSpan.FromSeconds(1)).Select(match => new Tab
        {
            Title = title(match.Groups["title"].Value),
            Url = url(match.Groups["url"].Value)
        }).Where(tab => FileService.CanNavigate(tab.Url)).ToList();

    private static string Group(List<Session> sessions, Func<string?, string> sessionHeading,
        Func<string?, string> windowHeading, Func<Tab, string> renderTab, string separator = "\n") =>
        string.Join("\n\n", sessions.Select(session => sessionHeading(session.Title) + "\n\n" +
            string.Join("\n\n", session.Windows.Select(window =>
                windowHeading(window.Title) + "\n" + string.Join(separator, window.Tabs.Select(renderTab))))));

    private static string Csv(string? value)
    {
        value ??= string.Empty;
        // Neutralize text that spreadsheet software can interpret as a formula.
        if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string MarkdownUrl(string? url) => FileService.CanNavigate(url)
        ? url!.Replace("<", "%3C").Replace(">", "%3E").Replace("\r", "%0D").Replace("\n", "%0A")
        : "";

    private static string Line(string? value) => (value ?? "").Replace('\r', ' ').Replace('\n', ' ');
    private static string Encode(string? value) => WebUtility.HtmlEncode(value ?? "");
}
