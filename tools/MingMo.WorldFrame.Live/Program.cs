using MingMo.Live;
using MingMo.WorldFrame;
using System.Text.Json;
using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 64L * 1024 * 1024);
if (string.IsNullOrEmpty(builder.Configuration["urls"])) builder.WebHost.UseUrls("http://127.0.0.1:5197");
var app = builder.Build();
var desk = new WorldDesk();
var terrain = new Lazy<JsonElement>(WorldSession.Terrain);
var assembly = typeof(WorldDesk).Assembly;
app.Use(async (context, next) =>
{
    var r = context.Request;
    if (r.Method == "POST" && (r.Headers["X-World-View"] != "1" || !r.HasJsonContentType()))
    {
        context.Response.StatusCode=400;
        return;
    }
    context.Response.Headers["Cache-Control"]="no-store";
    context.Response.Headers["X-Content-Type-Options"]="nosniff";
    context.Response.Headers["Content-Security-Policy"]="default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; object-src 'none'; frame-ancestors 'none'; base-uri 'none'";
    try { await next(context); }
    catch (Exception ex) when (!context.Response.HasStarted)
    {
        Console.Error.WriteLine(ex.Message);
        context.Response.StatusCode=ex is InvalidOperationException ? 409 : 400;
        string message=r.Path=="/api/load" ? "无法读取。请选择同版本的完整世界存档，原世界仍然保留。" :
            ex is ArgumentException or InvalidOperationException && ex.Message.Any(c=>c>127) ? ex.Message :
            "这次操作未能完成。请保留当前存档并检查输入。";
        await context.Response.WriteAsJsonAsync(new {message});
    }
});

foreach (var (file,type) in new[]{ ("index.html","text/html"), ("atlas.js","text/javascript"),
    ("app.js","text/javascript"), ("style.css","text/css"), ("mark.svg","image/svg+xml") })
    app.MapGet(file=="index.html" ? "/" : "/"+file,
        () => Results.Stream(assembly.GetManifestResourceStream(file)!, type+"; charset=utf-8"));
app.MapGet("/api/terrain", () => terrain.Value);
app.MapGet("/api/world", desk.Read);
app.MapPost("/api/new", (OpeningRequest o, string revision) => desk.Open(revision,o));
app.MapPost("/api/step", (StepRequest step) => desk.Advance(step));
app.MapPost("/api/load", (string revision, JsonElement contents) => desk.Load(revision,contents));
app.MapPost("/api/save", (string revision) => desk.Save(revision));
app.Lifetime.ApplicationStarted.Register(() => {
    Console.WriteLine("明末 · 世界观察器   "+string.Join("   ",app.Urls));
    Console.WriteLine("关闭窗口前，请先在浏览器内保存世界。");
    var local = app.Urls.FirstOrDefault(url => url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal));
    if (local != null && (OperatingSystem.IsWindows() || builder.Configuration["open"] == "true"))
        try { Process.Start(new ProcessStartInfo(local) { UseShellExecute=true }); }
        catch { Console.WriteLine("请用浏览器访问上面的网址。"); }
});
app.Run();
