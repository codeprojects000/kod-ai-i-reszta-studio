using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Net;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace KaiLocal
{
    internal static class HtmlFiles
    {
        public const int ChatLimit = 16000;

        public static bool IsHtml(string path)
        {
            string extension = Path.GetExtension(path);
            return string.Equals(extension, ".html", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".htm", StringComparison.OrdinalIgnoreCase);
        }

        public static string Read(string path)
        {
            using (var file = File.OpenRead(path))
            {
                if (file.Length > 10 * 1024 * 1024) throw new IOException("Plik HTML przekracza 10 MB.");
                var utf8 = new UTF8Encoding(false, true);
                try
                {
                    using (var reader = new StreamReader(file, utf8, true, 4096, true)) return reader.ReadToEnd();
                }
                catch (DecoderFallbackException)
                {
                    file.Position = 0;
                    byte[] header = new byte[4096];
                    int count = file.Read(header, 0, header.Length);
                    var declared = Regex.Match(Encoding.ASCII.GetString(header, 0, count),
                        @"\bcharset\s*=\s*[""']?([a-z0-9._-]+)", RegexOptions.IgnoreCase);
                    Encoding legacy = Encoding.GetEncoding(1250);
                    if (declared.Success)
                    {
                        try { legacy = Encoding.GetEncoding(declared.Groups[1].Value); }
                        catch (ArgumentException) { }
                    }
                    file.Position = 0;
                    using (var reader = new StreamReader(file, legacy, true)) return reader.ReadToEnd();
                }
            }
        }

        public static string Excerpt(string source)
        {
            if (source.Length <= ChatLimit) return source;
            const string cut = "\n\n[Środek dokumentu pominięty przez STUDIO z powodu limitu załącznika.]\n\n";
            int first = 11000;
            int tail = source.Length - (ChatLimit - first - cut.Length);
            if (char.IsHighSurrogate(source[first - 1])) first--;
            if (char.IsLowSurrogate(source[tail])) tail++;
            return source.Substring(0, first) + cut + source.Substring(tail);
        }

        internal static string GeneratedFolder { get { return Path.Combine(Storage.Folder, "Wygenerowane HTML"); } }

        public static string CompleteDocument(string response, bool allowSnippet = true)
        {
            if (string.IsNullOrWhiteSpace(response)) return null;
            var fenced = Regex.Matches(response, @"^[ \t]*(`{3,}|~{3,})[ \t]*([^\r\n]*)\r?\n([\s\S]*?)^[ \t]*\1[ \t]*(?=\r?$)",
                RegexOptions.Multiline);
            foreach (Match block in fenced.Cast<Match>().Reverse())
            {
                string language = block.Groups[2].Value.Trim();
                if (language.Length != 0 && !Regex.IsMatch(language, @"^(?:html5?|htm)(?:\s|$)", RegexOptions.IgnoreCase)) continue;
                string html = DocumentIn(block.Groups[3].Value);
                if (html != null) return html;
            }
            string raw = FenceFree(response);
            string document = DocumentIn(raw);
            if (document != null) return document;
            if (!allowSnippet) return null;
            foreach (Match block in fenced.Cast<Match>().Reverse())
            {
                if (!Regex.IsMatch(block.Groups[2].Value.Trim(), @"^(?:html5?|htm)(?:\s|$)", RegexOptions.IgnoreCase)) continue;
                string html = WrapSnippet(block.Groups[3].Value);
                if (html != null) return html;
            }
            return WrapSnippet(raw);
        }

        private static string FenceFree(string text)
        {
            return Regex.Replace(text, @"^[ \t]*(`{3,}|~{3,})[^\r\n]*\r?\n[\s\S]*?^[ \t]*\1[ \t]*(?=\r?$)",
                "\n", RegexOptions.Multiline);
        }

        private const string RawHtml = @"<!--(?:[\s\S]*?)(?:-->|\z)|<(script|style|title|textarea)\b[^>]*>[\s\S]*?(?:</\1\s*>|\z)";
        private static string MaskRawHtml(string text)
        {
            return Regex.Replace(text, RawHtml, match => new string(' ', match.Length), RegexOptions.IgnoreCase);
        }

        private static string DocumentIn(string text)
        {
            string visible = MaskRawHtml(text);
            var open = Regex.Match(visible, @"(?:<!doctype\s+html\s*>\s*)?<html\b[^>]*>", RegexOptions.IgnoreCase);
            if (!open.Success) return null;
            var close = Regex.Match(visible.Substring(open.Index + open.Length), @"</html\s*>", RegexOptions.IgnoreCase);
            if (!close.Success) return null;
            string document = text.Substring(open.Index, open.Length + close.Index + close.Length).Trim();
            return (document.StartsWith("<!doctype", StringComparison.OrdinalIgnoreCase) ? "" : "<!doctype html>\n") + document + "\n";
        }

        private static string WrapSnippet(string text)
        {
            string value = text.Trim();
            if (!Regex.IsMatch(value, @"^<(?:[a-z][a-z0-9-]*\b|!--)", RegexOptions.IgnoreCase) || !value.EndsWith(">")) return null;
            if (Regex.IsMatch(value, @"</?(?:html|head|body)\b|<!doctype\b", RegexOptions.IgnoreCase)) return null;
            string visible = MaskRawHtml(value);
            foreach (Match block in Regex.Matches(value, RawHtml, RegexOptions.IgnoreCase))
                if (!block.Value.EndsWith("-->") && !Regex.IsMatch(block.Value, @"</(?:script|style|title|textarea)\s*>$", RegexOptions.IgnoreCase)) return null;
            var tags = Regex.Matches(visible, @"<(/?)([a-z][a-z0-9-]*)\b(?:[^>""']|""[^""]*""|'[^']*')*>", RegexOptions.IgnoreCase);
            var open = new System.Collections.Generic.Stack<string>();
            foreach (Match tag in tags)
            {
                string name = tag.Groups[2].Value.ToLowerInvariant();
                if (tag.Groups[1].Length > 0)
                {
                    if (open.Count == 0 || open.Pop() != name) return null;
                }
                else if (!Regex.IsMatch(name, @"^(?:area|base|br|col|embed|hr|img|input|link|meta|param|source|track|wbr)$") &&
                    !tag.Value.EndsWith("/>")) open.Push(name);
            }
            if (tags.Count == 0 || open.Count != 0) return null;
            return "<!doctype html>\n<html lang=\"pl\">\n<head><meta charset=\"utf-8\"><title>STUDIO</title></head>\n<body>\n" +
                value + "\n</body>\n</html>\n";
        }

        public static string FindInChat(Conversation chat, out Message reply)
        {
            foreach (bool allowSnippet in new[] { false, true })
            foreach (Message item in chat.Messages.Where(m => m.role == "assistant").Reverse())
            {
                string html = CompleteDocument(item.content, allowSnippet);
                if (html != null) { reply = item; return html; }
            }
            reply = null;
            return null;
        }

        public static string SaveGenerated(string html, string folder)
        {
            var title = Regex.Match(html, @"<title\b[^>]*>([^<]*)</title\s*>", RegexOptions.IgnoreCase);
            string raw = title.Success ? WebUtility.HtmlDecode(title.Groups[1].Value) : "";
            string slug = Regex.Replace(raw.ToLowerInvariant(), @"[^\p{L}\p{Nd}]+", "-").Trim('-');
            if (slug.Length > 48) slug = slug.Substring(0, 48).TrimEnd('-');
            if (slug.Length == 0) slug = "strona";
            string name = slug + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 6) + ".html";
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(file, new UTF8Encoding(true)))
                    writer.Write(html);
                File.Move(temp, Path.Combine(folder, name));
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return name;
        }
    }

    internal sealed partial class Studio
    {
        private string fullHtml;
        private Button createHtmlButton;

        private string GeneratedHtmlPath(Message reply)
        {
            if (reply == null || string.IsNullOrEmpty(reply.HtmlFile) || Path.GetFileName(reply.HtmlFile) != reply.HtmlFile || !HtmlFiles.IsHtml(reply.HtmlFile)) return null;
            string path = Path.Combine(HtmlFiles.GeneratedFolder, reply.HtmlFile);
            return File.Exists(path) ? path : null;
        }

        private void OpenGeneratedFolder(object sender, EventArgs e)
        {
            try
            {
                Directory.CreateDirectory(HtmlFiles.GeneratedFolder);
                using (var opened = Process.Start(new ProcessStartInfo(HtmlFiles.GeneratedFolder) { UseShellExecute = true })) { }
            }
            catch (Exception error) { status.Text = "Folder HTML: " + error.Message; }
        }

        private bool SaveHtmlReply(Message reply, string html = null)
        {
            try
            {
                html = html ?? HtmlFiles.CompleteDocument(reply.content);
                if (html == null)
                {
                    status.Text = "Odpowiedź nie zawiera kompletnego HTML. Poproś o krótszą stronę albo zwiększ kontekst.";
                    return false;
                }
                string file = HtmlFiles.SaveGenerated(html, HtmlFiles.GeneratedFolder);
                if (reply != null) reply.HtmlFile = file;
                status.Text = "Zapisano " + file + " · Narzędzia → Wygenerowane pliki HTML";
                return true;
            }
            catch (Exception error) { status.Text = "Zapis HTML: " + error.Message; return false; }
        }

        private void SaveLastHtml(object sender, EventArgs e)
        {
            if (generation != null) return;
            Message reply;
            string html = PickChatHtml(out reply);
            if (html == null || !SaveHtmlReply(reply, html)) return;
            if (reply != null) { Save(); Render(); }
        }

        private void CopyChatHtml(object sender, EventArgs e)
        {
            Message reply;
            string html = PickChatHtml(out reply);
            if (html == null) return;
            try { Clipboard.SetText(html); status.Text = "Kod HTML skopiowany do schowka."; }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = "Schowek jest zajęty. Spróbuj ponownie."; }
        }

        private string PickChatHtml(out Message reply)
        {
            if (transcript.SelectionLength > 0)
            {
                string selected = HtmlFiles.CompleteDocument(transcript.SelectedText);
                if (selected != null) { reply = null; return selected; }
            }
            string html = HtmlFiles.FindInChat(current, out reply);
            if (html == null) status.Text = "W tej rozmowie nie ma gotowego kodu HTML do zapisania.";
            return html;
        }

        private void AttachHtml(string path)
        {
            try
            {
                string html = HtmlFiles.Read(path);
                if (string.IsNullOrWhiteSpace(html)) throw new IOException("Plik HTML jest pusty.");
                string excerpt = HtmlFiles.Excerpt(html);
                SetAttachment(Path.GetFileName(path), excerpt);
                fullHtml = html;
                UpdateAttachmentLine();
                status.Text = html.Length <= HtmlFiles.ChatLimit ? "HTML dodany. Możesz zapytać o kod albo otworzyć podgląd w Narzędziach."
                    : string.Format("Pełny HTML w podglądzie. Do czatu trafi początek i koniec pliku ({0:N0} z {1:N0} znaków).", excerpt.Length, html.Length);
                compose.Focus();
            }
            catch (Exception error) { status.Text = "HTML: " + error.Message; }
        }
    }
}
