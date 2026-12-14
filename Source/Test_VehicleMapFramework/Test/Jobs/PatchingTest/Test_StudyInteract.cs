using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using VehicleMapFramework.VMF_HarmonyPatches;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

internal sealed class Test_StudyInteract(VehicleGroup group) : WorkGiverTestBase(group)
{
  public override WorkGiverDef WorkGiverDef => DefDatabase<WorkGiverDef>.GetNamed("StudyInteract");

  public override Type BeforePatchingType => typeof(BeforePatching);

  public override Type AfterPatchingType => typeof(AfterPatching);

  private const string OpenActivatedDialog = "OpenActivatedDialog";

  private static void SpawnMonolithForTest(Pawn pawn)
  {
    var component = Current.Game.GetComponent<GameComponent_Anomaly>();
    var cell = FromRUCorner(pawn.Map, 3);
    if (component.MonolithSpawned && component.monolith.Map == pawn.Map)
      component.monolith.DeSpawn();
    component.SpawnNewMonolith(cell, pawn.Map);
    ActivateMonolithForTest(pawn);
  }

  private static void ActivateMonolithForTest(Pawn pawn)
  {
    var component = Current.Game.GetComponent<GameComponent_Anomaly>();
    component.lastLevelActivationLetterSent = 6;
    pawn.pather.TryRecoverFromUnwalkablePosition();
    component.monolith.Activate(pawn);
  }

  [LoadIfAnomalyActive]
  private new class BeforePatching(Test_StudyInteract parent) : WorkGiverTestBase.BeforePatching(parent)
  {
    public override void SetUp()
    {
      VMF_Harmony.Instance.Patch(
        AccessTools.Method(typeof(Building_VoidMonolith), OpenActivatedDialog),
        ((Delegate)PatchSuppressDialog).Method);
      SpawnMonolithForTest(Pawn);
    }
  }

  [LoadIfAnomalyActive]
  private new class AfterPatching(Test_StudyInteract parent) : WorkGiverTestBase.AfterPatching(parent)
  {
    [SetUp]
    public void SetUp()
    {
      ActivateMonolithForTest(Pawn);
    }

    public override void TearDown()
    {
      Thing.allowDestroyNonDestroyable = true;
      Current.Game.GetComponent<GameComponent_Anomaly>().monolith.Destroy();
      Thing.allowDestroyNonDestroyable = false;
      VMF_Harmony.Instance.Unpatch(
        AccessTools.Method(typeof(Building_VoidMonolith), OpenActivatedDialog),
        ((Delegate)PatchSuppressDialog).Method);
    }
  }

  public static bool PatchSuppressDialog() => false;
}