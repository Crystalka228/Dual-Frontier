using Xunit;

// The bridge tests run whole engine sessions, and the native scheduler and bus exist once in a process.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
