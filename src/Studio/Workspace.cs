using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KaiLocal
{
    internal static class DocumentSearch
    {
        private static readonly string[] Extensions = { ".txt", ".md", ".csv", ".log", ".json", ".html", ".cs", ".py", ".js", ".css", ".xml", ".yaml", ".yml", ".sql" };

        private static IEnumerable<string> Walk(string root)
        {
            if (!Directory.Exists(root)) yield break;
            var pending = new Queue<string>();
            pending.Enqueue(root);
            for (int i = 0; i < 250 && pending.Count > 0; i++)
            {
                string path = pending.Dequeue();
                string[] files, folders;
                try { files = Directory.GetFiles(path); folders = Directory.GetDirectories(path); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                foreach (string file in files) yield return file;
                foreach (string folder in folders)
                {
                    if (pending.Count >= 250) break;
                    var info = new DirectoryInfo(folder);
                    if (info.Name.StartsWith(".") || info.Name == "node_modules" || info.Name == "bin" || info.Name == "obj") continue;
                    try { if ((info.Attributes & FileAttributes.ReparsePoint) == 0) pending.Enqueue(folder); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public static string Find(string[] locations, string question)
        {
            string[] words = Regex.Matches(question.ToLowerInvariant(), @"[\p{L}\p{N}_-]{3,}").Cast<Match>()
                .Select(match => match.Value).Where(word => !new[] { "jak", "jest", "oraz", "plik", "tego", "który", "które", "znajdź" }.Contains(word))
                .Distinct().Take(22).ToArray();
            if (words.Length == 0) return "";
            var matches = new List<Tuple<int, string>>();
            var files = locations.SelectMany(root => File.Exists(root) ? new[] { root } : Walk(root))
                .Where(file => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(240);
            foreach (string file in files)
            {
                try
                {
                    var info = new FileInfo(file);
                    if (info.Length > 256000 || (info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    string data = File.ReadAllText(file, new UTF8Encoding(false, true));
                    for (int offset = 0; offset < data.Length; offset += 720)
                    {
                        string block = data.Substring(offset, Math.Min(900, data.Length - offset));
                        int score = words.Count(word => block.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (score > 0) matches.Add(Tuple.Create(score,
                            "[" + Path.GetFileName(file) + " · znak " + (offset + 1) + "]\n" + block));
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (DecoderFallbackException) { }
            }
            return string.Join("\n\n", matches.OrderByDescending(item => item.Item1).Take(4).Select(item => item.Item2));
        }
    }

    internal sealed partial class Studio
    {
        private Button studioTools;
        private ContextMenuStrip studioMenu;
        private TableLayoutPanel sidebar;
        private bool floating;
        private Rectangle normalBounds;
        private Size normalMinimum;
        private readonly ToolTip studioHelp = new ToolTip();

        private Control Brand()
        {
            var box = Grid(1, 2, new Padding(6, 2, 0, 0));
            Rows(box, 29, 48);
            var line = Toolbar();
            foreach (string part in new[] { "Kod, ", "AI", " i reszta" })
            {
                var name = LabelFor(part, 11, part == "AI" ? Accent : Muted, part == "AI");
                name.Dock = DockStyle.None;
                name.AutoSize = true;
                name.Margin = new Padding(0, 4, 0, 0);
                line.Controls.Add(name);
            }
            box.Controls.Add(line, 0, 0);
            var title = LabelFor("STUDIO", 27, Accent, true);
            title.Margin = new Padding(0);
            box.Controls.Add(title, 0, 1);
            return box;
        }

        private Control StudioArtwork()
        {
            var picture = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 9), BackColor = Field };
            Bitmap artwork = null;
            using (var stream = typeof(Studio).Assembly.GetManifestResourceStream("Studio.Art"))
            {
                if (stream != null)
                    using (var art = Image.FromStream(stream)) artwork = new Bitmap(art);
            }
            picture.Paint += delegate(object sender, PaintEventArgs e)
            {
                if (artwork == null || picture.Width == 0 || picture.Height == 0) return;
                double scale = Math.Max((double)picture.Width / artwork.Width, (double)picture.Height / artwork.Height);
                float sw = (float)(picture.Width / scale), sh = (float)(picture.Height / scale);
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(artwork, picture.ClientRectangle,
                    (artwork.Width - sw) / 2, (artwork.Height - sh) / 2, sw, sh, GraphicsUnit.Pixel);
            };
            picture.Disposed += delegate { if (artwork != null) artwork.Dispose(); };
            return picture;
        }

        private void AddStudioTools(FlowLayoutPanel bar)
        {
            studioTools = ButtonFor("Narzędzia ▾", ShowStudioTools, 100);
            bar.Controls.Add(studioTools);
            studioHelp.SetToolTip(studioTools, "Modele, projekty, podgląd kodu, obraz, dokumenty, drzewo, asystenci i pływający czat.");
            FormClosed += delegate
            {
                studioHelp.Dispose();
                if (studioMenu != null) studioMenu.Dispose();
            };
        }

        private void ShowStudioTools(object sender, EventArgs e)
        {
            if (studioMenu != null) studioMenu.Dispose();
            var menu = new ContextMenuStrip();
            studioMenu = menu;
            menu.Items.Add("Modele i pobieranie", null, OpenModelManager).Enabled = generation == null;
            menu.Items.Add("Kreator polecenia do gry", null, OpenGameBrief).Enabled = generation == null && !IsListening;
            var toolsForModel = new ToolStripMenuItem("Kalkulator i szukanie · następne pytanie", null, ToggleToolsForNext);
            toolsForModel.Checked = useToolsNext;
            toolsForModel.Enabled = generation == null;
            menu.Items.Add(toolsForModel);
            menu.Items.Add("Karta wyniku do nagrania", null, OpenResultCard).Enabled = generation == null;
            menu.Items.Add("Projekty", null, delegate { EditProfiles(false); }).Enabled = generation == null && !IsListening;
            menu.Items.Add("Otwórz i podejrzyj HTML", null, OpenHtmlPreview);
            menu.Items.Add("Zapisz HTML z rozmowy", null, SaveLastHtml).Enabled =
                generation == null && current.Messages.Any(item => item.role == "assistant");
            menu.Items.Add("Wygenerowane pliki HTML", null, OpenGeneratedFolder);
            menu.Items.Add("Kadrowanie obrazu", null, OpenCrop).Enabled = image != null && generation == null;
            menu.Items.Add("Szukaj w folderze dokumentów", null, OpenFolderSearch).Enabled = generation == null;
            menu.Items.Add("Drzewo i porównanie czatów", null, OpenConversationTree).Enabled = generation == null && !IsListening;
            menu.Items.Add("Własne profile asystentów", null, delegate { EditProfiles(true); }).Enabled = generation == null;
            menu.Items.Add(floating ? "Przywróć pełne okno" : "Włącz pływający czat", null, delegate { ToggleFloating(); });
            menu.Show(studioTools, new Point(0, studioTools.Height));
        }

        private Conversation NewConversation() { return new Conversation { ProjectId = settings.ActiveProject }; }
        private static WorkspaceProfile ActiveProfile(List<WorkspaceProfile> profiles, string id)
        {
            return profiles == null ? null : profiles.FirstOrDefault(item => item.Id == id);
        }
        private static string ProfileInstructions(params WorkspaceProfile[] profiles)
        {
            return string.Concat(profiles.Where(item => item != null && !string.IsNullOrWhiteSpace(item.Instructions))
                .Select(item => "\n\n" + item.Name + ": " + item.Instructions));
        }
        private static string[] ProfileFiles(params WorkspaceProfile[] profiles)
        {
            return profiles.Where(item => item != null).SelectMany(item => new[] { item.Folder }.Concat(item.Files ?? new string[0]))
                .Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private TextBox MultilineInput(string text, string name, bool readOnly = false)
        {
            var input = LabInput(text, name);
            input.Multiline = true;
            input.ScrollBars = ScrollBars.Vertical;
            input.ReadOnly = readOnly;
            return input;
        }

        private void EditProfiles(bool assistants)
        {
            var list = assistants ? settings.Assistants : settings.Projects;
            using (var dialog = LabDialog(assistants ? "Własni asystenci" : "Projekty", 760, 510))
            {
                var root = Grid(2, 2, new Padding(14));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 202));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                Rows(root, -1, 42);
                dialog.Controls.Add(root);
                var profiles = new ListBox { Dock = DockStyle.Fill, BackColor = Field, ForeColor = Ink, IntegralHeight = false };
                root.Controls.Add(profiles, 0, 0);
                var editor = Grid(1, 7, new Padding(8, 0, 0, 0));
                Rows(editor, 25, 30, 26, -1, 30, 38, 63);
                root.Controls.Add(editor, 1, 0);
                var title = LabInput("", "Nazwa");
                var instructions = MultilineInput("", "Instrukcje");
                var folder = LabInput("", "Folder projektu");
                var model = new ComboBox { Dock = DockStyle.Fill };
                SetupCombo(model, 180);
                model.Items.Add("Model wybrany w czacie");
                model.Items.AddRange(models.Items.Cast<Model>().Select(item => (object)item.name).ToArray());
                var filesLabel = LabelFor("", 9, Muted);
                string[] files = new string[0];
                editor.Controls.Add(LabelFor("Nazwa", 10, Ink), 0, 0);
                editor.Controls.Add(title, 0, 1);
                editor.Controls.Add(LabelFor(assistants ? "Instrukcja asystenta" : "Notatki i instrukcje projektu", 10, Ink), 0, 2);
                editor.Controls.Add(instructions, 0, 3);
                editor.Controls.Add(assistants ? (Control)model : folder, 0, 4);
                var fileActions = Toolbar();
                if (!assistants) fileActions.Controls.Add(ButtonFor("Wybierz folder", delegate
                {
                    using (var picker = new FolderBrowserDialog())
                        if (picker.ShowDialog(dialog) == DialogResult.OK) folder.Text = picker.SelectedPath;
                }, 110));
                fileActions.Controls.Add(ButtonFor("Przypnij pliki", delegate
                {
                    using (var picker = new OpenFileDialog { Multiselect = true, Filter = "Dokumenty tekstowe|*.txt;*.md;*.csv;*.json;*.log;*.html;*.cs;*.py;*.js" })
                    {
                        if (picker.ShowDialog(dialog) != DialogResult.OK) return;
                        files = picker.FileNames;
                        filesLabel.Text = string.Join(", ", files.Select(Path.GetFileName));
                    }
                }, 110));
                fileActions.Controls.Add(ButtonFor("Odłącz pliki", delegate { files = new string[0]; filesLabel.Text = ""; }, 100));
                editor.Controls.Add(fileActions, 0, 5);
                editor.Controls.Add(filesLabel, 0, 6);
                WorkspaceProfile editing = null;
                Action<WorkspaceProfile> edit = delegate(WorkspaceProfile item)
                {
                    editing = item;
                    title.Text = item == null ? "" : item.Name;
                    instructions.Text = item == null ? "" : item.Instructions;
                    folder.Text = item == null ? "" : item.Folder;
                    model.SelectedIndex = item == null ? 0 : Math.Max(0, model.Items.IndexOf(item.Model ?? ""));
                    files = item == null ? new string[0] : item.Files ?? new string[0];
                    filesLabel.Text = string.Join(", ", files.Select(Path.GetFileName));
                };
                profiles.SelectedIndexChanged += delegate { edit(profiles.SelectedItem as WorkspaceProfile); };
                profiles.Items.AddRange(list.ToArray());
                profiles.SelectedItem = ActiveProfile(list, assistants ? settings.ActiveAssistant : settings.ActiveProject);
                if (profiles.SelectedIndex < 0) edit(null);
                var actions = Toolbar();
                root.Controls.Add(actions, 0, 1);
                root.SetColumnSpan(actions, 2);
                actions.Controls.Add(ButtonFor("Nowy", delegate { profiles.ClearSelected(); edit(null); title.Focus(); }, 82));
                Func<WorkspaceProfile> save = delegate
                {
                    if (string.IsNullOrWhiteSpace(title.Text)) { title.Focus(); return null; }
                    var entry = editing ?? new WorkspaceProfile();
                    entry.Name = title.Text.Trim();
                    entry.Instructions = instructions.Text.Trim();
                    entry.Folder = assistants ? null : folder.Text.Trim();
                    entry.Model = assistants && model.SelectedIndex > 0 ? (string)model.SelectedItem : null;
                    entry.Files = files;
                    if (editing == null) list.Add(entry);
                    int index = list.IndexOf(entry);
                    if (index >= profiles.Items.Count) profiles.Items.Add(entry);
                    else profiles.Items[index] = entry;
                    profiles.SelectedIndex = index;
                    SavePreferences();
                    return entry;
                };
                actions.Controls.Add(ButtonFor("Zapisz", delegate { save(); }, 86));
                actions.Controls.Add(ButtonFor("Zapisz i użyj", delegate
                {
                    var chosen = save();
                    if (chosen == null) return;
                    ActivateProfile(assistants, chosen);
                    dialog.Close();
                }, 121, true));
                actions.Controls.Add(ButtonFor(assistants ? "Wyłącz profil" : "Poza projektem", delegate
                {
                    ActivateProfile(assistants, null); dialog.Close();
                }, 148));
                dialog.ShowDialog(this);
            }
        }

        private void ActivateProfile(bool assistant, WorkspaceProfile profile)
        {
            if (assistant)
            {
                settings.ActiveAssistant = profile == null ? null : profile.Id;
                var model = profile == null ? null : models.Items.Cast<Model>().FirstOrDefault(item => item.name == profile.Model);
                if (model != null) models.SelectedItem = model;
            }
            else
            {
                settings.ActiveProject = profile == null ? null : profile.Id;
                SelectChat(chats.FirstOrDefault(item => item.ProjectId == settings.ActiveProject) ?? NewConversation());
            }
            status.Text = profile == null ? "Wrócono do ustawienia ogólnego." : "Aktywne: " + profile.Name;
            SavePreferences();
        }

        private void OpenFolderSearch(object sender, EventArgs e)
        {
            using (var dialog = LabDialog("Szukaj w dokumentach", 700, 500))
            {
                var layout = Grid(1, 5, new Padding(14));
                Rows(layout, 34, 31, 38, -1, 38);
                dialog.Controls.Add(layout);
                var project = ActiveProfile(settings.Projects, settings.ActiveProject);
                var folder = LabInput(project == null ? "" : project.Folder, "Folder");
                var query = LabInput("", "Pytanie lub słowa kluczowe");
                var result = MultilineInput("", "Wyniki", true);
                layout.Controls.Add(folder, 0, 0);
                layout.Controls.Add(query, 0, 1);
                var commands = Toolbar();
                commands.Controls.Add(ButtonFor("Wybierz folder", delegate
                {
                    using (var picker = new FolderBrowserDialog())
                        if (picker.ShowDialog(dialog) == DialogResult.OK) folder.Text = picker.SelectedPath;
                }, 116));
                Button search = null;
                search = ButtonFor("Szukaj", async delegate
                {
                    if (!Directory.Exists(folder.Text) || string.IsNullOrWhiteSpace(query.Text))
                    { result.Text = "Wybierz istniejący folder i wpisz pytanie."; return; }
                    string path = folder.Text;
                    string words = query.Text;
                    search.Enabled = false;
                    result.Text = "Szukam fragmentów…";
                    string found;
                    try { found = await Task.Run(() => DocumentSearch.Find(new[] { path }, words)); }
                    catch (Exception error) { found = "Błąd wyszukiwania: " + error.Message; }
                    if (dialog.IsDisposed) return;
                    search.Enabled = true;
                    result.Tag = found.Length > 0 && !found.StartsWith("Błąd") ? found : null;
                    result.Text = found.Length == 0 ? "Nie znaleziono pasujących fragmentów." : found;
                }, 86, true);
                commands.Controls.Add(search);
                layout.Controls.Add(commands, 0, 2);
                layout.Controls.Add(result, 0, 3);
                layout.Controls.Add(ButtonFor("Dodaj wyniki do pytania", delegate
                {
                    if (!(result.Tag is string) || !search.Enabled) return;
                    SetAttachment("wyniki wyszukiwania", (string)result.Tag);
                    if (compose.Text.Length == 0) compose.Text = query.Text;
                    dialog.Close();
                }, 199), 0, 4);
                dialog.ShowDialog(this);
            }
        }

        private void ToggleFloating()
        {
            var frame = (TableLayoutPanel)sidebar.Parent;
            if (!floating)
            {
                normalBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                normalMinimum = MinimumSize;
                WindowState = FormWindowState.Normal;
                frame.ColumnStyles[0].Width = 0;
                sidebar.Hide();
                MinimumSize = new Size(662, 505);
                Bounds = new Rectangle(normalBounds.Location, new Size(685, 590));
                TopMost = true;
            }
            else
            {
                TopMost = false;
                MinimumSize = normalMinimum;
                frame.ColumnStyles[0].Width = 242;
                sidebar.Show();
                Bounds = normalBounds;
            }
            floating = !floating;
        }
    }
}
