using HarmonyLib;
using Verse;

namespace VehicleMapFramework.VMF_HarmonyPatches;

[StaticConstructorOnStartupPriority(Priority.Low)]
internal static class Patches_ColonyGroups
{
  static Patches_ColonyGroups()
  {
    if (ColonyGroups)
    {
      VMF_Harmony.PatchCategory(PatchCategories.ColonyGroups);
    }
  }
}

[HarmonyPatchCategory(PatchCategories.ColonyGroups)]
[HarmonyPatch("TacticalGroups.TacticalColonistBar", "RebuildEntries")]
[PatchLevel(Level.Sensitive)]
public static class Patch_TacticalColonistBar_RebuildEntries
{
  public static List<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
  {
    return PatchHelper.CreateCodeMatcherFast(instructions)
      .MatchStartForward(CodeMatch.Calls(AccessTools.PropertyGetter(typeof(Find), nameof(Find.Maps))))
      .Repeat(matcher =>
      {
        matcher.InsertAfterAndAdvance(
          ((Delegate)Patch_ColonistBar_CheckRecacheEntries.ExcludeVehicleMaps).Method.CallInstruction);
      })
      .Instructions();
  }
}
