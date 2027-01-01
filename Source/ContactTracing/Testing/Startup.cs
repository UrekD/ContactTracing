using HarmonyLib;
using Verse;

namespace ContactTracing.Testing;

// The tests have a DLL of their own. Without their arguments on the command line nothing is patched.
[StaticConstructorOnStartup]
internal static class Startup
{
    static Startup()
    {
        // The mod's own patches come first, as when both were one DLL.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Rules).TypeHandle);
        new Harmony("urekd.contacttracing.tests").PatchAllUncategorized(typeof(Startup).Assembly);
    }
}
