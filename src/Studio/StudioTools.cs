using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KaiLocal
{
    internal sealed partial class Studio
    {
        private async void OpenModelManager(object sender, EventArgs e)
        {
            using (var dialog = LabDialog("Modele Ollamy", 690, 474))
            {
                var root = Grid(1, 5, new Padding(14));
                Rows(root, -1, 32, 39, 29, 33);
                dialog.Controls.Add(root);
                var items = new ListBox { Dock = DockStyle.Fill, BackColor = Field, ForeColor = Ink, IntegralHeight = false };
                var name = LabInput("gemma3:4b", "Tag modelu Ollama");
                var report = LabelFor("", 10, Muted);
                var progress = new ProgressBar { Dock = DockStyle.Fill };
                root.Controls.Add(items, 0, 0);
                root.Controls.Add(name, 0, 1);
                var actions = Toolbar();
                root.Controls.Add(actions, 0, 2);
                root.Controls.Add(report, 0, 3);
                root.Controls.Add(progress, 0, 4);
                CancellationTokenSource download = null;
                bool closeWhenFinished = false;
                bool changed = false;
                Func<Task> load = async delegate
                {
                    try
                    {
                        var models = await ollama.Models();
                        if (dialog.IsDisposed) return;
                        items.Items.Clear();
                        using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                        foreach (var item in models)
                        {
                            if (dialog.IsDisposed) return;
                            string supports = " · typ niedostępny";
                            try { supports = await ollama.SupportsVision(item.name, limit.Token) ? " · obrazy i tekst" : " · bez obrazów"; }
                            catch (IOException) { }
                            catch (OperationCanceledException) { }
                            catch (System.Net.Http.HttpRequestException) { }
                            catch (ArgumentException) { }
                            if (!dialog.IsDisposed) items.Items.Add(item + supports);
                        }
                    }
                    catch (Exception error) { if (!dialog.IsDisposed) report.Text = "Ollama: " + error.Message; }
                };
                var stopPull = ButtonFor("Anuluj pobieranie", delegate { if (download != null) download.Cancel(); }, 143);
                stopPull.Enabled = false;
                Button fetch = null;
                fetch = ButtonFor("Pobierz model", async delegate
                {
                    if (download != null) return;
                    string tag = name.Text.Trim();
                    if (!Regex.IsMatch(tag, @"\A[a-zA-Z0-9][a-zA-Z0-9._/-]*(?::[a-zA-Z0-9][a-zA-Z0-9._-]*)?\z") ||
                        tag.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase) || tag.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase))
                    { report.Text = "Wpisz tag lokalnego modelu, np. gemma3:4b."; return; }
                    download = new CancellationTokenSource();
                    var token = download.Token;
                    fetch.Enabled = false;
                    stopPull.Enabled = true;
                    report.Text = "Pobieram " + tag + " przez Ollamę…";
                    progress.Value = 0;
                    try
                    {
                        var updates = new Progress<PullUpdate>(item =>
                        {
                            if (dialog.IsDisposed || download == null || token.IsCancellationRequested) return;
                            if (item.total > 0)
                            {
                                progress.Value = Math.Max(0, Math.Min(100, (int)(item.completed * 100.0 / item.total)));
                                report.Text = string.Format("Warstwa modelu · {0:0.0} / {1:0.0} MB", item.completed / 1e6, item.total / 1e6);
                            }
                            else report.Text = item.status;
                        });
                        await ollama.Pull(tag, ((IProgress<PullUpdate>)updates).Report, token);
                        changed = true;
                        progress.Value = 100;
                        await load();
                        report.Text = "Model gotowy: " + tag;
                    }
                    catch (Exception error)
                    {
                        if (!dialog.IsDisposed) report.Text = token.IsCancellationRequested ? "Pobieranie przerwane." : "Ollama: " + error.Message;
                    }
                    finally
                    {
                        download.Dispose();
                        download = null;
                        if (!dialog.IsDisposed)
                        {
                            fetch.Enabled = true; stopPull.Enabled = false;
                            if (closeWhenFinished) dialog.Close();
                        }
                    }
                }, 119, true);
                actions.Controls.Add(fetch);
                actions.Controls.Add(stopPull);
                actions.Controls.Add(ButtonFor("Odśwież", async delegate { if (download == null) await load(); }, 89));
                dialog.Shown += async delegate { await load(); };
                dialog.FormClosing += delegate(object closeSender, FormClosingEventArgs close)
                {
                    if (download == null) return;
                    close.Cancel = true;
                    closeWhenFinished = true;
                    download.Cancel();
                };
                dialog.ShowDialog(this);
                if (changed) await RefreshModels(false);
            }
        }

        private void OpenHtmlPreview(object sender, EventArgs e)
        {
            Message answer = null;
            string source = fullHtml;
            string label = fullHtml == null ? "Kod z czatu" : documentName;
            if (source == null)
            {
                source = HtmlFiles.FindInChat(current, out answer);
                string saved = GeneratedHtmlPath(answer);
                if (saved != null)
                {
                    try { source = HtmlFiles.Read(saved); label = Path.GetFileName(saved); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                if (source == null) label = "Otwórz plik lub wklej kod HTML";
            }
            using (var dialog = LabDialog("Podgląd kodu HTML", 830, 570))
            {
                var root = Grid(1, 3, new Padding(14));
                Rows(root, 33, -1, 41);
                dialog.Controls.Add(root);
                var editor = MultilineInput(source ?? "", "Kod HTML");
                editor.Font = new Font("Consolas", 11);
                editor.WordWrap = false;
                editor.AcceptsTab = true;
                editor.ScrollBars = ScrollBars.Both;
                var header = Toolbar();
                var fileLabel = SmallLabel(label, 305);
                header.Controls.Add(fileLabel);
                root.Controls.Add(header, 0, 0);
                root.Controls.Add(editor, 0, 1);
                var actions = Toolbar();
                root.Controls.Add(actions, 0, 2);
                Action<string> open = delegate(string path)
                {
                    try
                    {
                        editor.Text = HtmlFiles.Read(path);
                        fileLabel.Text = Path.GetFileName(path);
                    }
                    catch (Exception error) { MessageBox.Show(dialog, error.Message, "Otwieranie HTML"); }
                };
                actions.Controls.Add(ButtonFor("Otwórz HTML…", delegate
                {
                    using (var picker = new OpenFileDialog { Filter = "Dokument HTML|*.html;*.htm" })
                        if (picker.ShowDialog(dialog) == DialogResult.OK) open(picker.FileName);
                }, 131));
                editor.AllowDrop = true;
                editor.DragEnter += delegate(object control, DragEventArgs drag)
                {
                    drag.Effect = HtmlFiles.IsHtml(DroppedAttachment(drag.Data)) ? DragDropEffects.Copy : DragDropEffects.None;
                };
                editor.DragDrop += delegate(object control, DragEventArgs drag)
                {
                    string path = DroppedAttachment(drag.Data);
                    if (HtmlFiles.IsHtml(path)) open(path);
                };
                string edited = null;
                actions.Controls.Add(ButtonFor("Uruchom w STUDIO", delegate
                {
                    if (string.IsNullOrWhiteSpace(editor.Text)) return;
                    edited = editor.Text;
                    dialog.Close();
                }, 180, true));
                actions.Controls.Add(ButtonFor("Zapisz HTML", delegate
                {
                    using (var picker = new SaveFileDialog { Filter = "Dokument HTML|*.html", FileName = "studio.html" })
                        if (picker.ShowDialog(dialog) == DialogResult.OK)
                            try { File.WriteAllText(picker.FileName, editor.Text, new UTF8Encoding(false)); }
                            catch (IOException error) { MessageBox.Show(dialog, error.Message, "Zapis HTML"); }
                }, 122));
                dialog.ShowDialog(this);
                if (edited != null) PreviewEditedPage(edited);
            }
        }

        private void OpenCrop(object sender, EventArgs e)
        {
            if (image == null || generation != null) return;
            using (var encoded = new MemoryStream(image))
            using (var decoded = Image.FromStream(encoded))
            using (var source = new Bitmap(decoded))
            using (var dialog = LabDialog("Kadrowanie obrazu", 780, 575))
            {
                var root = Grid(2, 3, new Padding(12));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 69));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 31));
                Rows(root, 30, -1, 43);
                dialog.Controls.Add(root);
                root.Controls.Add(LabelFor("Przeciągnij myszą po fragmencie, który chcesz wysłać.", 10, Ink), 0, 0);
                root.Controls.Add(LabelFor("Powiększenie", 10, Ink), 1, 0);
                var preview = new PictureBox { Dock = DockStyle.Fill, Image = source, SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = Field, Cursor = Cursors.Cross };
                var detail = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Field };
                root.Controls.Add(preview, 0, 1);
                root.Controls.Add(detail, 1, 1);
                Rectangle crop = Rectangle.Empty;
                Point anchor = Point.Empty;
                Action<Point> set = delegate(Point end)
                {
                    crop = Rectangle.FromLTRB(Math.Min(anchor.X, end.X), Math.Min(anchor.Y, end.Y), Math.Max(anchor.X, end.X), Math.Max(anchor.Y, end.Y));
                    preview.Invalidate();
                };
                preview.MouseDown += delegate(object control, MouseEventArgs click)
                {
                    if (click.Button != MouseButtons.Left) return;
                    anchor = click.Location;
                    preview.Capture = true;
                    set(anchor);
                };
                preview.MouseMove += delegate(object control, MouseEventArgs move) { if (preview.Capture) set(move.Location); };
                preview.MouseUp += delegate(object control, MouseEventArgs up)
                {
                    if (!preview.Capture) return;
                    set(up.Location);
                    preview.Capture = false;
                    if (detail.Image != null) { detail.Image.Dispose(); detail.Image = null; }
                    Rectangle pixels = SourceCrop(preview.ClientSize, source.Size, crop);
                    if (pixels.Width > 3 && pixels.Height > 3)
                        detail.Image = source.Clone(pixels, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                };
                preview.Paint += delegate(object control, PaintEventArgs paint)
                {
                    if (crop.Width < 1 || crop.Height < 1) return;
                    using (var pen = new Pen(Color.Gold, 2)) paint.Graphics.DrawRectangle(pen, crop);
                };
                var actions = Toolbar();
                root.Controls.Add(actions, 0, 2);
                root.SetColumnSpan(actions, 2);
                actions.Controls.Add(ButtonFor("Załącz zaznaczenie", delegate
                {
                    Rectangle pixels = SourceCrop(preview.ClientSize, source.Size, crop);
                    if (pixels.Width < 4 || pixels.Height < 4) return;
                    using (var selection = source.Clone(pixels, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                        StageImage(selection, imageName + " (wycinek)");
                    dialog.Close();
                }, 160, true));
                actions.Controls.Add(ButtonFor("Wyczyść wybór", delegate
                {
                    if (detail.Image != null) { detail.Image.Dispose(); detail.Image = null; }
                    crop = Rectangle.Empty; preview.Invalidate();
                }, 126));
                dialog.ShowDialog(this);
                if (detail.Image != null) detail.Image.Dispose();
            }
        }

        internal static Rectangle SourceCrop(Size area, Size image, Rectangle selection)
        {
            double scale = Math.Min((double)area.Width / image.Width, (double)area.Height / image.Height);
            if (scale <= 0) return Rectangle.Empty;
            double left = (area.Width - image.Width * scale) / 2;
            double top = (area.Height - image.Height * scale) / 2;
            return Rectangle.Intersect(new Rectangle(Point.Empty, image), Rectangle.FromLTRB(
                (int)Math.Floor((selection.Left - left) / scale), (int)Math.Floor((selection.Top - top) / scale),
                (int)Math.Ceiling((selection.Right - left) / scale), (int)Math.Ceiling((selection.Bottom - top) / scale)));
        }

        private void OpenConversationTree(object sender, EventArgs e)
        {
            var available = chats.Where(item => item.ProjectId == settings.ActiveProject).ToArray();
            using (var dialog = LabDialog("Drzewo rozmów", 960, 600))
            {
                var root = Grid(3, 3, new Padding(12));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 245));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                Rows(root, 30, -1, 41);
                dialog.Controls.Add(root);
                var tree = new TreeView { Dock = DockStyle.Fill, BackColor = Field, ForeColor = Ink, HideSelection = false };
                var nodes = available.ToDictionary(item => item.Id, item => new TreeNode(item.Name) { Tag = item });
                foreach (var item in available)
                {
                    var node = nodes[item.Id];
                    TreeNode parent;
                    if (!string.IsNullOrEmpty(item.ParentId) && item.ParentId != item.Id && nodes.TryGetValue(item.ParentId, out parent))
                        parent.Nodes.Add(node);
                    else tree.Nodes.Add(node);
                }
                tree.ExpandAll();
                var left = MultilineInput("", "Rozmowa A", true);
                var right = MultilineInput("", "Rozmowa B", true);
                var a = LabelFor("A · bieżąca rozmowa", 10, Accent);
                var b = LabelFor("B · wybrana rozmowa", 10, Accent);
                root.Controls.Add(LabelFor("Kliknij odnogę", 10, Ink), 0, 0);
                root.Controls.Add(a, 1, 0);
                root.Controls.Add(b, 2, 0);
                root.Controls.Add(tree, 0, 1);
                root.Controls.Add(left, 1, 1);
                root.Controls.Add(right, 2, 1);
                Func<Conversation, string> plain = chat => string.Join("\r\n\r\n", chat.Messages.Select(item =>
                    (item.role == "user" ? "TY" : ModelLabel) + "\r\n" + item.content.Replace("\r\n", "\n").Replace("\n", "\r\n")));
                left.Text = plain(current);
                tree.AfterSelect += delegate
                {
                    var selected = (Conversation)tree.SelectedNode.Tag;
                    b.Text = selected.ForkAt > 0 ? "B · odgałęzienie po wiadomości " + selected.ForkAt : "B · wybrana rozmowa";
                    right.Text = plain(selected);
                };
                var actions = Toolbar();
                root.Controls.Add(actions, 0, 2);
                root.SetColumnSpan(actions, 3);
                actions.Controls.Add(ButtonFor("Ustaw jako A", delegate
                {
                    if (tree.SelectedNode == null) return;
                    left.Text = plain((Conversation)tree.SelectedNode.Tag);
                    a.Text = "A · przypięta rozmowa";
                }, 122));
                actions.Controls.Add(ButtonFor("Otwórz wybraną", delegate
                {
                    if (tree.SelectedNode == null) return;
                    SelectChat((Conversation)tree.SelectedNode.Tag);
                    dialog.Close();
                }, 137, true));
                if (tree.Nodes.Count > 0) tree.SelectedNode = tree.Nodes[0];
                dialog.ShowDialog(this);
            }
        }
    }
}
