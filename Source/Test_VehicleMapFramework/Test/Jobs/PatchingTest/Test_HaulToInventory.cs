using DevTools.Testing;
using RimWorld;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

internal class Test_HaulToInventory(VehicleGroup group) : Test_HaulGeneral(group)
{
  public override WorkGiverDef WorkGiverDef => DefDatabase<WorkGiverDef>.GetNamed("HaulToInventory", false);

  public override Type BeforePatchingType => typeof(BeforePatching);

  public override Type AfterPatchingType => typeof(AfterPatching);

  protected override bool DisablePUAH => false;

  [LoadIfAnyModsActive("Mehni.PickUpAndHaul", "Memegoddess.PickUpAndHaul")]
  [TestCategory("PickUpAndHaul")]
  private new class BeforePatching(Test_HaulToInventory parent) : Test_HaulGeneral.BeforePatching(parent);
  
  [LoadIfAnyModsActive("Mehni.PickUpAndHaul", "Memegoddess.PickUpAndHaul")]
  [TestCategory("PickUpAndHaul")]
  private new class AfterPatching(Test_HaulToInventory parent) : Test_HaulGeneral.AfterPatching(parent);
}
