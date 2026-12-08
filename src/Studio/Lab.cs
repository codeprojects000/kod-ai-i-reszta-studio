using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KaiLocal
{
    internal sealed class Palette
    {
        private readonly Color[] colors;
        public Color Ink { get { return colors[0]; } }
        public Color Muted { get { return colors[1]; } }
        public Color Accent { get { return colors[2]; } }
        public Color Mint { get { return colors[3]; } }
        public Color Base { get { return colors[4]; } }
        public Color Panel { get { return colors[5]; } }
        public Color Field { get { return colors[6]; } }
        public Color Edge { get { return colors[7]; } }

        private Palette(params int[] rgb)
        {
            colors = rgb.Select(value => Color.FromArgb(unchecked((int)0xff000000) | value)).ToArray();
        }

        public Color Recolor(Color old, Palette next)
        {
            int index = Array.FindIndex(colors, color => color.ToArgb() == old.ToArgb());
            return index < 0 ? old : next.colors[index];
        }

        public static readonly Palette[] All = {
            new Palette(0xecebe7, 0xa9aaac, 0xd4ba91, 0x9ec2ab, 0x0d0e0f, 0x151618, 0x1d1e21, 0x333437),
            new Palette(0x262727, 0x57595c, 0x79501b, 0x36654c, 0xf0eee8, 0xfaf9f5, 0xffffff, 0xd7d3c9),
            new Palette(0xf3f2ef, 0xc3c6cb, 0xddc599, 0xa9cebd, 0x33363c, 0x3e4249, 0x494e57, 0x606672)
        };
    }

    internal sealed partial class Studio
    {
        private readonly StudioSettings settings;
        private Label metric;
        private Button debateButton, parameterButton, branchButton, voiceButton;
        private ComboBox theme;
        private byte[] image;
        private string imageName;
        private SpeechRecognitionEngine recognizer;
        private SpeechSynthesizer speaker;
        private ContextMenuStrip voiceMenu;
        private bool autoRead;
        private bool voiceExchange;
        private bool speakNext;
        private Button talkButton;

        private bool IsListening { get { return recognizer != null || whisperRecording != null || whisperTask != null; } }

        private void BuildLabBar(TableLayoutPanel main)
        {
            var bar = Toolbar();
            parameterButton = ButtonFor("Parametry", EditParameters, 85);
            debateButton = ButtonFor("Pojedynek", OpenDebate, 85);
            branchButton = ButtonFor("Rozgałęź czat", BranchChat, 108);
            bar.Controls.Add(parameterButton);
            bar.Controls.Add(debateButton);
            bar.Controls.Add(branchButton);
            bar.Controls.Add(SmallLabel("Motyw", 52));
            theme = new ComboBox();
            SetupCombo(theme, 110);
            theme.Items.AddRange(new object[] { "Ciemny", "Jasny", "Szary" });
            theme.SelectedIndex = settings.Theme;
            theme.AccessibleName = "Motyw";
            theme.SelectedIndexChanged += delegate { ChangeTheme(theme.SelectedIndex, true); };
            bar.Controls.Add(theme);
            AddStudioTools(bar);
            main.Controls.Add(bar, 0, 9);
            metric = LabelFor("Wydajność  ·  pomiar po wysłaniu wiadomości", 9, Accent);
            main.Controls.Add(metric, 0, 10);
            help.SetToolTip(metric, "Pierwszy tekst, szybkość generowania, czas ładowania i podział pamięci modelu według Ollamy.");
        }

        private void UpdateLabButtons(bool busy, bool scanning)
        {
            if (theme == null) return;
            theme.Enabled = !busy;
            branchButton.Enabled = !busy && !IsListening && current.Messages.Count > 0;
            debateButton.Enabled = !busy && !scanning && !IsListening && models.SelectedItem != null;
            parameterButton.Enabled = !busy;
            voiceButton.Enabled = !busy;
            if (talkButton != null) talkButton.Enabled = !busy;
            if (IsListening) send.Enabled = false;
        }

        private void ChangeTheme(int index, bool persist)
        {
            if (index < 0 || index >= Palette.All.Length) return;
            Palette old = palette;
            palette = Palette.All[index];
            settings.Theme = index;
            if (old != palette)
            {
                SuspendLayout();
                try
                {
                    RecolorControls(this, old);
                    SetDarkTitle(Handle);
                    Render();
                }
                finally { ResumeLayout(true); }
            }
            if (persist) SavePreferences();
        }

        private void RecolorControls(Control control, Palette old)
        {
            control.ForeColor = old.Recolor(control.ForeColor, palette);
            control.BackColor = old.Recolor(control.BackColor, palette);
            var button = control as Button;
            if (button != null)
            {
                bool primary = Equals(button.Tag, true);
                button.BackColor = primary ? Accent : Field;
                button.ForeColor = primary ? Base : Ink;
                button.FlatAppearance.BorderColor = Edge;
                button.FlatAppearance.MouseOverBackColor = Edge;
                button.FlatAppearance.MouseDownBackColor = Edge;
            }
            if (control.IsHandleCreated && (control is ComboBox || control is TextBoxBase || control is ListBox))
                ApplyDarkTheme(control, EventArgs.Empty);
            foreach (Control child in control.Controls) RecolorControls(child, old);
            control.Invalidate();
        }

        private void SavePreferences()
        {
            try { Storage.SaveSettings(settings); }
            catch (Exception error) { status.Text = "Nie zapisano ustawień: " + error.Message; }
        }

        private double Temperature(double preset)
        {
            return settings.Temperature.HasValue ? (double)settings.Temperature.Value : preset;
        }

        private async Task<string> ReadMetrics(string model, Chunk chunk, long first)
        {
            string split = "CPU/GPU —";
            try
            {
                RunningModel info = await ollama.Running(model);
                if (info != null && info.size > 0)
                {
                    double gpu = Math.Max(0, Math.Min(1, (double)info.size_vram / info.size));
                    split = string.Format("CPU {0:P0} / GPU {1:P0}", 1 - gpu, gpu);
                }
            }
            catch (System.Net.Http.HttpRequestException) { }
            catch (OperationCanceledException) { }
            catch (ArgumentException) { }
            return string.Format("Pierwszy tekst {0}  ·  {1:0.0} tok/s  ·  Ładowanie {2:0.00} s  ·  {3}",
                first < 0 ? "—" : (first / 1000.0).ToString("0.00") + " s", chunk.TokensPerSecond, chunk.load_duration / 1e9, split);
        }

        private Form LabDialog(string title, int width, int height)
        {
            var window = new Form { Text = title + "  ·  STUDIO", ClientSize = new Size(width, height),
                MinimumSize = new Size(width, height), BackColor = Base, ForeColor = Ink, Font = Font,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false };
            window.HandleCreated += delegate { SetDarkTitle(window.Handle); };
            return window;
        }

        private TrackBar Slider(int min, int max, int selected, int tick)
        {
            return new TrackBar { Dock = DockStyle.Fill, Minimum = min, Maximum = max,
                Value = Math.Max(min, Math.Min(max, selected)), TickFrequency = tick, BackColor = Base };
        }

        private void EditParameters(object sender, EventArgs e)
        {
            using (Form dialog = LabDialog("Parametry modelu", 470, 340))
            {
                var layout = Grid(1, 8, new Padding(16));
                Rows(layout, 32, 27, 38, 27, 38, 27, 38, 43);
                dialog.Controls.Add(layout);
                var preset = new CheckBox { Text = "Temperatura według wybranego trybu", Dock = DockStyle.Fill,
                    Checked = !settings.Temperature.HasValue };
                var temp = Slider(0, 20, (int)((settings.Temperature ?? 0.6m) * 10), 2);
                var top = Slider(1, 20, (int)(settings.TopP * 20), 2);
                int[] limits = { 0, 64, 128, 256, 512, 1024, 2048, 4096 };
                var limit = Slider(0, limits.Length - 1, Array.IndexOf(limits, settings.MaxTokens), 1);
                var tempText = LabelFor("", 10, Ink);
                var topText = LabelFor("", 10, Ink);
                var limitText = LabelFor("", 10, Ink);
                Action sync = delegate
                {
                    temp.Enabled = !preset.Checked;
                    tempText.Text = "Temperatura  ·  " + (preset.Checked ? "z trybu" : (temp.Value / 10.0).ToString("0.0"));
                    topText.Text = "Top-p  ·  " + (top.Value / 20.0).ToString("0.00");
                    limitText.Text = "Maksymalna odpowiedź  ·  " + (limits[limit.Value] == 0 ? "domyślnie" : limits[limit.Value] + " tokenów");
                };
                preset.CheckedChanged += delegate { sync(); };
                temp.ValueChanged += delegate { sync(); };
                top.ValueChanged += delegate { sync(); };
                limit.ValueChanged += delegate { sync(); };
                sync();
                layout.Controls.Add(preset, 0, 0);
                layout.Controls.Add(tempText, 0, 1);
                layout.Controls.Add(temp, 0, 2);
                layout.Controls.Add(topText, 0, 3);
                layout.Controls.Add(top, 0, 4);
                layout.Controls.Add(limitText, 0, 5);
                layout.Controls.Add(limit, 0, 6);
                var options = Toolbar();
                options.Controls.Add(ButtonFor("Zapisz", delegate { dialog.DialogResult = DialogResult.OK; }, 91, true));
                options.Controls.Add(ButtonFor("Domyślne", delegate { preset.Checked = true; top.Value = 18; limit.Value = 0; }, 100));
                options.Controls.Add(ButtonFor("Anuluj", delegate { dialog.DialogResult = DialogResult.Cancel; }, 85));
                layout.Controls.Add(options, 0, 7);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                settings.Temperature = preset.Checked ? (decimal?)null : temp.Value / 10m;
                settings.TopP = top.Value / 20m;
                settings.MaxTokens = limits[limit.Value];
                status.Text = "Parametry zapisane dla kolejnych odpowiedzi.";
                SavePreferences();
            }
        }

        private void BranchChat(object sender, EventArgs e)
        {
            if (generation != null || IsListening || current.Messages.Count == 0) return;
            using (Form dialog = LabDialog("Rozgałęź rozmowę", 580, 365))
            {
                var layout = Grid(1, 3, new Padding(16));
                Rows(layout, 30, -1, 40);
                dialog.Controls.Add(layout);
                layout.Controls.Add(LabelFor("Wybierz ostatnią wiadomość, która ma trafić do odnogi.", 10, Ink), 0, 0);
                var list = new ListBox { Dock = DockStyle.Fill, BackColor = Field, ForeColor = Ink, HorizontalScrollbar = true };
                for (int i = 0; i < current.Messages.Count; i++)
                {
                    Message item = current.Messages[i];
                    string excerpt = item.content.Replace("\r", "").Replace('\n', ' ').Trim();
                    if (excerpt.Length > 105) excerpt = excerpt.Substring(0, 105) + "…";
                    list.Items.Add((i + 1) + "  " + (item.role == "user" ? "Ty" : ModelLabel) + "  ·  " + excerpt);
                }
                list.SelectedIndex = list.Items.Count - 1;
                layout.Controls.Add(list, 0, 1);
                var button = ButtonFor("Utwórz odnogę", delegate { dialog.DialogResult = DialogResult.OK; }, 132, true);
                dialog.AcceptButton = button;
                layout.Controls.Add(button, 0, 2);
                if (dialog.ShowDialog(this) != DialogResult.OK || list.SelectedIndex < 0) return;
                Conversation branch = current.Branch(list.SelectedIndex);
                chats.Insert(0, branch);
                if (!Save()) { chats.RemoveAt(0); return; }
                SelectChat(branch);
                UpdateButtons();
            }
        }

        private void UpdateAttachmentLine()
        {
            var names = new[] { documentName, imageName }.Where(name => name != null).ToArray();
            string excerpt = fullHtml != null && fullHtml.Length > HtmlFiles.ChatLimit ? "  ·  do czatu: fragment HTML" : "";
            attachment.Text = names.Length == 0 ? "Przeciągnij HTML lub obraz, wklej zrzut albo wybierz Dodaj plik"
                : "Załączniki  ·  " + string.Join("  +  ", names) + excerpt +
                    (image == null ? "" : "  ·  model wizyjny zostanie wybrany przy wysyłaniu");
            detach.Enabled = names.Length > 0;
        }

        private void AttachImage(object sender, EventArgs e)
        {
            if (generation != null) return;
            using (var dialog = new OpenFileDialog { Filter = "Obrazy PNG, JPEG i BMP|*.png;*.jpg;*.jpeg;*.bmp" })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) AttachImageFile(dialog.FileName);
            }
        }

        private void AttachImageFile(string path)
        {
            try
            {
                if (new FileInfo(path).Length > 15 * 1024 * 1024) throw new IOException("Plik przekracza 15 MB.");
                using (var input = File.OpenRead(path))
                using (var decoded = Image.FromStream(input, false, true))
                    StageImage(decoded, Path.GetFileName(path));
            }
            catch (Exception error) { status.Text = "Obraz: " + error.Message; }
        }

        private void StageImage(Image source, string name)
        {
            byte[] encoded = EncodeImage(source);
            image = encoded;
            imageName = name;
            UpdateAttachmentLine();
            UpdateButtons();
            status.Text = "Obraz dodany. Napisz pytanie albo kliknij Wyślij, aby go opisać.";
            compose.Focus();
        }

        internal static byte[] EncodeImage(Image source)
        {
            if ((long)source.Width * source.Height > 50000000) throw new IOException("Obraz przekracza 50 megapikseli.");
            double scale = Math.Min(1, 2048.0 / Math.Max(source.Width, source.Height));
            int width = Math.Max(1, (int)Math.Round(source.Width * scale));
            int height = Math.Max(1, (int)Math.Round(source.Height * scale));
            using (var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            using (var output = new MemoryStream())
            {
                using (var draw = Graphics.FromImage(bitmap))
                {
                    draw.Clear(Color.White);
                    draw.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    draw.DrawImage(source, new Rectangle(0, 0, width, height));
                }
                bitmap.Save(output, System.Drawing.Imaging.ImageFormat.Png);
                return output.ToArray();
            }
        }

        internal static string DroppedAttachment(IDataObject data)
        {
            if (data == null) return null;
            var paths = data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length != 1) return null;
            string extension = Path.GetExtension(paths[0]).ToLowerInvariant();
            return HtmlFiles.IsHtml(paths[0]) || extension == ".png" || extension == ".jpg" || extension == ".jpeg" ||
                extension == ".bmp" ? paths[0] : null;
        }

        private void EnableAttachmentDrop(Control target)
        {
            target.AllowDrop = true;
            target.DragEnter += delegate(object sender, DragEventArgs e)
            {
                e.Effect = generation == null && DroppedAttachment(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
            };
            target.DragDrop += delegate(object sender, DragEventArgs e)
            {
                string path = DroppedAttachment(e.Data);
                if (generation != null || path == null) return;
                if (HtmlFiles.IsHtml(path)) AttachHtml(path);
                else AttachImageFile(path);
            };
        }

        private bool TryPasteImage()
        {
            if (generation != null) return false;
            try
            {
                using (var clipboardImage = Clipboard.GetImage())
                {
                    if (clipboardImage == null) return false;
                    StageImage(clipboardImage, "Zrzut ze schowka");
                    return true;
                }
            }
            catch (Exception error) { status.Text = "Schowek: " + error.Message; return false; }
        }

        private async Task<Model> SelectVisionModel(Model selected, CancellationToken token)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(12));
                if (selected != null && await ollama.SupportsVision(selected.name, limit.Token)) return selected;
                var candidates = await ollama.Models();
                foreach (var candidate in candidates.OrderBy(item => item.name != "gemma3:4b"))
                {
                    if ((selected != null && candidate.name == selected.name) ||
                        !await ollama.SupportsVision(candidate.name, limit.Token)) continue;
                    token.ThrowIfCancellationRequested();
                    if (IsDisposed || Disposing) return candidate;
                    int index = models.Items.Cast<Model>().ToList().FindIndex(item => item.name == candidate.name);
                    models.SelectedIndex = index < 0 ? models.Items.Add(candidate) : index;
                    status.Text = "Analizuję obraz modelem " + candidate.name + "…";
                    return candidate;
                }
            }
            throw new IOException("Brak modelu wizyjnego. W PowerShellu wpisz: ollama pull gemma3:4b");
        }

        private void ShowVoice(object sender, EventArgs e)
        {
            if (voiceMenu != null) voiceMenu.Dispose();
            voiceMenu = new ContextMenuStrip { BackColor = Field, ForeColor = Ink };
            if (whisperRecording != null)
                voiceMenu.Items.Add("Zakończ nagranie i rozpoznaj po polsku", null, async delegate { await FinishWhisper(); });
            else if (whisperTask != null)
                voiceMenu.Items.Add("Anuluj rozpoznawanie Whisper", null, delegate { whisperTask.Cancel(); });
            else if (recognizer != null)
                voiceMenu.Items.Add("Zakończ dyktowanie", null, delegate { recognizer.RecognizeAsyncStop(); });
            else
            {
                try
                {
                    var installed = SpeechRecognitionEngine.InstalledRecognizers()
                        .OrderBy(item => item.Culture.TwoLetterISOLanguageName != "pl").ToList();
                    foreach (RecognizerInfo voice in installed)
                        voiceMenu.Items.Add("Dyktuj · " + voice.Culture.DisplayName, null,
                            delegate { BeginDictation(voice); });
                    if (installed.Count == 0) voiceMenu.Items.Add("Brak rozpoznawania mowy Windows").Enabled = false;
                }
                catch (Exception) { voiceMenu.Items.Add("Rozpoznawanie mowy jest niedostępne").Enabled = false; }
                voiceMenu.Items.Add("Dyktuj po polsku · Whisper", null, delegate { BeginWhisper(); });
                voiceMenu.Items.Add("Ustaw pliki Whisper…", null, delegate { ConfigureWhisper(); });
            }
            voiceMenu.Items.Add("Przeczytaj ostatnią odpowiedź", null, delegate { SpeakLast(); });
            voiceMenu.Items.Add("Wycisz głos", null, delegate { if (speaker != null) speaker.SpeakAsyncCancelAll(); });
            var auto = new ToolStripMenuItem("Czytaj nowe odpowiedzi") { CheckOnClick = true, Checked = autoRead };
            auto.CheckedChanged += delegate { autoRead = auto.Checked; };
            voiceMenu.Items.Add(auto);
            voiceMenu.Show(voiceButton, new Point(0, voiceButton.Height));
        }

        private async void TalkExchange(object sender, EventArgs e)
        {
            if (generation != null) return;
            if (whisperRecording != null) { await FinishWhisper(); return; }
            if (whisperTask != null) { whisperTask.Cancel(); return; }
            if (recognizer != null) { recognizer.RecognizeAsyncStop(); return; }
            if (speaker != null && speaker.State == SynthesizerState.Speaking)
            {
                speaker.SpeakAsyncCancelAll();
                status.Text = "Głos przerwany. Kliknij Mów, żeby zadać kolejne pytanie.";
                return;
            }
            voiceExchange = true;
            try
            {
                var local = SpeechRecognitionEngine.InstalledRecognizers()
                    .FirstOrDefault(item => item.Culture.TwoLetterISOLanguageName == "pl");
                if (local != null) BeginDictation(local); else BeginWhisper();
                if (IsListening) talkButton.Text = "Wyślij głos";
                else voiceExchange = false;
            }
            catch (Exception error) { voiceExchange = false; status.Text = "Głos: " + error.Message; }
        }

        private async Task CompleteVoiceExchange(bool recognized)
        {
            if (!voiceExchange) return;
            voiceExchange = false;
            talkButton.Text = "Mów";
            if (!recognized) return;
            speakNext = true;
            try { await Send(); }
            finally { speakNext = false; }
        }

        private void BeginDictation(RecognizerInfo voice)
        {
            if (generation != null || IsListening) return;
            try
            {
                if (speaker != null) speaker.SpeakAsyncCancelAll();
                var engine = new SpeechRecognitionEngine(voice);
                recognizer = engine;
                bool recognized = false;
                engine.LoadGrammar(new DictationGrammar());
                engine.SetInputToDefaultAudioDevice();
                engine.SpeechRecognized += delegate(object sender, SpeechRecognizedEventArgs e)
                {
                    if (e.Result == null || string.IsNullOrWhiteSpace(e.Result.Text) || !IsHandleCreated || IsDisposed) return;
                    BeginInvoke(new Action(delegate
                    {
                        if (recognizer != engine || IsDisposed) return;
                        recognized = true;
                        if (compose.Text.Length > 0 && !char.IsWhiteSpace(compose.Text.Last())) compose.AppendText(" ");
                        compose.AppendText(e.Result.Text);
                    }));
                };
                engine.RecognizeCompleted += delegate(object sender, RecognizeCompletedEventArgs e)
                {
                    if (!IsHandleCreated || IsDisposed) return;
                    BeginInvoke(new Action(async delegate
                    {
                        if (recognizer != engine || IsDisposed) return;
                        recognizer = null;
                        engine.Dispose();
                        status.Text = e.Error == null ? "Dyktowanie zakończone. Sprawdź tekst i wyślij." : "Mikrofon: " + e.Error.Message;
                        voiceButton.Text = "Głos ▾";
                        UpdateButtons();
                        compose.Focus();
                        await CompleteVoiceExchange(e.Error == null && recognized);
                    }));
                };
                engine.RecognizeAsync(RecognizeMode.Multiple);
                status.Text = "Słucham. Kliknij Głos → Zakończ dyktowanie, gdy skończysz.";
                voiceButton.Text = "Słucham ▾";
                UpdateButtons();
            }
            catch (Exception error)
            {
                if (recognizer != null) recognizer.Dispose();
                recognizer = null;
                status.Text = "Mikrofon lub moduł językowy Windows: " + error.Message;
                UpdateButtons();
            }
        }

        private void SpeakLast()
        {
            var last = current.Messages.LastOrDefault(item => item.role == "assistant");
            if (last == null || string.IsNullOrWhiteSpace(last.content)) return;
            try
            {
                if (speaker == null) speaker = new SpeechSynthesizer();
                var voices = speaker.GetInstalledVoices().Where(item => item.Enabled).ToList();
                var polish = voices.FirstOrDefault(item => item.VoiceInfo.Culture.TwoLetterISOLanguageName == "pl");
                if (polish != null) speaker.SelectVoice(polish.VoiceInfo.Name);
                speaker.SpeakAsyncCancelAll();
                speaker.SpeakAsync(last.content);
                if (polish == null) status.Text = "Czytam domyślnym głosem Windows. Polski głos jest niedostępny.";
            }
            catch (Exception error) { status.Text = "Odczyt głosowy: " + error.Message; }
        }

        private void CloseVoice()
        {
            var active = recognizer;
            recognizer = null;
            if (active != null) active.Dispose();
            if (speaker != null) speaker.Dispose();
            if (voiceMenu != null) voiceMenu.Dispose();
            whisperTimer.Stop();
            whisperTimer.Dispose();
            if (whisperRecording != null) { whisperRecording.Dispose(); whisperRecording = null; }
            if (whisperTask != null) whisperTask.Cancel();
        }

        private TextBox LabInput(string value, string accessibleName)
        {
            return new TextBox { Text = value, AccessibleName = accessibleName, Dock = DockStyle.Fill,
                BackColor = Field, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle };
        }

        private void OpenDebate(object sender, EventArgs e)
        {
            var model = models.SelectedItem as Model;
            if (generation != null || refreshing || IsListening || model == null) return;
            int window = (int)context.SelectedItem;
            using (Form dialog = LabDialog("Pojedynek postaci", 720, 545))
            using (var update = new System.Windows.Forms.Timer { Interval = 110 })
            {
                var layout = Grid(2, 8, new Padding(16));
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115));
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                Rows(layout, 29, 33, 33, 33, 34, -1, 36, 24);
                dialog.Controls.Add(layout);
                var instruction = LabelFor("Wybierz model dla każdej roli. Modele odpowiadają po kolei.", 10, Accent);
                layout.Controls.Add(instruction, 0, 0);
                layout.SetColumnSpan(instruction, 2);
                var topic = LabInput("", "Temat");
                var firstRole = LabInput("Konstruktor", "Pierwsza postać");
                var secondRole = LabInput("Sceptyk", "Druga postać");
                var rounds = new NumericUpDown { Minimum = 1, Maximum = 5, Value = 2,
                    Width = 60, BackColor = Field, ForeColor = Ink, AccessibleName = "Liczba rund" };
                layout.Controls.Add(LabelFor("Temat", 10, Ink), 0, 1);
                layout.Controls.Add(topic, 1, 1);
                layout.Controls.Add(LabelFor("Postać A", 10, Ink), 0, 2);
                var firstLine = Toolbar();
                firstRole.Dock = DockStyle.None;
                firstRole.Width = 220;
                firstLine.Controls.Add(firstRole);
                var firstModel = new ComboBox { AccessibleName = "Model pierwszej postaci" };
                SetupCombo(firstModel, 203);
                firstModel.Items.AddRange(models.Items.Cast<Model>().ToArray());
                firstModel.SelectedItem = model;
                firstLine.Controls.Add(firstModel);
                layout.Controls.Add(firstLine, 1, 2);
                layout.Controls.Add(LabelFor("Postać B", 10, Ink), 0, 3);
                var secondLine = Toolbar();
                secondRole.Dock = DockStyle.None;
                secondRole.Width = 220;
                secondLine.Controls.Add(secondRole);
                var secondModel = new ComboBox { AccessibleName = "Model drugiej postaci" };
                SetupCombo(secondModel, 203);
                secondModel.Items.AddRange(models.Items.Cast<Model>().ToArray());
                secondModel.SelectedIndex = secondModel.Items.Count > 1 ? (firstModel.SelectedIndex + 1) % secondModel.Items.Count : 0;
                secondLine.Controls.Add(secondModel);
                layout.Controls.Add(secondLine, 1, 3);
                layout.Controls.Add(LabelFor("Rundy", 10, Ink), 0, 4);
                layout.Controls.Add(rounds, 1, 4);
                var log = new ChatView { Dock = DockStyle.Fill, BackColor = Panel, ForeColor = Ink,
                    ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.ForcedVertical,
                    DetectUrls = false };
                log.HandleCreated += ApplyDarkTheme;
                layout.Controls.Add(log, 0, 5);
                layout.SetColumnSpan(log, 2);
                var commands = Toolbar();
                layout.Controls.Add(commands, 0, 6);
                layout.SetColumnSpan(commands, 2);
                var report = LabelFor("Jedna runda to wypowiedź każdej z postaci.", 9, Muted);
                layout.Controls.Add(report, 0, 7);
                layout.SetColumnSpan(report, 2);

                var buffer = new ConcurrentQueue<string>();
                Action flush = delegate
                {
                    var block = new StringBuilder();
                    string piece;
                    while (buffer.TryDequeue(out piece)) block.Append(piece);
                    if (block.Length > 0) log.AppendLive(block.ToString(), Ink);
                };
                update.Tick += delegate { flush(); };
                CancellationTokenSource duel = null;
                bool closeWhenFinished = false;
                var cancel = ButtonFor("Zatrzymaj", delegate { if (duel != null) duel.Cancel(); }, 92);
                cancel.Enabled = false;
                var start = ButtonFor("Rozpocznij", delegate { }, 94, true);
                start.Click += async delegate
                {
                    string subject = topic.Text.Trim();
                    string a = firstRole.Text.Trim();
                    string b = secondRole.Text.Trim();
                    if (duel != null || subject.Length == 0 || a.Length == 0 || b.Length == 0)
                    {
                        report.Text = "Wpisz temat i obie postacie.";
                        return;
                    }
                    string[] roles = { a, b };
                    var duelModels = new[] { (Model)firstModel.SelectedItem, (Model)secondModel.SelectedItem };
                    int count = (int)rounds.Value;
                    var turns = new List<string>();
                    log.Clear();
                    duel = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                    var token = duel.Token;
                    start.Enabled = false;
                    cancel.Enabled = true;
                    topic.ReadOnly = firstRole.ReadOnly = secondRole.ReadOnly = true;
                    rounds.Enabled = false;
                    firstModel.Enabled = secondModel.Enabled = false;
                    update.Start();
                    try
                    {
                        for (int turn = 0; turn < count * 2; turn++)
                        {
                            token.ThrowIfCancellationRequested();
                            string character = roles[turn % 2];
                            string characterModel = duelModels[turn % 2].name;
                            string heading = "Runda " + (turn / 2 + 1) + "  ·  " + character + "  ·  " + characterModel;
                            log.AppendLive("\n\n" + heading + "\n", Accent);
                            report.Text = heading;
                            var input = new List<Message>
                            {
                                new Message { role = "system", content = "Odgrywasz postać „" + character +
                                    "” w polskojęzycznej dyskusji. Odpowiadaj jako ta postać w maksymalnie 4 zdaniach. Odnieś się do poprzedniego argumentu, jeśli jest dostępny." },
                                new Message { role = "user", content = "Temat: " + subject + "\n\nOstatnie wypowiedzi:\n" +
                                    string.Join("\n\n", turns.Skip(Math.Max(0, turns.Count - 4))) }
                            };
                            var reply = new StringBuilder();
                            int max = settings.MaxTokens == 0 ? 240 : Math.Min(240, settings.MaxTokens);
                            await ollama.Chat(characterModel, input, Temperature(0.7), window, piece =>
                            {
                                reply.Append(piece);
                                buffer.Enqueue(piece);
                            }, token, (double)settings.TopP, max);
                            if (dialog.IsDisposed || dialog.Disposing) return;
                            flush();
                            turns.Add(character + ": " + reply);
                        }
                        report.Text = "Pojedynek zakończony.";
                    }
                    catch (Exception error)
                    {
                        if (!dialog.IsDisposed && !dialog.Disposing)
                            report.Text = token.IsCancellationRequested ? "Pojedynek zatrzymany." : "Ollama: " + error.Message;
                    }
                    finally
                    {
                        duel.Dispose();
                        duel = null;
                        if (!dialog.IsDisposed && !dialog.Disposing)
                        {
                            update.Stop();
                            flush();
                            topic.ReadOnly = firstRole.ReadOnly = secondRole.ReadOnly = false;
                            rounds.Enabled = true;
                            firstModel.Enabled = secondModel.Enabled = true;
                            start.Enabled = true;
                            cancel.Enabled = false;
                            if (closeWhenFinished) dialog.Close();
                        }
                    }
                };
                commands.Controls.Add(start);
                commands.Controls.Add(cancel);
                commands.Controls.Add(ButtonFor("Kopiuj przebieg", delegate
                {
                    if (log.TextLength == 0) return;
                    try { Clipboard.SetText(log.Text); report.Text = "Przebieg skopiowany."; }
                    catch (System.Runtime.InteropServices.ExternalException) { report.Text = "Schowek jest zajęty."; }
                }, 124));
                dialog.FormClosing += delegate(object closeSender, FormClosingEventArgs close)
                {
                    if (duel == null) return;
                    close.Cancel = true;
                    closeWhenFinished = true;
                    duel.Cancel();
                    report.Text = "Zatrzymuję pojedynek…";
                };
                dialog.ShowDialog(this);
            }
        }
    }
}
