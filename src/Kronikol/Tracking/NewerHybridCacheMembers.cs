using System.Reflection;
using System.Reflection.Emit;
using Microsoft.Extensions.Caching.Hybrid;

namespace Kronikol.Tracking;

/// <summary>
/// The members of the running <see cref="HybridCache"/> that the one Kronikol is built with does not have, passed on to the
/// application's cache by a subclass of <see cref="CarryingHybridCache"/> made at run time.
/// </summary>
/// <remarks>
/// A subclass that leaves one of them out gets the base class's own route for it, which is not the default cache's. From 11.0 that
/// route, for a factory given the entry's context, writes the value itself once the fetch has ended: the value is not kept when
/// the first caller leaves, and the factory runs again. Kronikol is built with the 10.0 abstractions, as a reference to newer
/// ones would move every suite's, and would know no more of the next.
/// </remarks>
internal static class NewerHybridCacheMembers
{
    /// <summary>The name of the assembly the subclass is made in; the core's internals are visible to it.</summary>
    private const string Made = "Kronikol.HybridCacheMembers";

    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly;

    /// <summary>
    /// The members a subclass can override and <see cref="CarryingHybridCache"/> does not. One that takes its key as a span is
    /// left out: the base class makes it a string and calls the overload that takes that.
    /// </summary>
    public static MethodInfo[] Find()
    {
        var overridden = typeof(CarryingHybridCache).GetMethods(Declared).Where(m => m.IsVirtual).Select(m => m.GetBaseDefinition()).ToHashSet();
        return typeof(HybridCache).GetMethods(Declared)
            .Where(m => m is { IsVirtual: true, IsFinal: false } && !overridden.Contains(m) && m.GetParameters().FirstOrDefault()?.ParameterType != typeof(ReadOnlySpan<char>))
            .ToArray();
    }

    /// <summary>
    /// Makes the subclass. It throws when a member cannot be expressed here, by the reflection emitter or by the runtime as it
    /// loads the type.
    /// </summary>
    public static Type PassOn(MethodInfo[] members)
    {
        var type = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(Made), AssemblyBuilderAccess.Run)
            .DefineDynamicModule(Made)
            .DefineType("NewerCarryingHybridCache", TypeAttributes.NotPublic | TypeAttributes.Sealed, typeof(CarryingHybridCache));

        var constructor = typeof(CarryingHybridCache).GetConstructors().Single();
        var parameters = constructor.GetParameters().Select(p => p.ParameterType).ToArray();
        var il = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, parameters).GetILGenerator();
        for (var i = 0; i <= parameters.Length; i++)
            il.Emit(OpCodes.Ldarg, (short)i);
        il.Emit(OpCodes.Call, constructor);
        il.Emit(OpCodes.Ret);

        foreach (var member in members)
            PassOn(type, member);
        return type.CreateType();
    }

    /// <summary>
    /// Writes the override of one member, the way <see cref="CarryingHybridCache"/> writes its own by hand:
    /// <code>
    /// var flow = Flow();
    /// try { return Inner.Member(Key(key, flow), state, InTheCallersFlow(factory, flow), options, tags, cancellationToken); }
    /// finally { flow.Leave(); }
    /// </code>
    /// and <c>return Inner.Member(...)</c> alone where no argument is a factory.
    /// </summary>
    private static void PassOn(TypeBuilder type, MethodInfo member)
    {
        var over = type.DefineMethod(member.Name, MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig);
        Type[] typeArguments = member.IsGenericMethodDefinition ? over.DefineGenericParameters([.. member.GetGenericArguments().Select(a => a.Name)]) : [];
        var parameters = member.GetParameters().Select(p => Own(p.ParameterType)).ToArray();
        var returned = Own(member.ReturnType);
        over.SetParameters(parameters);
        over.SetReturnType(returned);

        var il = over.GetILGenerator();
        LocalBuilder flow = null!, result = null!;
        var carries = parameters.Any(IsAFactory);
        if (carries)
        {
            flow = il.DeclareLocal(typeof(CallersFlow));
            result = il.DeclareLocal(returned);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, typeof(CarryingHybridCache).GetMethod(nameof(CarryingHybridCache.Flow))!);
            il.Emit(OpCodes.Stloc, flow);
            il.BeginExceptionBlock();
        }

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(CarryingHybridCache).GetProperty(nameof(CarryingHybridCache.Inner))!.GetMethod!);
        for (var i = 0; i < parameters.Length; i++)
        {
            var isTheKey = carries && i == 0 && parameters[i] == typeof(string);
            if (isTheKey)
                il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg, (short)(i + 1));
            if (!isTheKey && !IsAFactory(parameters[i]))
                continue;
            il.Emit(OpCodes.Ldloc, flow);
            il.Emit(OpCodes.Call, isTheKey ? typeof(CarryingHybridCache).GetMethod(nameof(CarryingHybridCache.Key))! : InTheCallersFlow(parameters[i]));
        }

        il.Emit(OpCodes.Callvirt, typeArguments.Length == 0 ? member : member.MakeGenericMethod(typeArguments));

        if (carries)
        {
            il.Emit(OpCodes.Stloc, result);
            il.BeginFinallyBlock();
            il.Emit(OpCodes.Ldloc, flow);
            il.Emit(OpCodes.Call, typeof(CallersFlow).GetMethod(nameof(CallersFlow.Leave))!);
            il.EndExceptionBlock();
            il.Emit(OpCodes.Ldloc, result);
        }

        il.Emit(OpCodes.Ret);
        type.DefineMethodOverride(over, member);

        // The type as the override names it, whose type parameters are its own.
        Type Own(Type t) => t.IsGenericMethodParameter ? typeArguments[t.GenericParameterPosition]
            : t.IsGenericType ? t.GetGenericTypeDefinition().MakeGenericType([.. t.GetGenericArguments().Select(Own)])
            : t;
    }

    private static bool IsAFactory(Type parameter) => parameter.IsGenericType && parameter.Name.StartsWith("Func`", StringComparison.Ordinal);

    // There is one for each number of arguments a factory has been given so far; Single throws for any other.
    private static MethodInfo InTheCallersFlow(Type factory)
    {
        var arguments = factory.GetGenericArguments();
        return typeof(CarryingHybridCache).GetMethods(BindingFlags.Static | BindingFlags.Public)
            .Single(m => m.Name == nameof(CarryingHybridCache.InTheCallersFlow) && m.GetGenericArguments().Length == arguments.Length)
            .MakeGenericMethod(arguments);
    }
}
