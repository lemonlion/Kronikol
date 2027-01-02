namespace Xunit;

/// <summary>What the test world is marked with in the suite, which nothing here reads.</summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class CollectionAttribute(string name) : Attribute { public string Name { get; } = name; }
