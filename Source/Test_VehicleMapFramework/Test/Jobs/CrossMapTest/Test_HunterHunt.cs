using RimWorld;
using UnityEngine.Assertions;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

internal class Test_HunterHunt(VehicleGroup group) : CrossMapWorkGiverTestBase(group)
{
  private Thing animal;

  public override WorkGiverDef WorkGiverDef => DefDatabase<WorkGiverDef>.GetNamed("HunterHunt");

  public override void SetUp()
  {
    base.SetUp();
    if (Pawn.equipment.Primary is not null)
    {
      Pawn.equipment.DestroyEquipment(Pawn.equipment.Primary);
    }
    var gun = DefDatabase<ThingDef>.GetNamed("Gun_SniperRifle");
    Assert.IsNotNull(gun);
    var newEq = (ThingWithComps)ThingMaker.MakeThing(stuff: GenStuff.RandomStuffFor(gun), def: gun);
    Pawn.equipment.AddEquipment(newEq);
    var muffalo = PawnGenerator.GeneratePawn(PawnKindDefOf.Muffalo);
    var map = GroundMap;
    animal = GenSpawn.Spawn(muffalo, FromRUCorner(map, 5), map);
    Assert.IsTrue(animal.Spawned);
    map.designationManager.AddDesignation(new Designation(animal, DesignationDefOf.Hunt));
    Assert.IsTrue(map.designationManager.DesignationOn(animal)?.def == DesignationDefOf.Hunt);
  }

  public override void TearDown()
  {
    Pawn.equipment.DestroyEquipment(Pawn.equipment.Primary);
    animal.Destroy();
    animal = null;
    base.TearDown();
  }
}