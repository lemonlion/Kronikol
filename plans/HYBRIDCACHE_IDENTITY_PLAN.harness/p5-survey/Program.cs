// P5 (#214): which libraries hand work to a flow that does not inherit the caller's execution context. Reads metadata and IL only; loads nothing.
// usage: p5 <nuget packages dir> <shared framework dirs...>
using System.Collections.Concurrent;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

var cuts = new HashSet<(string, string)> { ("ThreadPool", "UnsafeQueueUserWorkItem"), ("ExecutionContext", "SuppressFlow"), ("Thread", "UnsafeStart"), ("ThreadPool", "UnsafeRegisterWaitForSingleObject") };
var files = new List<string>();
foreach (var shared in args.Skip(1)) files.AddRange(Directory.GetFiles(shared, "*.dll"));
foreach (var package in Directory.GetDirectories(args[0]))
{
    var name = Path.GetFileName(package);
    if (name.StartsWith("kronikol") || name.StartsWith("microsoft.netcore.app") || name.StartsWith("microsoft.aspnetcore.app") || name.StartsWith("ikvm") || name.StartsWith("microsoft.codeanalysis") || name.StartsWith("microsoft.windowsdesktop")) continue;
    var newest = Directory.GetDirectories(package).OrderByDescending(d => Version.TryParse(Path.GetFileName(d).Split('-')[0], out var v) ? v : new Version(0, 0)).FirstOrDefault();
    if (newest is null || !Directory.Exists(Path.Combine(newest, "lib"))) continue;
    var tfm = Directory.GetDirectories(Path.Combine(newest, "lib")).Select(Path.GetFileName).OrderByDescending(Rank).First();
    if (Rank(tfm) > 0) files.AddRange(Directory.GetFiles(Path.Combine(newest, "lib", tfm!), "*.dll"));
}
static int Rank(string? t) => t is null ? 0 : t.StartsWith("net10") ? 100 : t.StartsWith("net9") ? 90 : t.StartsWith("net8") ? 80 : t.StartsWith("net7") ? 70 : t.StartsWith("net6") ? 60 : t.StartsWith("netcoreapp") ? 50 : t.StartsWith("netstandard2.1") ? 40 : t.StartsWith("netstandard") ? 30 : 0;

var found = new ConcurrentBag<(string File, string Api, string Method)>();
Parallel.ForEach(files.Distinct(), new ParallelOptions { MaxDegreeOfParallelism = 4 }, file =>
{
    try
    {
        using var pe = new PEReader(File.OpenRead(file)); if (!pe.HasMetadata) return;
        var md = pe.GetMetadataReader(); var tokens = new Dictionary<int, string>();
        foreach (var h in md.MemberReferences)
        {
            var m = md.GetMemberReference(h); if (m.Parent.Kind != HandleKind.TypeReference) continue;
            var key = (md.GetString(md.GetTypeReference((TypeReferenceHandle)m.Parent).Name), md.GetString(m.Name));
            if (cuts.Contains(key)) tokens[MetadataTokens.GetToken(h)] = key.Item1 + "." + key.Item2;
        }
        if (tokens.Count == 0) return;
        for (var i = 1; i <= md.GetTableRowCount(TableIndex.MethodSpec); i++)
        {
            var spec = md.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(i));
            if (tokens.TryGetValue(MetadataTokens.GetToken(spec.Method), out var api)) tokens[MetadataTokens.GetToken(MetadataTokens.MethodSpecificationHandle(i))] = api;
        }
        foreach (var h in md.MethodDefinitions)
        {
            var d = md.GetMethodDefinition(h); if (d.RelativeVirtualAddress == 0) continue;
            var il = pe.GetMethodBody(d.RelativeVirtualAddress).GetILReader();
            var bytes = il.ReadBytes(il.Length);
            for (var i = 0; i + 4 < bytes.Length; i++)
                if (bytes[i] is 0x28 or 0x6F && tokens.TryGetValue(BitConverter.ToInt32(bytes, i + 1), out var api))
                    found.Add((Path.GetFileNameWithoutExtension(file), api, Type(md, d.GetDeclaringType()) + "." + md.GetString(d.Name)));
        }
    }
    catch (BadImageFormatException) { }
});
static string Type(MetadataReader md, TypeDefinitionHandle h) { var t = md.GetTypeDefinition(h); var n = md.GetString(t.Name); var o = t.GetDeclaringType(); return o.IsNil ? md.GetString(t.Namespace) + "." + n : Type(md, o) + "+" + n; }
Console.WriteLine($"{files.Distinct().Count()} assemblies read, {found.Select(f => f.File).Distinct().Count()} of them cut a flow somewhere");
foreach (var g in found.Distinct().GroupBy(f => f.File).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine(g.Key);
    foreach (var f in g.OrderBy(f => f.Method, StringComparer.Ordinal).Take(14)) Console.WriteLine($"    {f.Api}  in  {f.Method}");
    if (g.Count() > 14) Console.WriteLine($"    ... {g.Count() - 14} more");
}
