using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using PseudoMaker.Core.Detection;
using PseudoMaker.Core.Mapping;
using PseudoMaker.Core.Orchestration;
using PseudoMaker.Web;

// Web UI for pseudo-maker. Everything stays in memory: uploads, cleaned files and
// mappings never touch the disk, and sessions are dropped after a few idle minutes.

const long MaxUploadBytes = 25L * 1024 * 1024;
string[] supportedExts = [".docx", ".txt", ".md"];
// Types a user can pick when adding a term by hand. CUSTOM → opaque placeholder.
HashSet<string> addableTypes = ["PERSON", "COMPANY", "CITY", "STREET", "EMAIL", "PHONE", "ID_NUMBER", "PERSONNUMMER", "ORGNR", "DATE", "CASE_NUMBER", "CUSTOM"];

// Container health check without curl or a shell (the runtime image has neither).
if (args is ["--healthcheck"])
{
    var url = (Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? "http://127.0.0.1:8765").Split(';')[0]
        .Replace("0.0.0.0", "127.0.0.1").Replace("+", "127.0.0.1").Replace("*", "127.0.0.1").TrimEnd('/');
    try
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        return (await http.GetAsync(url + "/api/health")).IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception) { return 1; }
}

var builder = WebApplication.CreateBuilder(args);
if (string.IsNullOrEmpty(builder.Configuration["urls"]) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
    builder.WebHost.UseUrls("http://127.0.0.1:8765");
builder.WebHost.ConfigureKestrel(k =>
{
    k.Limits.MaxRequestBodySize = 2 * MaxUploadBytes + 1024 * 1024; // restore sends two files
    k.AddServerHeader = false;
});
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = 2 * MaxUploadBytes + 1024 * 1024);
builder.Services.AddSingleton(sp => new DetectionPipeline(
    Enum.Parse<NerMode>(Environment.GetEnvironmentVariable("PSEUDO_MAKER_NER") ?? "auto", ignoreCase: true),
    Enum.Parse<EnglishMode>(Environment.GetEnvironmentVariable("PSEUDO_MAKER_ENGLISH_NER") ?? "auto", ignoreCase: true),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger("Detection")));
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SessionStore>());

var app = builder.Build();
var seed = int.TryParse(Environment.GetEnvironmentVariable("PSEUDO_MAKER_SEED"), out var s) ? s : (int?)null;
app.Services.GetRequiredService<DetectionPipeline>().Load(); // at start-up, not on the first upload

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["Referrer-Policy"] = "no-referrer";
    h["X-Frame-Options"] = "DENY";
    h["Cache-Control"] = "no-store";
    h["Content-Security-Policy"] =
        "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; connect-src 'self'; " +
        "frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    try { await next(); }
    catch (ApiError e)
    {
        ctx.Response.StatusCode = e.Status;
        await ctx.Response.WriteAsJsonAsync(new { detail = e.Message });
    }
});

var web = Path.Combine(AppContext.BaseDirectory, "wwwroot");
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(web), RequestPath = "/static" });
app.MapGet("/", () => Results.File(Path.Combine(web, "index.html"), "text/html; charset=utf-8"));

static string Ext(string? name) => Path.GetExtension(name ?? "").ToLowerInvariant();
static string Stem(string? name) => Path.GetFileNameWithoutExtension(name ?? "output");

static async Task<byte[]> ReadUpload(IFormFile file)
{
    if (file.Length > MaxUploadBytes) throw new ApiError(413, $"File too large (max {MaxUploadBytes / (1024 * 1024)} MB)");
    using var ms = new MemoryStream();
    await file.CopyToAsync(ms);
    return ms.ToArray();
}

object PreviewState(CleanSession c) => new Dictionary<string, object>
{
    ["entities"] = c.Entities(),
    ["candidates"] = c.Candidates(),
    ["document"] = c.DocumentView(),
};

