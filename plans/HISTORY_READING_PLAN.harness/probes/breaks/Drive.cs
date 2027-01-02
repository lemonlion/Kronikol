using System.Collections;
using System.Diagnostics;
using System.Reflection;

// Drive WORK.tsv [OUT]: each line is a break, a tab, the method to try first (Class.Method, or empty), a tab, and the full names of its classes with spaces between.
var folder = AppContext.BaseDirectory;
AppDomain.CurrentDomain.AssemblyResolve += (_, asked) => Path.Combine(folder, new AssemblyName(asked.Name).Name + ".dll") is var file && File.Exists(file) ? Assembly.LoadFrom(file) : null;
var say = Console.Out;
var tests = Assembly.LoadFrom(Path.Combine(folder, "Kronikol.Tests.dll"));
var on = Assembly.LoadFrom(Path.Combine(folder, "Kronikol.dll")).GetType("Kronikol.Mutant")!.GetField("On", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
var watch = Stopwatch.StartNew();
void Say(string line) { lock (say) { say.WriteLine(line); say.Flush(); } }

static IEnumerable<object?[]> RowsOf(MethodInfo method)
{
    var data = method.GetCustomAttributesData().Select(a => a.AttributeType.Name).ToHashSet();
    if (!data.Any(name => name.EndsWith("DataAttribute", StringComparison.Ordinal))) { yield return []; yield break; }
    foreach (var attribute in method.GetCustomAttributes(inherit: true))
        switch (attribute.GetType().Name)
        {
            case "InlineDataAttribute": yield return (object?[])attribute.GetType().GetProperty("Data")!.GetValue(attribute)!; break;
            case "MemberDataAttribute":
            {
                var name = (string)attribute.GetType().GetProperty("MemberName")!.GetValue(attribute)!;
                var of = (Type?)attribute.GetType().GetProperty("MemberType")?.GetValue(attribute) ?? method.DeclaringType!;
                var arguments = (object?[]?)attribute.GetType().GetProperty("Arguments")?.GetValue(attribute) ?? [];
                const BindingFlags any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
                var rows = of.GetProperty(name, any)?.GetValue(null) ?? of.GetField(name, any)?.GetValue(null) ?? of.GetMethod(name, any)?.Invoke(null, arguments);
                foreach (var row in (IEnumerable)rows!)
                    yield return row switch { object?[] plain => plain, null => [null], _ => row.GetType().GetInterfaces().FirstOrDefault(i => i.Name == "ITheoryDataRow")?.GetMethod("GetData") is { } get ? (object?[])get.Invoke(row, null)! : [row] };
                break;
            }
            case var other when other.EndsWith("DataAttribute", StringComparison.Ordinal): throw new NotSupportedException(other);
        }
}

static object?[] Fitted(MethodInfo method, object?[] row)
{
    var parameters = method.GetParameters();
    return [.. parameters.Select((p, i) => i >= row.Length ? p.DefaultValue : row[i] is { } value && !p.ParameterType.IsInstanceOfType(value) && Nullable.GetUnderlyingType(p.ParameterType) is null && !p.ParameterType.IsEnum && value is IConvertible
        ? Convert.ChangeType(value, p.ParameterType, System.Globalization.CultureInfo.InvariantCulture) : row[i])];
}

// Null where every case passes; else the first that fails.
string? Failing(MethodInfo method)
{
    foreach (var row in RowsOf(method))
    {
        object? instance = null;
        try
        {
            instance = method.IsStatic ? null : Activator.CreateInstance(method.DeclaringType!);
            if (method.Invoke(instance, Fitted(method, row)) is Task task)
                task.GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            var inner = exception is TargetInvocationException { InnerException: { } its } ? its : exception;
            if (!inner.GetType().Name.Contains("Skip", StringComparison.Ordinal) && !inner.Message.StartsWith("$XunitDynamicSkip$", StringComparison.Ordinal))
                return $"{method.DeclaringType!.Name}.{method.Name}({string.Join(", ", row.Select(v => v?.ToString() ?? "null"))})  {inner.GetType().Name}: {inner.Message.ReplaceLineEndings(" ")}";
        }
        finally { try { (instance as IDisposable)?.Dispose(); } catch { } }
    }
    return null;
}

MethodInfo[] FactsOf(Type type) => [.. type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public).Where(m => m.GetCustomAttributesData().Any(a => a.AttributeType.Name is "FactAttribute" or "TheoryAttribute" || a.AttributeType.BaseType?.Name is "FactAttribute" or "TheoryAttribute"))];
MethodInfo? Named(string classes, string method)
{
    var (type, name) = (method.Split('.')[^2], method.Split('.')[^1]);
    return (classes.Split(' ').Select(c => tests.GetType(c)).FirstOrDefault(t => t?.Name == type) ?? tests.GetTypes().FirstOrDefault(t => t.Name == type))?.GetMethods().FirstOrDefault(m => m.Name == name);
}

var work = File.ReadAllLines(args[0]).Where(l => l.Length > 0).Select(l => l.Split('\t')).Select(l => (Name: l[0], Hint: l[1], Classes: l[2])).ToList();
Console.SetOut(TextWriter.Null);
Console.SetError(TextWriter.Null);

// Each fact that is tried first has to pass where nothing is broken: before, which warms it up, and after, which shows that no break left anything behind.
var hints = work.Where(w => w.Hint.Length > 0).SelectMany(w => w.Hint.Split(',').Select(h => (Hint: h, Fact: Named(w.Classes, h)))).DistinctBy(w => w.Hint).ToList();
foreach (var (hint, fact) in hints)
    if (fact is null) Say($"!! no such fact: {hint}");
    else if (Failing(fact) is { } wrong) Say($"!! red with nothing broken: {wrong}");
Say($"-- {hints.Count} facts to try first, warm in {watch.Elapsed.TotalSeconds:0} s");

var times = new Dictionary<MethodInfo, double>();
foreach (var (name, hint, classes) in work)
{
    on.SetValue(null, name);
    var caught = hint.Length == 0 ? null : hint.Split(',').Select(h => Named(classes, h)).OfType<MethodInfo>().Select(Failing).FirstOrDefault(wrong => wrong is not null);
    if (caught is null)
        foreach (var fact in classes.Split(' ').Select(c => tests.GetType(c) ?? throw new InvalidOperationException(c)).SelectMany(FactsOf).OrderBy(f => times.GetValueOrDefault(f, 0.5)))
        {
            var began = watch.Elapsed.TotalSeconds;
            caught = Failing(fact);
            times[fact] = watch.Elapsed.TotalSeconds - began;
            if (caught is not null) break;
        }
    Say(caught is null ? $"{name}: SURVIVED" : $"{name}: caught: {(caught.Length > 200 ? caught[..200] : caught)}");
}
on.SetValue(null, "");
foreach (var (hint, fact) in hints)
    if (fact is not null && Failing(fact) is { } wrong) Say($"!! red after all breaks: {wrong}");
Say($"-- done in {watch.Elapsed.TotalSeconds:0} s");
Environment.Exit(0);
