using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KaiLocal
{
    internal sealed class WebAsset
    {
        public string Name { get; set; }
        public string Code { get; set; }
        public string Original { get; set; }
        public bool Style { get; set; }
        public bool Linked { get; set; }
    }

    internal sealed class WebProject
    {
        private readonly string target;
        private readonly string folder;
        private readonly string stem;
        private readonly bool memoryOnly;
        private readonly List<WebAsset> assets = new List<WebAsset>();
        private static readonly Regex Tag = new Regex(
            @"<!--(?:[\s\S]*?)(?:-->|\z)|<(?<tag>style|script)\b(?<attr>(?:[^>""']|""[^""]*""|'[^']*')*)>(?<code>[\s\S]*?)</\k<tag>\s*>|<(?<tag>link)\b(?<attr>(?:[^>""']|""[^""]*""|'[^']*')*)>",
            RegexOptions.IgnoreCase);

        private WebProject(string path, bool memoryOnly = false)
        {
            target = Path.GetFullPath(path);
            folder = Path.GetDirectoryName(target);
            stem = Path.GetFileNameWithoutExtension(target);
            this.memoryOnly = memoryOnly;
        }

        private static Match Attribute(string attributes, string name)
        {
            foreach (Match attribute in Regex.Matches(attributes, @"(?<key>[^\s=/>]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+)))?"))
            {
                if (!attribute.Groups["key"].Value.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                if (attribute.Groups[1].Success || attribute.Groups[2].Success || attribute.Groups[3].Success) return attribute;
            }
            return Match.Empty;
        }

        private static string Value(Match attribute)
        {
            return attribute.Success ? WebUtility.HtmlDecode(attribute.Groups.Cast<Group>().Skip(1).Take(3).First(g => g.Success).Value) : "";
        }

        private static string Link(string name) { return Uri.EscapeDataString(name); }

        private WebAsset Add(string code, bool style, string original)
        {
            string extension = style ? ".css" : original.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase) ? ".mjs" : ".js";
            string type = style ? "style" : "script";
            string hint = original.Length == 0 ? type : Regex.Replace(Path.GetFileNameWithoutExtension(original), @"[^\p{L}\p{Nd}_-]+", "-");
            if (hint.Length > 40) hint = hint.Substring(0, 40);
            if (hint.Length == 0) hint = type;
            string name = stem + "." + hint + extension;
            for (int i = 2; (!memoryOnly && File.Exists(Path.Combine(folder, name))) || assets.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); i++)
                name = stem + "." + hint + "-" + i + extension;
            var asset = new WebAsset { Code = code.Trim() + "\n", Name = name, Original = original, Style = style };
            assets.Add(asset);
            return asset;
        }

        private void ReadFences(string answer)
        {
            int previous = 0;
            var pattern = @"^[ \t]*(`{3,}|~{3,})[ \t]*([^\r\n]*)\r?\n([\s\S]*?)^[ \t]*\1[ \t]*(?=\r?$)";
            foreach (Match block in Regex.Matches(answer ?? "", pattern, RegexOptions.Multiline))
            {
                string intro = answer.Substring(previous, block.Index - previous).Trim();
                previous = block.Index + block.Length;
                string info = block.Groups[2].Value.Trim();
                string language = info.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                var filename = Regex.Matches(info + " " + intro.Split('\n').LastOrDefault(),
                    @"[\w./-]+\.(?:css|m?js)\b", RegexOptions.IgnoreCase).Cast<Match>().LastOrDefault();
                string hint = filename == null ? "" : filename.Value;
                bool style = language.Equals("css", StringComparison.OrdinalIgnoreCase) || hint.EndsWith(".css", StringComparison.OrdinalIgnoreCase);
                bool script = Regex.IsMatch(language, @"^(?:js|javascript|mjs|ecmascript)$", RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(hint, @"\.m?js$", RegexOptions.IgnoreCase);
                string code = block.Groups[3].Value;
                if (!Regex.IsMatch(language, @"^html5?$|^htm$", RegexOptions.IgnoreCase) && (style || script) && !string.IsNullOrWhiteSpace(code))
                    Add(code, style, hint.TrimStart('.', '/'));
            }
        }

        private string ReplaceTag(Match element)
        {
            string tag = element.Groups["tag"].Value.ToLowerInvariant();
            if (tag.Length == 0) return element.Value; // comment
            bool style = tag != "script";
            string attr = element.Groups["attr"].Value;
            var reference = Attribute(attr, tag == "link" ? "href" : "src");
            string type = Value(Attribute(attr, "type")).ToLowerInvariant();
            if (tag == "link" && !Value(Attribute(attr, "rel")).Split(' ').Contains("stylesheet", StringComparer.OrdinalIgnoreCase)) return element.Value;
            if (tag == "script" && type.Length > 0 && type != "module" &&
                !Regex.IsMatch(type, @"^(?:text|application)/(?:java|ecma)script$")) return element.Value;
            if (tag == "style" && type.Length > 0 && type != "text/css") return element.Value;
            if (reference.Success)
            {
                string value = Value(reference);
                if (value.Length == 0 || value.StartsWith("/") || value.StartsWith("#") || value.IndexOf(':') >= 0) return element.Value;
                string relative = value.Split('?', '#')[0].Replace('\\', '/').TrimStart('.', '/');
                var compatible = assets.Where(item => item.Style == style && (item.Original.Length > 0 || !item.Linked)).ToArray();
                var asset = compatible.FirstOrDefault(item => item.Original.Equals(relative, StringComparison.OrdinalIgnoreCase));
                if (asset == null) asset = compatible.FirstOrDefault(item => item.Original.Length > 0 &&
                    Path.GetFileName(item.Original).Equals(Path.GetFileName(relative), StringComparison.OrdinalIgnoreCase));
                if (asset == null) asset = compatible.FirstOrDefault(item => item.Original.Length == 0 &&
                    (style ? relative.EndsWith(".css", StringComparison.OrdinalIgnoreCase) : Regex.IsMatch(relative, @"\.m?js$", RegexOptions.IgnoreCase)));
                if (asset == null) return element.Value;
                if (asset.Original.Length == 0) asset.Original = relative;
                asset.Linked = true;
                string updated = attr.Substring(0, reference.Index) + (style ? "href" : "src") + "=\"" + Link(asset.Name) +
                    "\"" + attr.Substring(reference.Index + reference.Length);
                return tag == "script" ? "<script" + updated + "></script>" : "<link" + updated + ">";
            }
            string code = element.Groups["code"].Value;
            if (tag == "link" || string.IsNullOrWhiteSpace(code)) return element.Value;
            var inline = Add(code, style, "");
            inline.Linked = true;
            if (style) return "<link rel=\"stylesheet\" href=\"" + Link(inline.Name) + "\"" + attr + ">";
            return "<script src=\"" + Link(inline.Name) + "\"" + attr + "></script>";
        }

        private static string AppendBefore(string document, string closing, string text)
        {
            if (text.Length == 0) return document;
            int index = document.LastIndexOf(closing, StringComparison.OrdinalIgnoreCase);
            if (index < 0) index = document.LastIndexOf("</html>", StringComparison.OrdinalIgnoreCase);
            return document.Insert(index < 0 ? document.Length : index, text);
        }

        internal static string[] Export(string html, string answer, string path)
        {
            var project = new WebProject(path);
            return project.Write(project.Compose(html, answer));
        }

        internal static Dictionary<string, string> PreviewFiles(string html, string answer)
        {
            var project = new WebProject("index.html", true);
            string page = project.Compose(html, answer);
            var files = project.assets.ToDictionary(item => item.Name, item => item.Code, StringComparer.OrdinalIgnoreCase);
            files.Add("index.html", page);
            return files;
        }

        private string Compose(string html, string answer)
        {
            ReadFences(answer);
            string page = Tag.Replace(html, ReplaceTag);
            var loose = assets.Where(item => !item.Linked).ToArray();
            page = AppendBefore(page, "</head>", string.Concat(loose.Where(item => item.Style)
                .Select(item => "<link rel=\"stylesheet\" href=\"" + Link(item.Name) + "\">\n")));
            page = AppendBefore(page, "</body>", string.Concat(loose.Where(item => !item.Style)
                .Select(item => "<script" + (item.Name.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase) ? " type=\"module\"" : "") +
                    " src=\"" + Link(item.Name) + "\"></script>\n")));
            return page;
        }

        private string[] Write(string page)
        {
            var written = new List<string>();
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                foreach (WebAsset asset in assets)
                {
                    string path = Path.Combine(folder, asset.Name);
                    using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                    {
                        written.Add(path);
                        writer.Write(asset.Code);
                    }
                }
                File.WriteAllText(temp, page, new UTF8Encoding(true));
                if (File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
                return new[] { target }.Concat(written).ToArray();
            }
            catch
            {
                foreach (string file in written) RemovePartial(file);
                throw;
            }
            finally { RemovePartial(temp); }
        }

        private static void RemovePartial(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed partial class Studio
    {
        private void SaveWebProject(object sender, EventArgs e)
        {
            if (generation != null) { status.Text = "Poczekaj, aż model skończy odpowiedź."; return; }
            string source = transcript.SelectedText;
            string html = HtmlFiles.CompleteDocument(source);
            if (html == null && fullHtml != null)
            {
                html = fullHtml;
                source = "";
            }
            if (html == null)
            {
                Message reply;
                html = HtmlFiles.FindInChat(current, out reply);
                source = reply == null ? "" : reply.content;
            }
            if (html == null) status.Text = "Wybierz plik HTML albo odpowiedź modelu zawierającą kod strony.";
            if (html == null) return;
            using (var picker = new SaveFileDialog { Filter = "Projekt WWW (*.html)|*.html", DefaultExt = "html",
                AddExtension = true, OverwritePrompt = true, FileName = "index.html", Title = "Zapisz projekt HTML, CSS i JavaScript" })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    if (!HtmlFiles.IsHtml(picker.FileName)) throw new IOException("Wybierz nazwę pliku z rozszerzeniem .html.");
                    string[] paths = WebProject.Export(html, source, picker.FileName);
                    status.Text = paths.Length == 1 ? "Zapisano HTML. W kodzie nie było osobnych bloków CSS ani JavaScriptu."
                        : "Zapisano " + paths.Length + " połączone pliki · " + Path.GetDirectoryName(paths[0]);
                }
                catch (Exception error) { status.Text = "Zapis projektu: " + error.Message; }
            }
        }
    }
}
