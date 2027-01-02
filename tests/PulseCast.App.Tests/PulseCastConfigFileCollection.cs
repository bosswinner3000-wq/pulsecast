using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Tests that share the config file or other process-wide state, or that are
/// too heavy to run beside the parallel timing tests.
/// </summary>
[CollectionDefinition("PulseCastConfigFile", DisableParallelization = true)]
public class PulseCastConfigFileCollection
{
}