app.MapPost("/api/clean/upload", async (HttpRequest req, SessionStore store, DetectionPipeline pipeline) =>
{
    var form = await req.ReadFormAsync();
    var file = form.Files["file"] ?? throw new ApiError(400, "No file uploaded");
    var ext = Ext(file.FileName);
    if (!supportedExts.Contains(ext)) throw new ApiError(400, $"Unsupported file type: {ext}");
    var bytes = await ReadUpload(file);
    CleanSession clean;
    try { clean = await Task.Run(() => CleanSession.Preview(file.FileName, bytes, pipeline, seed)); }
    catch (Exception e) when (e is FormatException or DecoderFallbackException or InvalidDataException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
    { throw new ApiError(400, $"Could not read the file: {e.Message}"); }
    catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
    { throw new ApiError(400, "The file takes too long to check. Split it into smaller files and try again."); }
    var session = store.Create(Stem(file.FileName), ext);
    session.Clean = clean;
    var state = new Dictionary<string, object>((Dictionary<string, object>)PreviewState(clean))
    {
        ["session_id"] = session.Id,
        ["filename"] = file.FileName,
    };
    return Results.Json(state);
});

app.MapPost("/api/clean/add-term", async (HttpRequest req, SessionStore store) =>
{
    var form = await req.ReadFormAsync();
    var session = store.Get(form["session_id"]);
    var type = form["type"].FirstOrDefault() ?? "PERSON";
    if (!addableTypes.Contains(type.ToUpperInvariant())) throw new ApiError(400, $"Unsupported type: {type}");
    var clean = session.Clean ?? throw new ApiError(400, "Nothing to edit in this session");
    lock (session)
    {
        int added;
        try { added = clean.AddTerm(form["term"].FirstOrDefault() ?? "", type); }
        catch (ArgumentException e) { throw new ApiError(400, e.Message); }
        var state = new Dictionary<string, object>((Dictionary<string, object>)PreviewState(clean)) { ["added"] = added };
        return Results.Json(state);
    }
});

app.MapPost("/api/clean/set-fake", async (HttpRequest req, SessionStore store) =>
{
    var form = await req.ReadFormAsync();
    var session = store.Get(form["session_id"]);
    var clean = session.Clean ?? throw new ApiError(400, "Nothing to edit in this session");
    var id = form["entity_id"].FirstOrDefault() ?? "";
    lock (session)
    {
        try { clean.SetFake(id, form["fake"].FirstOrDefault() ?? ""); }
        catch (KeyNotFoundException) { throw new ApiError(400, $"Unknown entity id: {id}"); }
        catch (ArgumentException e) { throw new ApiError(400, e.Message); }
        return Results.Json(PreviewState(clean));
    }
});

app.MapPost("/api/clean/finalize", async (HttpRequest req, SessionStore store) =>
{
    var form = await req.ReadFormAsync();
    var session = store.Get(form["session_id"]);
    var clean = session.Clean ?? throw new ApiError(400, "Nothing to finalize in this session");
    var excluded = (form["excluded_ids"].FirstOrDefault() ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToHashSet();
    var customFakes = form["custom_fakes"].FirstOrDefault() ?? "";
    lock (session)
    {
        if (customFakes.Trim().Length > 0)
        {
            Dictionary<string, JsonElement>? overrides;
            try { overrides = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(customFakes); }
            catch (JsonException e) { throw new ApiError(400, $"custom_fakes must be JSON: {e.Message}"); }
            foreach (var (id, value) in overrides ?? [])
            {
                if (excluded.Contains(id)) continue;
                if (value.ValueKind != JsonValueKind.String || value.GetString()!.Trim().Length == 0)
                    throw new ApiError(400, $"Empty fake for {id}");
                try { clean.SetFake(id, value.GetString()!); }
                catch (KeyNotFoundException) { throw new ApiError(400, $"Unknown entity id: {id}"); }
            }
        }
        var (cleaned, mapping) = clean.Finalize(excluded);
        session.Files["cleaned"] = ($"{session.Stem}_CLEANED{session.Ext}", cleaned);
        session.Files["mapping"] = ($"{session.Stem}_MAPPING.json", Encoding.UTF8.GetBytes(mapping));
        return Results.Json(new
        {
            cleaned_url = $"/api/download/{session.Id}/cleaned",
            mapping_url = $"/api/download/{session.Id}/mapping",
            cleaned_name = session.Files["cleaned"].Name,
            mapping_name = session.Files["mapping"].Name,
            leftovers = clean.Leftovers,
            kept_entity_count = clean.Entities().Count(e => !excluded.Contains(e.Id)),
        });
    }
});

app.MapGet("/api/download/{sessionId}/{kind}", (string sessionId, string kind, SessionStore store) =>
{
    var session = store.Get(sessionId);
    if (kind is not ("cleaned" or "mapping" or "restored" or "audit")) throw new ApiError(400, $"Unknown download kind: {kind}");
    if (!session.Files.TryGetValue(kind, out var f)) throw new ApiError(404, "File not ready");
    var type = Ext(f.Name) switch
    {
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".json" => "application/json",
        ".md" => "text/markdown; charset=utf-8",
        _ => "text/plain; charset=utf-8",
    };
    return Results.File(f.Content, type, f.Name);
});

app.MapPost("/api/restore", async (HttpRequest req, SessionStore store) =>
{
    var form = await req.ReadFormAsync();
    var document = form.Files["document"] ?? throw new ApiError(400, "No document uploaded");
    var mappingFile = form.Files["mapping"] ?? throw new ApiError(400, "No mapping uploaded");
    var ext = Ext(document.FileName);
    if (!supportedExts.Contains(ext)) throw new ApiError(400, $"Unsupported file type: {ext}");
    if (Ext(mappingFile.FileName) != ".json") throw new ApiError(400, "Mapping must be .json");
    var threshold = int.TryParse(form["fuzzy_threshold"].FirstOrDefault(), out var t) ? Math.Clamp(t, 50, 100) : 92;
    var docBytes = await ReadUpload(document);
    var mapBytes = await ReadUpload(mappingFile);

    List<MappingRecord> entries;
    string? sourceFile = null;
    try
    {
        var json = Encoding.UTF8.GetString(mapBytes);
        entries = MappingFile.Parse(json);
        sourceFile = JsonSerializer.Deserialize<MappingDocument>(json, MappingFile.Json)?.SourceFile;
    }
    catch (Exception e) when (e is JsonException or FormatException) { throw new ApiError(400, $"Invalid mapping file: {e.Message}"); }

    var stem = Stem(sourceFile ?? document.FileName);
    var session = store.Create(stem, ext);
    byte[] restored;
    PseudoMaker.Core.Restore.RestoreReport report;
    try { (restored, report) = await Task.Run(() => RestoreService.Restore(document.FileName, docBytes, entries, threshold)); }
    catch (Exception e) when (e is DecoderFallbackException or InvalidDataException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
    { throw new ApiError(400, $"Could not read the file: {e.Message}"); }
    var restoredName = $"{stem}_RESTORED{ext}";
    var auditName = $"{stem}_AUDIT.json";
    session.Files["restored"] = (restoredName, restored);
    session.Files["audit"] = (auditName, Encoding.UTF8.GetBytes(RestoreService.AuditLog(report, restoredName, mappingFile.FileName)));
    return Results.Json(new
    {
        session_id = session.Id,
        restored_url = $"/api/download/{session.Id}/restored",
        restored_name = restoredName,
        audit_url = $"/api/download/{session.Id}/audit",
        audit_name = auditName,
        report,
    });
});

app.MapPost("/api/session/{sessionId}/close", (string sessionId, SessionStore store) =>
{
    store.Remove(sessionId);
    return Results.Json(new { ok = true });
});

app.MapGet("/api/health", (SessionStore store, DetectionPipeline p) =>
    Results.Json(new { ok = true, sessions = store.Count, swedish_model = p.HasSwedishModel, english_model = p.HasEnglishModel }));

app.Run();
return 0;

namespace PseudoMaker.Web
{
    /// <summary>An error returned to the UI as <c>{"detail": message}</c>, like the Python server.</summary>
    public sealed class ApiError(int status, string message) : Exception(message)
    {
        public int Status { get; } = status;
    }

    public sealed class WebSession(string id, string stem, string ext)
    {
        public string Id { get; } = id;
        public string Stem { get; } = stem;
        public string Ext { get; } = ext;
        public CleanSession? Clean { get; set; }
        public Dictionary<string, (string Name, byte[] Content)> Files { get; } = [];
        public DateTime LastUsed { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// In-memory sessions, dropped after <c>PSEUDO_MAKER_SESSION_TTL</c> seconds without use
    /// (default 300). Nothing is written to disk.
    /// </summary>
    public sealed class SessionStore : BackgroundService
    {
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, WebSession> _sessions = new();
        readonly TimeSpan _ttl = TimeSpan.FromSeconds(
            int.TryParse(Environment.GetEnvironmentVariable("PSEUDO_MAKER_SESSION_TTL"), out var t) && t > 0 ? t : 300);

        public int Count => _sessions.Count;

        public WebSession Create(string stem, string ext)
        {
            var id = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
            var s = new WebSession(id, stem, ext);
            _sessions[id] = s;
            return s;
        }

        public WebSession Get(string? id)
        {
            if (id is null || !_sessions.TryGetValue(id, out var s)) throw new ApiError(404, "Unknown session");
            s.LastUsed = DateTime.UtcNow;
            return s;
        }

        public void Remove(string id)
        {
            if (_sessions.TryRemove(id, out var s)) s.Clean?.Dispose();
        }

        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            while (await timer.WaitForNextTickAsync(stop))
                foreach (var (id, s) in _sessions)
                    if (DateTime.UtcNow - s.LastUsed > _ttl) Remove(id);
        }
    }
}
