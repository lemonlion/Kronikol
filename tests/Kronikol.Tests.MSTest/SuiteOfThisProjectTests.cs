using Kronikol.Reports;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Kronikol.Tests.MSTest;

/// <summary>
/// This project is started by VSTest and references other projects, so its output folder holds several <c>.deps.json</c> files and its entry
/// assembly is VSTest's: until #194 its runs had no suite. Whatever is changed in how a suite is found has to find this one's.
/// </summary>
[TestClass]
public class SuiteOfThisProjectTests
{
    [TestMethod]
    public void This_project_is_its_own_suite() => Assert.AreEqual("Kronikol.Tests.MSTest", RunSuite.Current);
}
