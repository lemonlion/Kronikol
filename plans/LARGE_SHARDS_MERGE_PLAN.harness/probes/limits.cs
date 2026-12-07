// Which .NET readers stop on a JSON document of N bytes read from a NON-seekable stream (as a zstd decoder gives).
// Usage: dotnet run limits.cs -- <mode> <megabytes>   mode = readtoend | jsondocument | serializer | utf8reader
using System.Text;
using System.Text.Json;

var mode = args[0];
long target = long.Parse(args[1]) * 1_000_000L;
var sw = System.Diagnostics.Stopwatch.StartNew();
try
{
    using var s = new JsonGen(target);
    switch (mode)
    {
        case "readtoend":
            using (var r = new StreamReader(s, Encoding.UTF8)) Console.WriteLine($"string length {r.ReadToEnd().Length:N0}");
            break;
        case "jsondocument":
            using (var d = JsonDocument.Parse(s, new JsonDocumentOptions { MaxDepth = 1024 })) Console.WriteLine($"items {d.RootElement.GetProperty("items").GetArrayLength():N0}");
            break;
        case "serializer":
            var m = JsonSerializer.Deserialize<Model>(s, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            Console.WriteLine($"items {m!.Items.Count:N0}");
            break;
        case "utf8reader":
            Console.WriteLine($"items {Utf8Count(s):N0}");
            break;
    }
    Console.WriteLine($"{mode} OK at {s.Produced:N0} bytes in {sw.Elapsed.TotalSeconds:F1}s, peak working set {Environment.WorkingSet / 1e6:N0} MB (GC total {GC.GetTotalMemory(false) / 1e6:N0} MB)");
}
catch (Exception e)
{
    Console.WriteLine($"{mode} FAILED after {sw.Elapsed.TotalSeconds:F1}s: {e.GetType().FullName}: {e.Message}");
    Console.WriteLine(e.StackTrace?.Split('\n').Take(6).Aggregate((a, b) => a + "\n" + b));
}

static long Utf8Count(Stream s)
{
    // Utf8JsonReader over a refilled buffer: the buffer only ever holds the longest token.
    var buffer = new byte[1 << 20]; int len = 0; long items = 0; var state = new JsonReaderState(new JsonReaderOptions { MaxDepth = 1024 });
    bool final = false;
    while (true)
    {
        if (!final) { int n = s.Read(buffer, len, buffer.Length - len); if (n == 0) final = true; len += n; }
        var reader = new Utf8JsonReader(buffer.AsSpan(0, len), final, state);
        while (reader.Read()) if (reader.TokenType == JsonTokenType.StartObject && reader.CurrentDepth == 2) items++;
        state = reader.CurrentState;
        int used = (int)reader.BytesConsumed;
        Buffer.BlockCopy(buffer, used, buffer, 0, len - used); len -= used;
        if (final && len == 0) break;
        if (len == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        if (final) break;
    }
    return items;
}

record Item(string Id, string Content);
record Model(List<Item> Items);

/// <summary>{"items":[{"id":"1","content":"xxxx...(200 KB)"},...]} generated as it is read; not seekable.</summary>
sealed class JsonGen(long target) : Stream
{
    readonly byte[] body = Encoding.ASCII.GetBytes(new string('x', 200_000));
    byte[] pending = Encoding.ASCII.GetBytes("{\"items\":[");
    int pos; long n; bool closed;
    public long Produced { get; private set; }
    public override int Read(byte[] buffer, int offset, int count)
    {
        if (pos == pending.Length)
        {
            if (closed) return 0;
            if (Produced >= target) { pending = Encoding.ASCII.GetBytes("]}"); closed = true; }
            else pending = Encoding.ASCII.GetBytes((n++ == 0 ? "" : ",") + "{\"id\":\"" + n + "\",\"content\":\"" + Encoding.ASCII.GetString(body) + "\"}");
            pos = 0;
        }
        int c = Math.Min(count, pending.Length - pos);
        Buffer.BlockCopy(pending, pos, buffer, offset, c); pos += c; Produced += c; return c;
    }
    public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException(); public override long Position { get => Produced; set => throw new NotSupportedException(); }
    public override void Flush() { } public override long Seek(long o, SeekOrigin so) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
}
