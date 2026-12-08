using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KaiLocal
{
    internal sealed class GraphPanel : Panel
    {
        public GraphPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    }

    internal sealed partial class Studio
    {
        private bool useToolsNext;
        private RunReport lastAttempt;
        private Conversation lastAttemptChat;

        private void ToggleToolsForNext(object sender, EventArgs e)
        {
            useToolsNext = !useToolsNext;
            status.Text = useToolsNext ? "Następne pytanie · kalkulator i wyszukiwanie w dołączonym tekście." : "Narzędzia modelu wyłączone.";
        }

        private void OpenGameBrief(object sender, EventArgs e)
        {
            using (var dialog = LabDialog("Kreator polecenia do gry", 700, 440))
            {
                var grid = Grid(2, 7, new Padding(16));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                Rows(grid, 35, 36, 36, 36, 36, -1, 42);
                dialog.Controls.Add(grid);
                var intro = LabelFor("Uzupełnij zasady. STUDIO ułoży z nich polecenie do czatu.", 10, Accent);
                grid.Controls.Add(intro, 0, 0);
                grid.SetColumnSpan(intro, 2);
                string[] labels = { "Pomysł", "Sterowanie", "Punktacja / cel", "Porażka", "Restart i testy" };
                var fields = labels.Select(label => label == "Restart i testy" ? MultilineInput("", label) : LabInput("", label)).ToArray();
                for (int i = 0; i < fields.Length; i++)
                {
                    grid.Controls.Add(LabelFor(labels[i], 10, Ink), 0, i + 1);
                    grid.Controls.Add(fields[i], 1, i + 1);
                }
                fields[4].Text = "Restart zeruje punkty i rozpoczyna nową rundę.";
                var actions = Toolbar();
                actions.Controls.Add(ButtonFor("Wstaw do czatu", delegate
                {
                    int missing = Array.FindIndex(fields, field => string.IsNullOrWhiteSpace(field.Text));
                    if (missing >= 0)
                    {
                        intro.Text = "Uzupełnij pole „" + labels[missing] + "”.";
                        fields[missing].Focus();
                        return;
                    }
                    string prompt = "Stwórz prostą grę offline w jednym pliku HTML z wbudowanym CSS i JavaScript.\r\n" +
                        string.Join("\r\n", labels.Select((label, index) => label + ": " + fields[index].Text.Trim())) +
                        "\r\nZwróć kompletny działający kod. Zachowaj wszystkie reguły i dodaj czytelny licznik.";
                    if (compose.TextLength > 0) compose.AppendText("\r\n\r\n" + prompt);
                    else compose.Text = prompt;
                    dialog.Close();
                    compose.Focus();
                    status.Text = "Polecenie gotowe. Możesz je zmienić albo kliknąć Utwórz HTML.";
                }, 148, true));
                grid.Controls.Add(actions, 1, 6);
                dialog.ShowDialog(this);
            }
        }

        private RunReport CurrentRun()
        {
            if (ReferenceEquals(lastAttemptChat, current) && lastAttempt != null) return lastAttempt;
            var reply = current.Messages.LastOrDefault(item => item.Run != null);
            return reply == null ? null : reply.Run;
        }

        private static async Task<HardwareSample[]> ReadHardware(HardwareSession meter)
        {
            try { return await meter.Finish(); }
            catch (Exception) { return new HardwareSample[0]; }
        }

        private void OpenResultCard(object sender, EventArgs e)
        {
            var run = CurrentRun();
            if (run == null) { status.Text = "Najpierw wykonaj próbę w tej rozmowie."; return; }
            using (var dialog = LabDialog("Karta wyniku do nagrania", 1080, 690))
            {
                var grid = Grid(2, 6, new Padding(14));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
                Rows(grid, 30, 36, 37, 37, -1, 42);
                dialog.Controls.Add(grid);
                var title = LabInput("Czy model zrobił działającą grę?", "Tytuł karty");
                var preview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Panel };
                grid.Controls.Add(preview, 0, 0);
                grid.SetRowSpan(preview, 5);
                grid.Controls.Add(LabelFor("Tytuł i wynik prób sprawdzonych ręcznie", 10, Accent), 1, 0);
                grid.Controls.Add(title, 1, 1);
                string[] defaults = { "Punktacja", "Porażka", "Restart" };
                var tests = defaults.Select(test => LabInput(test, "Nazwa testu")).ToArray();
                var states = defaults.Select(test => new ComboBox()).ToArray();
                var panel = Grid(2, 3, new Padding(0));
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
                panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
                Rows(panel, 34, 34, 34);
                grid.Controls.Add(panel, 1, 2);
                grid.SetRowSpan(panel, 3);
                Action redraw = delegate
                {
                    var old = preview.Image;
                    preview.Image = DrawCard(run, title.Text, tests.Select(item => item.Text).ToArray(),
                        states.Select(item => item.SelectedIndex).ToArray());
                    if (old != null) old.Dispose();
                };
                for (int i = 0; i < states.Length; i++)
                {
                    SetupCombo(states[i], 130);
                    states[i].Items.AddRange(new[] { "Brak wyniku", "Działa", "Błąd" });
                    states[i].SelectedIndex = 0;
                    panel.Controls.Add(tests[i], 0, i);
                    panel.Controls.Add(states[i], 1, i);
                }
                title.TextChanged += delegate { redraw(); };
                foreach (var item in tests) item.TextChanged += delegate { redraw(); };
                foreach (var item in states) item.SelectedIndexChanged += delegate { redraw(); };
                var actions = Toolbar();
                actions.Controls.Add(ButtonFor("Zapisz PNG", delegate
                {
                    using (var picker = new SaveFileDialog { Filter = "Obraz PNG|*.png", FileName = "wynik-studio.png" })
                        if (picker.ShowDialog(dialog) == DialogResult.OK)
                            try { preview.Image.Save(picker.FileName, ImageFormat.Png); }
                            catch (Exception error) { MessageBox.Show(dialog, error.Message, "Zapis karty"); }
                }, 114, true));
                grid.Controls.Add(actions, 1, 5);
                redraw();
                try { dialog.ShowDialog(this); }
                finally { if (preview.Image != null) preview.Image.Dispose(); }
            }
        }

        private static string Time(float milliseconds) { return milliseconds < 0 ? "—" : (milliseconds / 1000).ToString("0.00") + " s"; }

        private static void DrawText(Graphics graphics, string text, int pixels, bool bold, Color color, Rectangle area)
        {
            using (var font = new Font("Segoe UI", pixels, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                TextRenderer.DrawText(graphics, text, font, area, color,
                    TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        internal static Bitmap DrawCard(RunReport run, string title, string[] labels, int[] states)
        {
            var image = new Bitmap(1280, 720);
            using (var g = Graphics.FromImage(image))
            using (var fill = new LinearGradientBrush(new Rectangle(0, 0, 1280, 720), Color.FromArgb(21, 21, 24),
                Color.FromArgb(44, 37, 31), LinearGradientMode.ForwardDiagonal))
            using (var tile = new SolidBrush(Color.FromArgb(48, 47, 49)))
            {
                g.FillRectangle(fill, 0, 0, 1280, 720);
                Color gold = Color.FromArgb(242, 199, 125);
                Color pale = Color.FromArgb(244, 241, 232);
                DrawText(g, "KOD, AI I RESZTA  /  STUDIO", 24, true, gold, new Rectangle(70, 50, 1140, 36));
                DrawText(g, title, 51, true, pale, new Rectangle(70, 101, 1140, 76));
                DrawText(g, run.Model + (run.Completed ? "" : "  ·  próba nieukończona"), 24, false, gold, new Rectangle(70, 185, 1140, 36));
                string[] names = { "CAŁA ODPOWIEDŹ", "PIERWSZY TEKST", "SZYBKOŚĆ GENEROWANIA" };
                string[] values = { Time(run.Duration), Time(run.FirstText), run.Speed > 0 ? run.Speed.ToString("0.0") + " tok/s" : "—" };
                for (int i = 0; i < names.Length; i++)
                {
                    var block = new Rectangle(70 + 386 * i, 251, 365, 131);
                    g.FillRectangle(tile, block);
                    DrawText(g, names[i], 19, true, gold, new Rectangle(block.X + 21, block.Y + 13, 322, 30));
                    DrawText(g, values[i], 45, true, pale, new Rectangle(block.X + 21, block.Y + 49, 322, 64));
                }
                int tried = states.Count(state => state > 0);
                string result = tried == 0 ? "Testy ręczne · brak wyniku" : "Testy ręczne · " + states.Count(state => state == 1) + "/" + tried + " działa";
                DrawText(g, result, 26, true, pale, new Rectangle(70, 412, 1140, 42));
                for (int i = 0; i < labels.Length; i++)
                {
                    string state = states[i] == 1 ? "DZIAŁA" : states[i] == 2 ? "BŁĄD" : "NIESPRAWDZONE";
                    Color color = states[i] == 1 ? Color.FromArgb(143, 225, 176) : states[i] == 2 ? Color.FromArgb(250, 148, 143) : gold;
                    DrawText(g, labels[i], 25, true, pale, new Rectangle(70, 474 + 57 * i, 880, 42));
                    DrawText(g, state, 23, true, color, new Rectangle(950, 474 + 57 * i, 260, 42));
                }
            }
            return image;
        }

        private void OpenTrialMetrics(object sender, EventArgs e)
        {
            var run = CurrentRun();
            if (run == null) { status.Text = "Najpierw wykonaj próbę w tej rozmowie."; return; }
            using (var dialog = LabDialog("Parametry próby", 990, 700))
            using (var timer = new System.Windows.Forms.Timer { Interval = 20 })
            {
                var canvas = new GraphPanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(20, 20, 22) };
                dialog.Controls.Add(canvas);
                var animation = System.Diagnostics.Stopwatch.StartNew();
                canvas.Paint += delegate(object control, PaintEventArgs draw)
                {
                    var graphics = draw.Graphics;
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    var pale = Color.FromArgb(243, 240, 233);
                    var gold = Color.FromArgb(237, 191, 116);
                    int width = canvas.ClientSize.Width;
                    DrawText(graphics, "Parametry próby", 40, true, pale, new Rectangle(24, 20, width - 48, 55));
                    DrawText(graphics, run.Model + "   ·   całość " + Time(run.Duration) + "   ·   pierwszy tekst " + Time(run.FirstText) +
                        "   ·   " + run.Speed.ToString("0.0") + " tok/s   ·   kontekst " + run.Context,
                        20, false, gold, new Rectangle(26, 83, width - 52, 38));
                    int cell = (width - 72) / 2;
                    int h = Math.Max(170, (canvas.Height - 187) / 2);
                    var sample = run.Hardware ?? new HardwareSample[0];
                    float progress = Math.Min(1, animation.ElapsedMilliseconds / 760f);
                    DrawGraph(graphics, sample, v => v.Cpu, "%", 100, new Rectangle(24, 134, cell, h), "CPU · cały system",
                        Color.FromArgb(116, 189, 247), progress);
                    DrawGraph(graphics, sample, v => v.Gpu, "%", 100, new Rectangle(48 + cell, 134, cell, h), "GPU · NVIDIA",
                        Color.FromArgb(141, 222, 169), progress);
                    DrawGraph(graphics, sample, v => v.Ram, "GiB", 0, new Rectangle(24, 148 + h, cell, h), "RAM · zajętość systemu",
                        Color.FromArgb(197, 163, 247), progress);
                    DrawGraph(graphics, sample, v => v.GpuTemperature, "°C", 100, new Rectangle(48 + cell, 148 + h, cell, h), "Temperatura GPU",
                        gold, progress);
                    var first = sample.FirstOrDefault();
                    var last = sample.LastOrDefault();
                    DrawText(graphics, "VRAM " + SampleLabel(first == null ? (double?)null : first.Vram, "GiB") +
                        " → " + SampleLabel(last == null ? (double?)null : last.Vram, "GiB") + "   ·   Brak odczytu temperatury CPU i RAM",
                        16, false, pale, new Rectangle(27, canvas.Height - 34, width - 54, 28));
                };
                timer.Tick += delegate { canvas.Invalidate(); if (animation.ElapsedMilliseconds >= 790) timer.Stop(); };
                timer.Start();
                dialog.ShowDialog(this);
            }
        }

        private static string SampleLabel(double? value, string unit)
        {
            return value.HasValue ? value.Value.ToString("0.#") + " " + unit : "—";
        }

        private static void DrawGraph(Graphics g, HardwareSample[] samples, Func<HardwareSample, double?> select,
            string unit, double max, Rectangle tile, string title, Color color, float progress)
        {
            using (var fill = new SolidBrush(Color.FromArgb(34, 34, 37))) g.FillRectangle(fill, tile);
            var pale = Color.FromArgb(242, 238, 230);
            DrawText(g, title, 21, true, pale, new Rectangle(tile.X + 16, tile.Y + 9, tile.Width - 32, 29));
            double? before = samples.Length == 0 ? null : select(samples[0]);
            double? after = samples.Length == 0 ? null : select(samples[samples.Length - 1]);
            var available = samples.Where(item => select(item).HasValue).ToArray();
            string details = available.Length == 0 ? "Odczyt niedostępny" : "Przed " + SampleLabel(before, unit) + "  →  po " + SampleLabel(after, unit) +
                "   ·   maks. " + SampleLabel(available.Max(item => select(item)), unit);
            DrawText(g, details, 15, false, color, new Rectangle(tile.X + 16, tile.Y + 43, tile.Width - 32, 26));
            if (available.Length == 0) return;
            var plot = new Rectangle(tile.X + 16, tile.Y + 79, tile.Width - 32, tile.Height - 108);
            if (max == 0) max = Math.Max(1, Math.Ceiling(available.Max(item => select(item).Value) / 2) * 2);
            double elapsed = Math.Max(1, samples[samples.Length - 1].Milliseconds);
            DrawText(g, "0 s", 13, false, pale, new Rectangle(plot.Left, plot.Bottom + 3, 80, 20));
            DrawText(g, Time((float)elapsed), 13, false, pale, new Rectangle(plot.Right - 66, plot.Bottom + 3, 66, 20));
            using (var grid = new Pen(Color.FromArgb(55, 55, 60)))
            using (var line = new Pen(color, 2.5f))
            {
                for (int i = 0; i < 4; i++)
                    g.DrawLine(grid, plot.Left, plot.Top + plot.Height * i / 3, plot.Right, plot.Top + plot.Height * i / 3);
                var points = available.Select(item => new PointF(plot.Left + (float)(plot.Width * item.Milliseconds / elapsed),
                    plot.Bottom - (float)(plot.Height * Math.Min(max, select(item).Value) / max))).ToArray();
                var clip = g.Save();
                g.SetClip(new RectangleF(plot.Left - 3, plot.Top - 3, plot.Width * progress + 6, plot.Height + 6));
                if (points.Length > 1) g.DrawLines(line, points);
                else using (var dot = new SolidBrush(color)) g.FillEllipse(dot, points[0].X - 3, points[0].Y - 3, 6, 6);
                g.Restore(clip);
            }
        }
    }
}
