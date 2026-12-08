using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KaiLocal
{
    internal sealed class MicrophoneRecording : IDisposable
    {
        private const string Alias = "kai_local_microphone";
        private bool recording;

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int mciSendString(string command, StringBuilder response, int capacity, IntPtr callback);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern bool mciGetErrorString(int error, StringBuilder message, int capacity);

        private static void Command(string value)
        {
            int error = mciSendString(value, null, 0, IntPtr.Zero);
            if (error == 0) return;
            var message = new StringBuilder(240);
            mciGetErrorString(error, message, message.Capacity);
            throw new IOException("Windows audio: " + message);
        }

        public MicrophoneRecording()
        {
            Command("open new type waveaudio alias " + Alias);
            try
            {
                Command("set " + Alias + " time format ms format tag pcm bitspersample 16 channels 1 samplespersec 16000 alignment 2 bytespersec 32000");
                Command("record " + Alias);
                recording = true;
            }
            catch { mciSendString("close " + Alias, null, 0, IntPtr.Zero); throw; }
        }

        public void Save(string file)
        {
            Command("stop " + Alias);
            Command("save " + Alias + " \"" + file + "\" wait");
        }

        public void Dispose()
        {
            if (!recording) return;
            recording = false;
            mciSendString("close " + Alias, null, 0, IntPtr.Zero);
        }
    }

    internal sealed partial class Studio
    {
        private MicrophoneRecording whisperRecording;
        private CancellationTokenSource whisperTask;
        private readonly System.Windows.Forms.Timer whisperTimer = new System.Windows.Forms.Timer { Interval = 60000 };

        private bool ConfigureWhisper()
        {
            using (var dialog = new OpenFileDialog { Title = "Wybierz whisper-cli.exe", Filter = "whisper-cli.exe|whisper-cli.exe" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                string executable = dialog.FileName;
                dialog.Title = "Wybierz wielojęzyczny model Whisper, np. ggml-base.bin";
                dialog.Filter = "Model GGML|ggml-*.bin";
                dialog.FileName = "";
                if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                if (dialog.FileName.EndsWith(".en.bin", StringComparison.OrdinalIgnoreCase))
                {
                    status.Text = "Wybierz wielojęzyczny plik modelu, np. ggml-base.bin.";
                    return false;
                }
                settings.WhisperExe = executable;
                settings.WhisperModel = dialog.FileName;
                status.Text = "Whisper gotowy do lokalnego dyktowania.";
                SavePreferences();
                return true;
            }
        }

        private void BeginWhisper()
        {
            if (generation != null || IsListening) return;
            if ((!File.Exists(settings.WhisperExe) || !File.Exists(settings.WhisperModel)) && !ConfigureWhisper()) return;
            try
            {
                if (speaker != null) speaker.SpeakAsyncCancelAll();
                whisperRecording = new MicrophoneRecording();
                whisperTimer.Start();
                voiceButton.Text = "Nagrywam ▾";
                status.Text = "Nagrywam do 60 s. Menu Głos kończy nagranie wcześniej.";
                UpdateButtons();
            }
            catch (Exception error) { status.Text = "Mikrofon: " + error.Message; }
        }

        private async Task FinishWhisper()
        {
            if (whisperRecording == null) return;
            whisperTimer.Stop();
            var recording = whisperRecording;
            whisperRecording = null;
            string stem = Path.Combine(Path.GetTempPath(), "kai-" + Guid.NewGuid().ToString("N"));
            string wave = stem + ".wav";
            string transcriptFile = stem + ".txt";
            whisperTask = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var token = whisperTask.Token;
            bool recognized = false;
            try
            {
                using (recording) recording.Save(wave);
                status.Text = "Whisper rozpoznaje nagranie lokalnie…";
                voiceButton.Text = "Whisper ▾";
                UpdateButtons();
                string exe = settings.WhisperExe;
                string model = settings.WhisperModel;
                string result = await Task.Run(delegate
                {
                    var info = new ProcessStartInfo(exe, "-m \"" + model + "\" -f \"" + wave + "\" -l pl -nt -otxt -of \"" + stem + "\"")
                    {
                        WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true
                    };
                    token.ThrowIfCancellationRequested();
                    using (var child = Process.Start(info))
                    {
                        child.BeginOutputReadLine();
                        Task<string> errors = child.StandardError.ReadToEndAsync();
                        using (token.Register(delegate { try { if (!child.HasExited) child.Kill(); } catch (InvalidOperationException) { }
                            catch (System.ComponentModel.Win32Exception) { } }))
                            child.WaitForExit();
                        token.ThrowIfCancellationRequested();
                        if (child.ExitCode != 0 || !File.Exists(transcriptFile))
                            throw new IOException(errors.Result.Split('\n').LastOrDefault(line => !string.IsNullOrWhiteSpace(line)) ??
                                "Whisper nie zapisał wyniku.");
                        return File.ReadAllText(transcriptFile, Encoding.UTF8).Trim();
                    }
                }, token);
                if (IsDisposed || Disposing) return;
                if (result.Length > 0)
                {
                    recognized = true;
                    if (compose.Text.Length > 0 && !char.IsWhiteSpace(compose.Text[compose.Text.Length - 1])) compose.AppendText(" ");
                    compose.AppendText(result);
                }
                status.Text = result.Length == 0 ? "Whisper nie wykrył wypowiedzi." : "Tekst wpisany do pola wiadomości. Sprawdź go przed wysłaniem.";
            }
            catch (Exception error)
            {
                if (!IsDisposed && !Disposing)
                    status.Text = token.IsCancellationRequested ? "Rozpoznawanie zakończone bez wyniku." : "Whisper: " + error.Message;
            }
            finally
            {
                whisperTask.Dispose();
                whisperTask = null;
                foreach (string file in new[] { wave, transcriptFile })
                {
                    try { File.Delete(file); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                if (!IsDisposed && !Disposing) { voiceButton.Text = "Głos ▾"; UpdateButtons(); }
            }
            if (!IsDisposed && !Disposing) await CompleteVoiceExchange(recognized);
        }
    }
}
