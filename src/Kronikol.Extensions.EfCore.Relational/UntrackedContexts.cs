using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Kronikol.Tracking;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Kronikol.Extensions.EfCore.Relational;

/// <summary>
/// Counts the commands EF Core runs that no <see cref="SqlTrackingInterceptor"/> saw (#198), from the events EF Core raises when
/// a command ends, which come whether or not an interceptor is on the context. It starts with the first interceptor, or where a
/// suite registers one, so a suite that tracks no context pays nothing.
/// </summary>
internal sealed class UntrackedContexts : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
{
    // A command ends with one of these, after its interceptors were asked about it.
    private static readonly HashSet<string> Ends =
        [RelationalEventId.CommandExecuted.Name!, RelationalEventId.CommandError.Name!, RelationalEventId.CommandCanceled.Name!];

    private static readonly ConditionalWeakTable<DbCommand, object> Seen = new();
    private static int _started;

    internal static void Watch()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
            DiagnosticListener.AllListeners.Subscribe(new UntrackedContexts());
    }

    private static readonly ConcurrentDictionary<Type, bool> Takes = new();

    /// <summary>
    /// Whether a constructor of <paramref name="context"/> takes the options made for it, by their own type or as any context's. Not
    /// one that only a context derived from it can call, which EF Core asks for: nobody builds this one by it.
    /// </summary>
    internal static bool TakesItsOwnOptions(Type context) => Takes.GetOrAdd(context, static type =>
    {
        var own = typeof(DbContextOptions<>).MakeGenericType(type);
        return type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Any(c => (c.IsPublic || c.IsAssembly || c.IsFamilyOrAssembly) && c.GetParameters().Any(p => p.ParameterType.IsAssignableFrom(own)));
    });

    /// <summary>An interceptor has the command, wherever it was added: to the context's options, to EF Core's own services, or inside another.</summary>
    internal static void Saw(DbCommand command) => Seen.AddOrUpdate(command, Seen);

    public void OnNext(DiagnosticListener listener)
    {
        // Asked about the beginning too, though only the ends are read: EF Core stops raising a context's command events for a
        // second after a command whose beginning nobody wants to hear of.
        if (listener.Name == DbLoggerCategory.Name)
            listener.Subscribe(this, name => Ends.Contains(name) || name == RelationalEventId.CommandExecuting.Name);
    }

    public void OnNext(KeyValuePair<string, object?> happened)
    {
        try
        {
            // One the interceptor did not see is still not one that runs without it, where an interceptor of the suite's own stood in
            // front and failed or answered it; and one on a connection Kronikol wraps is that connection's to record.
            if (Ends.Contains(happened.Key) && happened.Value is CommandEventData { Context: { } context, Command: { Connection: not ITrackingComponent } command } && !Seen.TryGetValue(command, out _)
                && context.GetService<IDbContextOptions>() is var options && options.FindExtension<CoreOptionsExtension>()?.Interceptors?.Any(i => i is SqlTrackingInterceptor) != true)
                UntrackedCalls.Note(context.GetType(), (options as DbContextOptions)?.ContextType ?? context.GetType());
        }
        catch (Exception)
        {
            // A diagnostic must not fail the command it counts.
        }
    }

    public void OnCompleted() { }

    public void OnError(Exception error) { }
}
