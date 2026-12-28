global using Xunit;

// The facts turn on RequestResponseLogger.CaptureBackground and set Track.TestIdResolver, which are the whole process's, and
// count what a cache does while nothing else runs. One class at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
