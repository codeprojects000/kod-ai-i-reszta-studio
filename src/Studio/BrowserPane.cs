using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace KaiLocal
{
    internal sealed class GamePreview : UserControl
    {
        private readonly WebView2 view = new WebView2 { Dock = DockStyle.Fill };
        private readonly TextBox report = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        private readonly TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        private readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
        private Dictionary<string, string> virtualFiles;
        private string host, directory, entry;
        private Task initialization;
        private bool closing;
        internal Task<string> Evaluate(string script) { return view.CoreWebView2.ExecuteScriptAsync(script); }
        internal string Diagnostics { get { return report.Text; } }

        internal GamePreview(Color foreground, Color background, Color field,
            Action openFile, Action toggleSize, Action close, Action sendReport)
        {
            BackColor = background;
            ForeColor = foreground;
            report.BackColor = field;
            report.ForeColor = foreground;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            foreach (var item in new[]
            {
                new KeyValuePair<string, Action>("HTML…", openFile),
                new KeyValuePair<string, Action>("Restart", Restart),
                new KeyValuePair<string, Action>("Konsola", ToggleDiagnostics),
                new KeyValuePair<string, Action>("Błąd do czatu", sendReport),
                new KeyValuePair<string, Action>("Powiększ", toggleSize),
                new KeyValuePair<string, Action>("Zamknij", close)
            })
            {
                var button = new Button { Text = item.Key, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Height = 28, FlatStyle = FlatStyle.Flat,
                    BackColor = field, ForeColor = foreground, Margin = new Padding(2) };
                button.FlatAppearance.BorderColor = field;
                button.Click += delegate { item.Value(); };
                toolbar.Controls.Add(button);
            }
            layout.Controls.Add(toolbar, 0, 0);
            layout.Controls.Add(view, 0, 1);
            layout.Controls.Add(report, 0, 2);
            Controls.Add(layout);
        }

        internal async Task LoadProject(Dictionary<string, string> files, string root, string page)
        {
            if (closing) return;
            if (initialization == null) initialization = Initialize();
            try { await initialization; }
            catch { initialization = null; throw; }
            if (closing) return;
            virtualFiles = files;
            directory = root;
            entry = page;
            host = "p-" + Guid.NewGuid().ToString("N") + ".studio-preview.test";
            Restart();
        }

        private async Task Initialize()
        {
            var data = Path.Combine(Path.GetTempPath(), "STUDIO-WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(null, data);
            if (closing) return;
            await view.EnsureCoreWebView2Async(environment);
            if (closing) return;
            var core = view.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = true;
            core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e)
            {
                if (!IsPreviewUrl(e.Uri)) { e.Cancel = true; Log("Nawigacja poza podgląd: " + e.Uri); }
            };
            core.FrameNavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e)
            {
                if (!IsPreviewUrl(e.Uri)) e.Cancel = true;
            };
            core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            core.DownloadStarting += delegate(object sender, CoreWebView2DownloadStartingEventArgs e) { e.Cancel = true; };
            core.PermissionRequested += delegate(object sender, CoreWebView2PermissionRequestedEventArgs e)
            { e.State = CoreWebView2PermissionState.Deny; };
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += SupplyResource;
            core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e)
            {
                if (e.IsSuccess) view.Focus();
                else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Log("Wczytywanie: " + e.WebErrorStatus);
            };
            core.WebMessageReceived += delegate(object sender, CoreWebView2WebMessageReceivedEventArgs e)
            {
                if (!IsPreviewUrl(e.Source)) return;
                try { Log(e.TryGetWebMessageAsString()); }
                catch (ArgumentException) { }
            };
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                @"(()=>{const send=window.chrome.webview.postMessage.bind(window.chrome.webview);
                    for(const k of ['log','warn','error']){const original=console[k].bind(console);console[k]=(...args)=>{
                        try{send(k+': '+args.map(x=>typeof x==='string'?x:JSON.stringify(x)).join(' '));}catch(e){}
                        original(...args);
                    };}
                    window.addEventListener('error',e=>send('Błąd JS: '+(e.message||((e.target||{}).src||'ładowanie zasobu'))),true);
                    window.addEventListener('unhandledrejection',e=>send('Błąd JS: '+String(e.reason)));
                })();");
        }

        private bool IsPreviewUrl(string url)
        {
            Uri uri;
            return host != null && Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == "https" &&
                uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && uri.IsDefaultPort;
        }

        private void SupplyResource(object sender, CoreWebView2WebResourceRequestedEventArgs request)
        {
            string url = request.Request.Uri;
            if (!IsPreviewUrl(url))
            {
                request.Response = Response(new byte[0], 403, "Blocked", "text/plain");
                Log("Zewnętrzny adres zablokowany: " + url);
                return;
            }
            var uri = new Uri(url);
            string name = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
            string mime = ResourceType(name);
            byte[] data = null;
            try
            {
                string text;
                if (virtualFiles != null && virtualFiles.TryGetValue(name, out text)) data = Encoding.UTF8.GetBytes(text);
                else if (directory != null && mime != null) data = ReadLocalResource(directory, name);
            }
            catch (IOException) { Log("Nie można odczytać: " + name); }
            catch (ArgumentException) { Log("Nieprawidłowa ścieżka: " + name); }
            catch (UnauthorizedAccessException) { Log("Brak dostępu: " + name); }
            catch (System.Security.SecurityException) { Log("Brak dostępu: " + name); }
            if (data == null || mime == null)
            {
                request.Response = Response(new byte[0], 404, "Not Found", "text/plain");
                if (name != "favicon.ico") Log("Brak pliku: " + name);
                return;
            }
            request.Response = Response(data, 200, "OK", mime);
        }

        private CoreWebView2WebResourceResponse Response(byte[] content, int code, string reason, string contentType)
        {
            string headers = "Content-Type: " + contentType + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n";
            if (contentType.StartsWith("text/html", StringComparison.Ordinal))
            {
                headers += "Content-Security-Policy: default-src 'self' data: blob:; script-src 'self' 'unsafe-inline' blob:; " +
                    "style-src 'self' 'unsafe-inline'; connect-src 'self'; object-src 'none'; form-action 'none'; base-uri 'none'\r\n";
            }
            return view.CoreWebView2.Environment.CreateWebResourceResponse(new MemoryStream(content, false), code, reason, headers);
        }

        internal static byte[] ReadLocalResource(string root, string name)
        {
            string[] parts = name.Split('/');
            if (parts.Any(part => part.Length == 0 || part.StartsWith(".") || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                part.TrimEnd(' ', '.') != part)) return null;
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) return null;
            string path = root;
            foreach (string part in parts)
            {
                path = Path.Combine(path, part);
                if (!File.Exists(path) && !Directory.Exists(path)) return null;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
            }
            if (!File.Exists(path) || new FileInfo(path).Length > 32L * 1024 * 1024) return null;
            return File.ReadAllBytes(path);
        }

        private static string ResourceType(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".html": case ".htm": return "text/html; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".js": case ".mjs": return "text/javascript; charset=utf-8";
                case ".json": case ".gltf": return "application/json";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".svg": return "image/svg+xml";
                case ".webp": return "image/webp";
                case ".gif": return "image/gif";
                case ".ico": return "image/x-icon";
                case ".mp3": return "audio/mpeg";
                case ".ogg": return "audio/ogg";
                case ".wav": return "audio/wav";
                case ".mp4": return "video/mp4";
                case ".webm": return "video/webm";
                case ".woff": return "font/woff";
                case ".woff2": return "font/woff2";
                case ".glb": case ".bin": return "application/octet-stream";
                case ".wasm": return "application/wasm";
                case ".txt": return "text/plain; charset=utf-8";
                default: return null;
            }
        }

        private void Log(string message)
        {
            if (closing || string.IsNullOrWhiteSpace(message) || reported.Count >= 240) return;
            if (message.Length > 450) message = message.Substring(0, 450) + "…";
            if (reported.Add(message)) report.AppendText(message + Environment.NewLine);
        }

        private void ToggleDiagnostics()
        {
            layout.RowStyles[2].Height = layout.RowStyles[2].Height == 0 ? 108 : 0;
        }

        private void Restart()
        {
            if (view.CoreWebView2 == null || host == null) return;
            reported.Clear();
            report.Clear();
            view.CoreWebView2.Navigate("https://" + host + "/" + Uri.EscapeDataString(entry) + "?start=" + Guid.NewGuid().ToString("N"));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) closing = true;
            base.Dispose(disposing);
        }
    }

    internal sealed partial class Studio
    {
        private SplitContainer previewSplit;
        private GamePreview game;
        private bool openingPreview;

        private void BuildBrowserPane(Control container)
        {
            previewSplit = new SplitContainer
            {
                Dock = DockStyle.Fill, Panel2Collapsed = true, BackColor = Edge, SplitterWidth = 5
            };
            previewSplit.Panel1.Controls.Add(transcript);
            container.Controls.Add(previewSplit);
        }

        private async void PlayChatPage(object sender, EventArgs e)
        {
            if (openingPreview) return;
            string source = transcript.SelectedText;
            string html = HtmlFiles.CompleteDocument(source);
            if (html == null && fullHtml != null) { html = fullHtml; source = null; }
            if (html == null)
            {
                Message reply;
                html = HtmlFiles.FindInChat(current, out reply);
                source = reply == null ? null : reply.content;
            }
            if (html == null) { OpenLocalPage(); return; }
            try { await ShowGame(WebProject.PreviewFiles(html, source), null, "index.html"); }
            catch (Exception error) { status.Text = "Podgląd: " + error.Message; }
        }

        private async void OpenLocalPage()
        {
            if (openingPreview) return;
            using (var picker = new OpenFileDialog { Filter = "Dokument HTML|*.html;*.htm", Title = "Wybierz stronę gry lub programu" })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string name = Path.GetFileName(picker.FileName);
                    var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { name, HtmlFiles.Read(picker.FileName) } };
                    await ShowGame(files, Path.GetDirectoryName(picker.FileName), name);
                }
                catch (Exception error) { status.Text = "Podgląd: " + error.Message; }
            }
        }

        private async void PreviewEditedPage(string html)
        {
            if (openingPreview) return;
            try { await ShowGame(WebProject.PreviewFiles(html, null), null, "index.html"); }
            catch (Exception error) { status.Text = "Podgląd: " + error.Message; }
        }

        private async Task ShowGame(Dictionary<string, string> files, string folder, string page)
        {
            openingPreview = true;
            try
            {
                if (game == null)
                {
                    game = new GamePreview(Ink, Panel, Field, OpenLocalPage, delegate
                    {
                        previewSplit.Panel1Collapsed = !previewSplit.Panel1Collapsed;
                        if (!previewSplit.Panel1Collapsed) previewSplit.SplitterDistance = Math.Max(150, previewSplit.Width / 3);
                    }, CloseGame, ForwardGameReport);
                    previewSplit.Panel2.Controls.Add(game);
                    game.Dock = DockStyle.Fill;
                }
                if (previewSplit.Panel2Collapsed)
                {
                    previewSplit.Panel2Collapsed = false;
                    previewSplit.Panel1Collapsed = previewSplit.Width < 660;
                    if (!previewSplit.Panel1Collapsed)
                        previewSplit.SplitterDistance = Math.Max(220, previewSplit.Width / 3);
                }
                status.Text = "Uruchamiam podgląd w STUDIO…";
                await game.LoadProject(files, folder, page);
                if (!IsDisposed && game != null) status.Text = "Podgląd działa · Konsola pokazuje błędy i brakujące pliki.";
            }
            catch (Exception)
            {
                if (!IsDisposed && game != null) CloseGame();
                throw;
            }
            finally { openingPreview = false; }
        }

        private void CloseGame()
        {
            if (game != null) { game.Dispose(); game = null; }
            previewSplit.Panel1Collapsed = false;
            previewSplit.Panel2Collapsed = true;
        }

        private void ForwardGameReport()
        {
            if (game == null || string.IsNullOrWhiteSpace(game.Diagnostics))
            { status.Text = "Konsola jest pusta."; return; }
            if (generation != null) { status.Text = "Poczekaj, aż model skończy odpowiedź."; return; }
            string text = game.Diagnostics;
            if (text.Length > 5000) text = text.Substring(text.Length - 5000);
            if (previewSplit.Panel1Collapsed) previewSplit.Panel1Collapsed = false;
            compose.AppendText((compose.TextLength == 0 ? "" : Environment.NewLine) +
                "Pomóż poprawić stronę. Komunikaty z podglądu:" + Environment.NewLine + text);
            compose.Focus();
            status.Text = "Dodano komunikaty do pola wiadomości. Możesz je sprawdzić przed wysłaniem.";
        }
    }
}
