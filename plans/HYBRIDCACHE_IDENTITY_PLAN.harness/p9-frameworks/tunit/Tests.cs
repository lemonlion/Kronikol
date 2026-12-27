using Kronikol.TUnit; using TUnit.Core; public class Tests : DiagrammedComponentTest { [Test] public Task Asked_of_the_service_itself() => Service.Ask("TUnit", CurrentTestInfo.Fetcher); }
