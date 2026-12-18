using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Converge.Services
{
    // One thing the notices window lists: a component from the table in
    // THIRD-PARTY-NOTICES.md, or one of the further notice files.
    public sealed record NoticeEntry(
        string Title,
        string Summary,
        string? Version,
        string? Licence,
        string? Copyright,
        string? ProjectUrl,
        string Text);

    // Reads THIRD-PARTY-NOTICES.md and the notice files, which are embedded in the
    // executable (Converge.csproj, logical names under "Notices/") so they go with
    // every copy, trimmed and single-file. THIRD-PARTY-NOTICES.md is kept by hand
    // and is the one source: components come from its table, licence texts from its
    // licence sections, further notices from its list of files.
    public static partial class ThirdPartyNotices
    {
        public const string ResourcePrefix = "Notices/";
        public const string IndexFile = "THIRD-PARTY-NOTICES.md";

        // The entries from the embedded copies
        public static IReadOnlyList<NoticeEntry> Load() =>
            Parse(ReadResource(IndexFile) ?? "", ReadResource);

        // Components first, in table order, then the further notice files.
        // readFile gets a file name (no folder) and returns its text, or null when
        // the file is missing.
        public static IReadOnlyList<NoticeEntry> Parse(string markdown, Func<string, string?> readFile)
        {
            var sections = Sections(markdown);
            var entries = new List<NoticeEntry>();

            foreach (var cells in TableRows(sections.GetValueOrDefault("Components", "")))
            {
                if (cells.Length < 5)
                    continue;
                var (name, version, licence, copyright, url) = (cells[0], cells[1], cells[2], cells[3], cells[4]);
                entries.Add(new NoticeEntry(
                    name,
                    licence,
                    Dash(version),
                    licence,
                    Dash(copyright),
                    url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : null,
                    LicenceText(sections, name, licence)));
            }

            foreach (Match m in FileLine().Matches(sections.GetValueOrDefault("Further notices carried by components", "")))
            {
                var fileName = Path.GetFileName(m.Groups["path"].Value);
                var description = m.Groups["description"].Value.Trim();
                entries.Add(new NoticeEntry(
                    fileName,
                    $"Further notices - {description}",
                    null, null, null, null,
                    readFile(fileName) ?? $"{fileName} is missing from this copy of Converge."));
            }

            return entries;
        }

        // The licence section a table row points to. "MIT or Apache-2.0 (used here
        // under MIT)" means MIT. A section is matched on the licence's first word,
        // so "BSD-3-Clause" finds "BSD 3-Clause License (ANGLE)". Where two sections
        // share the word, each naming its component in brackets, the one whose
        // bracketed name is in the component's name wins: "libogg and libvorbis"
        // finds "BSD 3-Clause License (libogg and libvorbis)", not ANGLE's.
        private static string LicenceText(Dictionary<string, string> sections, string component, string licence)
        {
            var usedUnder = UsedUnder().Match(licence);
            var chosen = usedUnder.Success ? usedUnder.Groups[1].Value : licence;
            var key = FirstWord().Match(chosen).Value;

            var candidates = key.Length == 0
                ? []
                : sections.Keys.Where(h => h.StartsWith(key, StringComparison.OrdinalIgnoreCase) && h != "Components").ToList();
            var heading = candidates.FirstOrDefault(h => Bracketed(h) is string named && component.Contains(named, StringComparison.OrdinalIgnoreCase))
                ?? candidates.FirstOrDefault();

            return heading is null
                ? $"{licence}. There is no licence text to reproduce."
                : sections[heading];
        }

        // "BSD 3-Clause License (ANGLE)" --> "ANGLE"
        private static string? Bracketed(string heading)
        {
            var open = heading.LastIndexOf('(');
            return open >= 0 && heading.EndsWith(')') ? heading[(open + 1)..^1] : null;
        }

        // "## Heading" --> the text under it, up to the next heading
        private static Dictionary<string, string> Sections(string markdown)
        {
            var sections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string? heading = null;
            var body = new List<string>();

            void Flush()
            {
                if (heading is not null)
                    sections[heading] = string.Join('\n', body).Trim();
                body.Clear();
            }

            foreach (var line in markdown.Replace("\r\n", "\n").Split('\n'))
            {
                if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    Flush();
                    heading = line[3..].Trim();
                }
                else
                {
                    body.Add(line);
                }
            }
            Flush();
            return sections;
        }

        // Table rows after the header and the |---| line, split into trimmed cells
        private static IEnumerable<string[]> TableRows(string section) =>
            section.Split('\n')
                .Where(l => l.TrimStart().StartsWith('|'))
                .Skip(2)
                .Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray());

        private static string? Dash(string value) => value is "" or "-" ? null : value;

        private static string? ReadResource(string fileName)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourcePrefix + fileName);
            if (stream is null)
                return null;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        // "- [name](path) - description"
        [GeneratedRegex(@"^- \[[^\]]+\]\((?<path>[^)]+)\) - (?<description>.+)$", RegexOptions.Multiline)]
        private static partial Regex FileLine();

        [GeneratedRegex(@"used here under ([^)]+)\)", RegexOptions.IgnoreCase)]
        private static partial Regex UsedUnder();

        [GeneratedRegex(@"^[A-Za-z]+")]
        private static partial Regex FirstWord();
    }
}
