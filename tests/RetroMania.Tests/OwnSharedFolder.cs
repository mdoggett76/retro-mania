using System.Runtime.CompilerServices;
using Mania.Common.Suite;

namespace RetroMania.Tests;

/// <summary>Gives the tests a shared folder that isn't there, so the themes on the PC running them don't matter.</summary>
internal static class OwnSharedFolder
{
    [ModuleInitializer]
    internal static void Set() =>
        Environment.SetEnvironmentVariable(SharedFolder.Variable, Path.Combine(Path.GetTempPath(), "rm-tests-no-shared-folder"));
}
