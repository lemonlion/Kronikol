using Kronikol.NUnit4; using NUnit.Framework; public class Tests : DiagrammedComponentTest { [Test] public Task Asked_of_the_service_itself() => Service.Ask("NUnit", CurrentTestInfo.Fetcher); }
