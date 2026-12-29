namespace Kronikol.ComponentDiagram;

/// <summary>
/// Represents a dependency relationship between a calling service and a target service,
/// with aggregated call statistics and protocol information.
/// </summary>
public record ComponentRelationship(
    string Caller,
    string Service,
    string Protocol,
    HashSet<string> Methods,
    int CallCount,
    int TestCount,
    string? DependencyCategory = null)
{
    /// <summary>
    /// The suite whose tests made the calls, in a merge of several test projects' reports (#153): the merged data file writes it as the row's
    /// <c>suite</c>, as it does a feature's. Null in a report of one suite, on what a report that names none counted, and on the whole of several.
    /// </summary>
    internal string? Suite { get; init; }

    /// <summary>
    /// The relationships with those of one caller, service, protocol and suite as one: their calls and their tests added, as no test ran in two of the
    /// reports they are from, and their methods together. Each stands where its first one stood.
    /// </summary>
    internal static ComponentRelationship[] Summed(IEnumerable<ComponentRelationship> relationships)
    {
        var byKey = new Dictionary<(string, string, string, string?), ComponentRelationship>();
        foreach (var rel in relationships)
        {
            var key = (rel.Caller, rel.Service, rel.Protocol, rel.Suite);
            byKey[key] = byKey.TryGetValue(key, out var existing)
                ? existing with
                {
                    Methods = [.. existing.Methods, .. rel.Methods],
                    CallCount = existing.CallCount + rel.CallCount,
                    TestCount = existing.TestCount + rel.TestCount,
                    DependencyCategory = existing.DependencyCategory ?? rel.DependencyCategory
                }
                : rel with { Methods = [.. rel.Methods] };
        }
        return [.. byKey.Values];
    }
}
