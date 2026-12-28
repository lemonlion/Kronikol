using Microsoft.VisualStudio.TestTools.UnitTesting;
[assembly: DoNotParallelize]
[TestClass] public class T { [AssemblyCleanup] public static void End() => RunEnd.Say("ms"); [TestMethod] public void Ok() { } [TestMethod] public void Maybe() => Assert.IsFalse(RunEnd.Fail); }
