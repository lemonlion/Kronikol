using System.Runtime.CompilerServices;
using Kronikol.Reports;

namespace Kronikol.Tests;

/// <summary>
/// This suite is run by <c>dotnet test</c> and as a program, and a fact that captures what a run prints captures
/// <see cref="Console.Out"/>. As a program, a run a fact puts on CI would write past it to the real stdout, and the CI of
/// this repository would act on what it found there. So the suite is a process under <c>vstest.console</c> either way, and
/// a fact about the other kinds of process describes one (<see cref="RunEndProcess"/>).
/// </summary>
internal static class TestProcess
{
#pragma warning disable CA2255 // a module initializer: there is no earlier point in a test program that every way of starting it shares
    [ModuleInitializer]
    internal static void Initialise() => RunEndProcess.Current = RunEndProcess.Current with { InVsTest = true };
#pragma warning restore CA2255
}
