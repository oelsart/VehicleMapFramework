using DevTools.Testing;
using RimWorld;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

[LoadIfAnyModsActive("Mehni.PickUpAndHaul", "Memegoddess.PickUpAndHaul")]
[TestCategory("PickUpAndHaul")]
internal class Test_HaulToInventoryCrossMap(VehicleGroup group) : Test_HaulGeneralCrossMap(group)
{
  public override WorkGiverDef WorkGiverDef => DefDatabase<WorkGiverDef>.GetNamed("HaulToInventory", false);

  protected override bool DisablePUAH => false;
}
