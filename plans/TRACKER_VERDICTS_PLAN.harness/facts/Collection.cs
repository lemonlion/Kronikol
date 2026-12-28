[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
namespace Kronikol.Tests;

[Xunit.CollectionDefinition("DiagramsFetcher")]
public class DiagramsFetcherCollection : Xunit.ICollectionFixture<TrackingComponentRegistryFixture>;
