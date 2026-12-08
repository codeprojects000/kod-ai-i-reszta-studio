using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KaiLocal
{
    internal sealed class StudioStartup : ApplicationContext
    {
        private readonly Ollama ollama = new Ollama();

        public StudioStartup()
        {
            var splash = new StartupSplash();
            MainForm = splash;
            splash.Shown += delegate
            {
                var models = ollama.Models();
                splash.Begin(models, delegate
                {
                    var studio = new Studio(ollama, models);
                    MainForm = studio;
                    studio.Show();
                    splash.Close();
                    splash.Dispose();
                });
            };
            splash.Show();
        }
    }

    internal sealed class StartupSplash : Form
    {
        internal const int Duration = 3000;
        private readonly Timer timer = new Timer { Interval = 16 };
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Bitmap artwork;
        private readonly Font brandFont = new Font("Segoe UI Semibold", 25, FontStyle.Regular, GraphicsUnit.Pixel);
        private readonly Font headingFont = new Font("Segoe UI", 68, FontStyle.Bold, GraphicsUnit.Pixel);
        private readonly Font statusFont = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        private Task<Model[]> models;
        private Action ready;
        private string stage;

        public StartupSplash()
        {
            Text = "Kod, AI i reszta — uruchamianie STUDIO";
            AccessibleName = Text;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = true;
            ClientSize = new Size(640, 370);
            BackColor = Color.FromArgb(14, 14, 15);
            DoubleBuffered = true;
            stage = "Uruchamianie STUDIO";
            using (var stream = typeof(StartupSplash).Assembly.GetManifestResourceStream("Studio.Art"))
            {
                if (stream != null)
                    using (var image = Image.FromStream(stream)) artwork = new Bitmap(image);
            }
            timer.Tick += delegate
            {
                long elapsed = clock.ElapsedMilliseconds;
                string next = Stage(elapsed);
                if (next != stage) { stage = next; AccessibleDescription = stage; }
                if (elapsed < Duration) { Invalidate(); return; }
                timer.Stop();
                ready();
            };
        }

        public void Begin(Task<Model[]> scan, Action completed)
        {
            models = scan;
            ready = completed;
            clock.Restart();
            timer.Start();
        }

        private string Stage(long elapsed)
        {
            if (elapsed < 520) return "Ładowanie interfejsu";
            if (elapsed >= 2600) return "Otwieranie STUDIO";
            if (elapsed < 1150 || !models.IsCompleted) return "Sprawdzanie Ollamy i modeli lokalnych";
            if (models.Status != TaskStatus.RanToCompletion) return "Ollama niedostępna · możesz ją uruchomić w STUDIO";
            string names = string.Join("  ·  ", models.Result.Take(2).Select(item => item.name));
            return names.Length == 0 ? "Ollama gotowa · brak pobranych modeli" : "Wykryto modele  ·  " + names;
        }

        private static float Ease(float value)
        {
            value = Math.Max(0, Math.Min(1, value));
            return value * value * (3 - 2 * value);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float t = Math.Min(1, clock.ElapsedMilliseconds / (float)Duration);
            if (artwork != null)
            {
                float width = Width + 24 * t;
                float height = width * artwork.Height / artwork.Width;
                g.DrawImage(artwork, new RectangleF((Width - width) / 2, (Height - height) / 2, width, height));
            }
            using (var veil = new LinearGradientBrush(ClientRectangle, Color.FromArgb(205, 10, 10, 11),
                Color.FromArgb(123, 10, 10, 11), LinearGradientMode.Horizontal))
                g.FillRectangle(veil, ClientRectangle);
            using (var edge = new Pen(Color.FromArgb(104, 85, 60)))
                g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
            using (var light = new LinearGradientBrush(new RectangleF(0, 0, Width, 4), Color.Transparent, Color.Transparent,
                LinearGradientMode.Horizontal))
            {
                float left = 0.02f + t * 0.89f;
                light.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.Transparent, Color.Transparent, Color.FromArgb(231, 184, 114), Color.Transparent, Color.Transparent },
                    Positions = new[] { 0f, left, left + 0.03f, left + 0.06f, 1f }
                };
                g.FillRectangle(light, 0, 0, Width, 3);
            }
            float reveal = Ease(t * 3);
            float title = Ease((t - 0.10f) * 3.5f);
            using (var white = new SolidBrush(Color.FromArgb((int)(255 * reveal), 237, 233, 225)))
            using (var gold = new SolidBrush(Color.FromArgb((int)(255 * reveal), 230, 190, 129)))
            using (var logo = new SolidBrush(Color.FromArgb((int)(255 * title), 236, 199, 144)))
            using (var layout = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                layout.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                float x = 56;
                float y = 110 - 10 * reveal;
                foreach (string part in new[] { "Kod, ", "AI", " i reszta" })
                {
                    g.DrawString(part, brandFont, part == "AI" ? gold : white, new PointF(x, y), layout);
                    x += g.MeasureString(part, brandFont, PointF.Empty, layout).Width;
                }
                g.DrawString("STUDIO", headingFont, logo, new PointF(51, 152 - 17 * title), layout);
            }
            float progress = Math.Min(1, clock.ElapsedMilliseconds / 2870f);
            int fill = Math.Max(1, (int)((Width - 114) * progress));
            var rail = new Rectangle(57, Height - 79, Width - 114, 4);
            using (var track = new SolidBrush(Color.FromArgb(96, 93, 86))) g.FillRectangle(track, rail);
            using (var bar = new LinearGradientBrush(new Rectangle(rail.X, rail.Y, fill, 4),
                Color.FromArgb(146, 104, 60), Color.FromArgb(255, 215, 153), LinearGradientMode.Horizontal))
                g.FillRectangle(bar, rail.X, rail.Y, fill, rail.Height);
            TextRenderer.DrawText(g, stage, statusFont, new Rectangle(56, Height - 63, Width - 170, 29),
                Color.FromArgb(218, 210, 197), TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, ((int)(100 * progress)).ToString("00") + "%", statusFont,
                new Rectangle(Width - 110, Height - 63, 53, 29), Color.FromArgb(231, 190, 126),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                brandFont.Dispose();
                headingFont.Dispose();
                statusFont.Dispose();
                if (artwork != null) artwork.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
