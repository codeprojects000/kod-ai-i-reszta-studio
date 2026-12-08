using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace KaiLocal
{
    public sealed class Message
    {
        public string role { get; set; }
        public string content { get; set; }
        public string HtmlFile { get; set; }
        public string[] ToolLog { get; set; }
        public RunReport Run { get; set; }
        public ToolCall[] tool_calls { get; set; }
    }

    public sealed class Conversation
    {
        public List<Message> Messages { get; set; }
        public string Title { get; set; }
        public string Id { get; set; }
        public string ParentId { get; set; }
        public string ProjectId { get; set; }
        public int ForkAt { get; set; }
        public string Name { get { return Title ?? (Messages.Count == 0 ? "Nowa rozmowa" : Messages[0].content.Split('\n')[0].TrimEnd('\r')); } }
        public Conversation() { Messages = new List<Message>(); Id = Guid.NewGuid().ToString("N"); }
        public Conversation Branch(int index)
        {
            if (index < 0 || index >= Messages.Count) throw new ArgumentOutOfRangeException("index");
            return new Conversation { Title = "↳ " + Name.TrimStart('↳', ' '), ParentId = Id,
                ProjectId = ProjectId, ForkAt = index + 1,
                Messages = Messages.Take(index + 1).Select(m => new Message { role = m.role, content = m.content, HtmlFile = m.HtmlFile,
                    ToolLog = m.ToolLog, Run = m.Run }).ToList() };
        }
    }

    public sealed class StudioSettings
    {
        public int Theme { get; set; }
        public decimal? Temperature { get; set; }
        public decimal TopP { get; set; }
        public int MaxTokens { get; set; }
        public string WhisperExe { get; set; }
        public string WhisperModel { get; set; }
        public string ActiveProject { get; set; }
        public string ActiveAssistant { get; set; }
        public List<WorkspaceProfile> Projects { get; set; }
        public List<WorkspaceProfile> Assistants { get; set; }
        public StudioSettings() { TopP = 0.9m; Projects = new List<WorkspaceProfile>(); Assistants = new List<WorkspaceProfile>(); }
    }

    public sealed class WorkspaceProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Instructions { get; set; }
        public string Folder { get; set; }
        public string Model { get; set; }
        public string[] Files { get; set; }
        public WorkspaceProfile() { Id = Guid.NewGuid().ToString("N"); Files = new string[0]; }
        public override string ToString() { return Name; }
    }

    public sealed class PullUpdate
    {
        public string status { get; set; }
        public string digest { get; set; }
        public long total { get; set; }
        public long completed { get; set; }
        public string error { get; set; }
    }

    public sealed class RunningModels { public RunningModel[] models { get; set; } }
    public sealed class RunningModel
    {
        public string name { get; set; }
        public long size { get; set; }
        public long size_vram { get; set; }
    }
    public sealed class ModelDetails { public string[] capabilities { get; set; } }
    public sealed class ToolCall { public ToolFunction function { get; set; } }
    public sealed class ToolFunction
    {
        public string name { get; set; }
        public Dictionary<string, object> arguments { get; set; }
    }

    public sealed class RunReport
    {
        public string Model { get; set; }
        public long Duration { get; set; }
        public long FirstText { get; set; }
        public double Speed { get; set; }
        public long Tokens { get; set; }
        public int Context { get; set; }
        public bool Completed { get; set; }
        public HardwareSample[] Hardware { get; set; }
    }

    public sealed class Model
    {
        public string name { get; set; }
        public long size { get; set; }
        public string remote_host { get; set; }
        public string remote_model { get; set; }
        public override string ToString() { return string.Format("{0}  ·  {1:0.0} GB", name, size / 1e9); }
    }

    public sealed class ModelList { public List<Model> models { get; set; } }

    public sealed class Chunk
    {
        public Message message { get; set; }
        public bool done { get; set; }
        public string error { get; set; }
        public long eval_count { get; set; }
        public long eval_duration { get; set; }
        public long load_duration { get; set; }
        public double TokensPerSecond { get { return eval_duration > 0 ? eval_count * 1e9 / eval_duration : 0; } }
    }

    internal static class Storage
    {
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KAI Local AI");
        private static readonly string History = Path.Combine(Folder, "rozmowy.json");
        private static readonly string Settings = Path.Combine(Folder, "ustawienia.json");
        public static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        public static List<Conversation> Load()
        {
            if (File.Exists(History))
                return Json().Deserialize<List<Conversation>>(File.ReadAllText(History)) ?? new List<Conversation>();
            string oldPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".kai-local-history.json");
            if (!File.Exists(oldPath)) return new List<Conversation>();
            var old = Json().Deserialize<List<Message>>(File.ReadAllText(oldPath));
            if (old == null || old.Count == 0) return new List<Conversation>();
            var imported = new List<Conversation> { new Conversation { Messages = old } };
            Save(imported);
            return imported;
        }

        public static void Save(List<Conversation> chats)
        {
            Write(History, chats.Where(chat => chat.Messages.Count > 0).ToList());
        }

        public static StudioSettings LoadSettings()
        {
            try { return Json().Deserialize<StudioSettings>(File.ReadAllText(Settings)) ?? new StudioSettings(); }
            catch { return new StudioSettings(); }
        }

        public static void SaveSettings(StudioSettings settings) { Write(Settings, settings); }

        private static void Write(string destination, object data)
        {
            Directory.CreateDirectory(Folder);
            string temp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, Json().Serialize(data), new UTF8Encoding(false));
                if (File.Exists(destination)) File.Replace(temp, destination, null);
                else File.Move(temp, destination);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal sealed class Ollama
    {
        public const string Address = "http://127.0.0.1:11434";
        private readonly HttpClient client;

        public Ollama(HttpMessageHandler handler)
        {
            client = new HttpClient(handler) { BaseAddress = new Uri(Address), Timeout = Timeout.InfiniteTimeSpan };
        }

        public Ollama() : this(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { }

        public async Task<Model[]> Models()
        {
            using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
            using (var reply = await client.GetAsync("/api/tags", limit.Token).ConfigureAwait(false))
            {
                reply.EnsureSuccessStatusCode();
                var data = Storage.Json().Deserialize<ModelList>(await reply.Content.ReadAsStringAsync().ConfigureAwait(false));
                return (data.models ?? new List<Model>()).Where(model => model != null && model.size > 0
                    && !string.IsNullOrWhiteSpace(model.name) && string.IsNullOrEmpty(model.remote_host)
                    && string.IsNullOrEmpty(model.remote_model)
                    && !model.name.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase)
                    && !model.name.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase)).ToArray();
            }
        }

        public async Task<RunningModel> Running(string name)
        {
            using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
            using (var response = await client.GetAsync("/api/ps", limit.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var data = Storage.Json().Deserialize<RunningModels>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                return (data.models ?? new RunningModel[0]).FirstOrDefault(item => item.name == name);
            }
        }

        public async Task<bool> SupportsVision(string model, CancellationToken cancellation)
        {
            return await Supports(model, "vision", cancellation).ConfigureAwait(false);
        }

        public async Task<bool> Supports(string model, string capability, CancellationToken cancellation)
        {
            using (var payload = new StringContent(Storage.Json().Serialize(new { model }), Encoding.UTF8, "application/json"))
            using (var response = await client.PostAsync("/api/show", payload, cancellation).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var data = Storage.Json().Deserialize<ModelDetails>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                return (data.capabilities ?? new string[0]).Contains(capability, StringComparer.OrdinalIgnoreCase);
            }
        }

        public async Task Pull(string model, Action<PullUpdate> progress, CancellationToken token)
        {
            var json = Storage.Json();
            using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/pull"))
            {
                request.Content = new StringContent(json.Serialize(new { model, stream = true }), Encoding.UTF8, "application/json");
                using (var reply = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                using (token.Register(reply.Dispose))
                using (var reader = new StreamReader(await reply.Content.ReadAsStreamAsync().ConfigureAwait(false)))
                {
                    string line;
                    while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                    {
                        token.ThrowIfCancellationRequested();
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        var item = json.Deserialize<PullUpdate>(line);
                        if (!string.IsNullOrEmpty(item.error)) throw new IOException(item.error);
                        reply.EnsureSuccessStatusCode();
                        progress(item);
                        if (item.status == "success") return;
                    }
                    reply.EnsureSuccessStatusCode();
                }
            }
            token.ThrowIfCancellationRequested();
            throw new IOException("Pobieranie zakończyło się przed zapisem modelu.");
        }

        public async Task<Chunk> Chat(string model, List<Message> messages, double temperature, int context,
                                      Action<string> onText, CancellationToken cancellation, double topP = 0.9,
                                      int maxTokens = 0, byte[] image = null, LocalTools tools = null)
        {
            // Keep image bytes in the request only, never in the persisted conversation.
            var input = messages.Select(item => new Dictionary<string, object> { { "role", item.role }, { "content", item.content } }).ToList();
            if (image != null) input[input.Count - 1]["images"] = new[] { Convert.ToBase64String(image) };
            var options = new Dictionary<string, object> { { "temperature", temperature }, { "num_ctx", context }, { "top_p", topP } };
            if (maxTokens > 0) options["num_predict"] = maxTokens;
            if (tools != null)
            {
                var plan = await ChatCore(model, input, options, false, onText, cancellation, tools.Definitions()).ConfigureAwait(false);
                if (plan.message == null) throw new IOException("Model nie zwrócił odpowiedzi.");
                var calls = plan.message.tool_calls ?? new ToolCall[0];
                if (calls.Length == 0)
                {
                    if (!string.IsNullOrEmpty(plan.message.content)) onText(plan.message.content);
                    return plan;
                }
                input.Add(new Dictionary<string, object> { { "role", "assistant" }, { "content", plan.message.content ?? "" }, { "tool_calls", calls.Take(4).ToArray() } });
                foreach (ToolCall call in calls.Take(4))
                {
                    cancellation.ThrowIfCancellationRequested();
                    string name = call != null && call.function != null ? call.function.name : "nieznane";
                    input.Add(new Dictionary<string, object> { { "role", "tool" }, { "tool_name", name },
                        { "content", tools.Execute(call) } });
                }
            }
            return await ChatCore(model, input, options, true, onText, cancellation, null).ConfigureAwait(false);
        }

        private async Task<Chunk> ChatCore(string model, List<Dictionary<string, object>> input, Dictionary<string, object> options,
            bool stream, Action<string> onText, CancellationToken cancellation, object[] definitions)
        {
            var json = Storage.Json();
            var data = new Dictionary<string, object> { { "model", model }, { "messages", input }, { "stream", stream }, { "options", options } };
            if (definitions != null) data.Add("tools", definitions);
            using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat"))
            {
                request.Content = new StringContent(json.Serialize(data), Encoding.UTF8, "application/json");
                using (var reply = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false))
                using (cancellation.Register(reply.Dispose))
                {
                    if (!reply.IsSuccessStatusCode)
                    {
                        var failure = json.Deserialize<Chunk>(await reply.Content.ReadAsStringAsync().ConfigureAwait(false));
                        throw new IOException(failure != null && failure.error != null ? failure.error : reply.StatusCode.ToString());
                    }
                    if (!stream)
                    {
                        var result = json.Deserialize<Chunk>(await reply.Content.ReadAsStringAsync().ConfigureAwait(false));
                        if (!string.IsNullOrEmpty(result.error)) throw new IOException(result.error);
                        return result;
                    }
                    using (var reader = new StreamReader(await reply.Content.ReadAsStreamAsync().ConfigureAwait(false), Encoding.UTF8))
                    {
                        string line;
                        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            if (string.IsNullOrWhiteSpace(line)) continue;
                            Chunk part = json.Deserialize<Chunk>(line);
                            if (!string.IsNullOrEmpty(part.error)) throw new IOException(part.error);
                            if (part.message != null && !string.IsNullOrEmpty(part.message.content)) onText(part.message.content);
                            if (part.done) return part;
                        }
                    }
                }
            }
            cancellation.ThrowIfCancellationRequested();
            throw new IOException("Ollama zamknęła połączenie przed zakończeniem odpowiedzi.");
        }
    }
}
