using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine.Assertions;
using Vehicles;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_SplitCaravanMapItems : IGenericTest
{
  public MapVehicleGroup Group { get; set; }

  private IGenericTest Test => this;
  private Thing steel;
  private Thing otherSteel;
  private bool previousSetting;

  [SetUp]
  public void SetUp()
  {
    previousSetting = VehicleMapFramework.Settings.includeMapThings;
    VehicleMapFramework.Settings.includeMapThings = true;
    Group = MapVehicleGroup.CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings
    {
      size = new IntVec2(5, 5), passengers = 2, destroyInventory = true
    });
    TestUtils.ForceSpawn(Test.Vehicle);
    steel = ThingMaker.MakeThing(ThingDefOf.Steel);
    steel.stackCount = 10;
    GenSpawn.Spawn(steel, Test.VehicleMap.Center, Test.VehicleMap);
    otherSteel = ThingMaker.MakeThing(ThingDefOf.Steel);
    otherSteel.stackCount = 7;
    GenSpawn.Spawn(otherSteel, Test.VehicleMap.Center + IntVec3.East, Test.VehicleMap);
    GenSpawn.Spawn(Group.pawns[0], Test.VehicleMap.Center, Test.VehicleMap);
    GenSpawn.Spawn(Group.pawns[1], Test.VehicleMap.Center + IntVec3.East, Test.VehicleMap);
  }

  [TearDown]
  public void TearDown()
  {
    VehicleMapFramework.Settings.includeMapThings = previousSetting;
    if (steel is { Destroyed: false, Spawned: true }) steel.Destroy();
    if (otherSteel is { Destroyed: false, Spawned: true }) otherSteel.Destroy();
    Group.Dispose();
  }

  [Test]
  public void SplitTransfersSelectedPawnAndMixedStacks()
  {
    var carriedSteel = ThingMaker.MakeThing(ThingDefOf.Steel);
    carriedSteel.stackCount = 3;
    Assert.IsTrue(Test.Vehicle.inventory.innerContainer.TryAdd(carriedSteel));
    var source = CaravanHelper.MakeVehicleCaravan([Test.Vehicle], Faction.OfPlayer, Test.Map.Tile, true);
    using var sourceScope = new ScopeWorldObject(source);
    var dialog = new Dialog_SplitCaravan(source);
    using var windowScope = new ScopeWindow(dialog);
    dialog.PreOpen();
    dialog.PostOpen();
    var transferables = Transferables(dialog);
    var pawnTransfer = transferables.First(t => t.things.Contains(Group.pawns[0]));
    var steelTransfer = transferables.First(t => t.things.Contains(steel));
    Expect.IsTrue(steelTransfer.things.Contains(carriedSteel), "Inventory and map steel share a row");
    Expect.IsTrue(steelTransfer.things.Contains(otherSteel), "Both map stacks share a row");
    pawnTransfer.AdjustTo(1);
    steelTransfer.AdjustTo(5);

    Assert.IsTrue(TrySplit(dialog));
    var destination = Group.pawns[0].GetCaravan();
    Assert.IsNotNull(destination);
    using var destinationScope = new ScopeWorldObject(destination);
    Expect.IsTrue(destination != source && destination.ContainsPawn(Group.pawns[0]), "Selected pawn joins new caravan");
    Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
      "Unselected pawn remains on vehicle map");
    Expect.AreEqual(5, Group.pawns[0].inventory.innerContainer.TotalStackCountOfDef(ThingDefOf.Steel),
      "Exactly the selected steel joins new caravan");
    Expect.AreEqual(8, steel.stackCount, "Only two map steel were needed");
    Expect.AreEqual(7, otherSteel.stackCount, "Later map stack is unchanged");
  }

  [Test]
  public void SplitRejectsLeavingOnlyColonistOnDepartingVehicle()
  {
    var source = CaravanHelper.MakeVehicleCaravan([Test.Vehicle], Faction.OfPlayer, Test.Map.Tile, true);
    using var sourceScope = new ScopeWorldObject(source);
    var dialog = new Dialog_SplitCaravan(source);
    using var windowScope = new ScopeWindow(dialog);
    dialog.PreOpen();
    dialog.PostOpen();
    var transferables = Transferables(dialog);
    transferables.First(t => t.things.Contains(Test.Vehicle)).AdjustTo(1);
    transferables.First(t => t.things.Contains(Group.pawns[0])).AdjustTo(1);
    transferables.First(t => t.things.Contains(steel)).AdjustTo(1);

    Expect.IsFalse(TrySplit(dialog), "Cannot leave source without a colonist");
    Expect.IsTrue(source.ContainsPawn(Test.Vehicle), "Vehicle remains in source");
    Expect.IsTrue(Group.pawns[0].Spawned && Group.pawns[1].Spawned, "Pawns remain on vehicle map");
    Expect.AreEqual(10, steel.stackCount, "Rejected split does not move items");
    Expect.AreEqual(7, otherSteel.stackCount, "Other stack is unchanged");
  }

  [Test]
  public void DisabledMapInventoryExcludesMapPawnsAndItems()
  {
    VehicleMapFramework.Settings.includeMapThings = false;
    var source = CaravanHelper.MakeVehicleCaravan([Test.Vehicle], Faction.OfPlayer, Test.Map.Tile, true);
    using var sourceScope = new ScopeWorldObject(source);
    var dialog = new Dialog_SplitCaravan(source);
    using var windowScope = new ScopeWindow(dialog);
    dialog.PreOpen();
    dialog.PostOpen();
    var transferables = Transferables(dialog);

    Expect.IsFalse(transferables.Any(t => t.things.Contains(steel)), "Map steel is excluded");
    Expect.IsFalse(transferables.Any(t => t.things.Contains(Group.pawns[0])), "Map pawn is excluded");
    Expect.IsTrue(transferables.Any(t => t.things.Contains(Test.Vehicle)), "Vehicle remains selectable");
  }

  private static List<TransferableOneWay> Transferables(Dialog_SplitCaravan dialog) =>
    AccessTools.FieldRefAccess<Dialog_SplitCaravan, List<TransferableOneWay>>("transferables")(dialog);

  private static bool TrySplit(Dialog_SplitCaravan dialog) =>
    (bool)AccessTools.Method(typeof(Dialog_SplitCaravan), "TrySplitCaravan").Invoke(dialog, null);
}
