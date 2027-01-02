using Xunit;

namespace PulseCast.App.Tests;

/// <summary>
/// Tests that share the config file or build a <c>MainForm</c>. Building several
/// forms at once slows each one enough to hit its timeout, so every class that
/// creates a <c>MainForm</c> belongs here.
/// </summary>
[CollectionDefinition("PulseCastConfigFile", DisableParallelization = true)]
public class PulseCastConfigFileCollection
{
}
