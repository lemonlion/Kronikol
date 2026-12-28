// S52: a static helper whose expression tree reads the class's field through a parameter: names.Should().Contain(n => n == probe._name); (#211: a static method has no this, and the weave read the field off its first parameter, an int; the label still reads _name through the closure's probe)
// Builds: Debug, Release, ReleaseDebugPlus
// AssertionPasses: ✓ Names should contain [ n => n == 'order' ]
// AssertionFails: ✗ Names should contain [ n => n == 'order' ]
#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using FluentAssertions;
using Kronikol.Tracking;

[assembly: TrackAssertions]

public class Probe
{
    private readonly string _name = "order";

    public void AssertionPasses() => Run(1, this, new[] { "order", "other" });

    public void AssertionFails() => Run(1, this, new[] { "other" });

    // Not optimised by the JIT, which is no part of the shape: the weave reads and writes the same IL either way. FluentAssertions
    // reads "names" off the source line of this frame, and an optimised frame maps to a line only roughly. This one begins with the
    // closure's code, which has no line, so on two CI runs of a hundred the message said "collection" (2026-12-07 and 28).
    [MethodImpl(MethodImplOptions.NoOptimization)]
    private static void Run(int attempt, Probe probe, string[] names)
    {
        names.Should().Contain(n => n == probe._name);
    }
}
