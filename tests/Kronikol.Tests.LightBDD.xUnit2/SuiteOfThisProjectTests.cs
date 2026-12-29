using Kronikol.Reports;
using Xunit;

namespace Kronikol.Tests.LightBDD.xUnit2;

/// <summary>
/// This project is started by VSTest and references other projects, so its output folder holds several <c>.deps.json</c> files and its entry
/// assembly is VSTest's: until #194 its runs had no suite. Whatever is changed in how a suite is found has to find this one's.
/// </summary>
public class SuiteOfThisProjectTests
{
    [Fact]
    public void This_project_is_its_own_suite() => Assert.Equal("Kronikol.Tests.LightBDD.xUnit2", RunSuite.Current);
}
