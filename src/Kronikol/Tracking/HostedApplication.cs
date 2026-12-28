using System.Collections.Concurrent;
using System.Reflection;

namespace Kronikol.Tracking;

/// <summary>
/// The application a host runs, told from the suite that tests it. A handler the application uses is of an assembly its own
/// refers to, directly or through others. One the suite wrote is not: the suite refers to the application, and not the other way
/// round. It says who can use a handler and not who put it there, so it makes a fact of a loss and never hides one.
/// </summary>
internal static class HostedApplication
{
    private static readonly ConcurrentDictionary<(Type Handler, string Application), bool> Known = new();

    /// <param name="application">The name the host gives its application, which is its assembly's unless it was set by hand.</param>
    /// <returns>False where nothing tells, as in a host the suite builds itself: the application is then the suite's own assembly.</returns>
    public static bool Brought(Type handler, string? application) =>
        application is not null && Known.GetOrAdd((handler, application), static k => Refers(k.Application, k.Handler));

    private static bool Refers(string application, Type handler)
    {
        try
        {
            application = new AssemblyName(application).Name ?? application;
            // Those on the way from the application to a handler it uses are loaded, as each had a part in putting it there.
            var loaded = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name is not null)
                .DistinctBy(a => a.GetName().Name, StringComparer.Ordinal).ToDictionary(a => a.GetName().Name!, ReferencesOf, StringComparer.Ordinal);
            if (!loaded.TryGetValue(application, out var own) || own().Any(name => name == "Kronikol" || name.StartsWith("Kronikol.", StringComparison.Ordinal)))
                return false;

            var sought = handler.Assembly.GetName().Name;
            var seen = new HashSet<string>(StringComparer.Ordinal) { application };
            var pending = new Queue<string>(seen);
            while (pending.TryDequeue(out var name))
            {
                if (name == sought)
                    return true;
                if (loaded.TryGetValue(name, out var references))
                    foreach (var reference in references().Where(seen.Add))
                        pending.Enqueue(reference);
            }
        }
        catch (Exception)
        {
            // A diagnostic: where it cannot be told, it is not.
        }
        return false;
    }

    private static Func<IEnumerable<string>> ReferencesOf(Assembly assembly) => () => assembly.GetReferencedAssemblies().Select(r => r.Name).OfType<string>();
}
