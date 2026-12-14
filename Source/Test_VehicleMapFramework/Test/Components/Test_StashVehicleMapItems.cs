using System.Collections;
using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine.Assertions;
using VehicleMapFramework.VMF_HarmonyPatches;
using Vehicles;
using Vehicles.Tests;
using Vehicles.World;
using Verse;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_StashVehicleMapItems : IGenericTest
{
  public MapVehicleGroup Group { get; set; }

  private IGenericTest Test => this;
  private Thing steel;

  [SetUp]
  public void SetUp()
  {
    Group = MapVehicleGroup.CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings
    {
      size = new IntVec2(5, 5), passengers = 2, destroyInventory = true
    });
    TestUtils.ForceSpawn(Test.Vehicle);
    steel = ThingMaker.MakeThing(ThingDefOf.Steel);
    steel.stackCount = 10;
    GenSpawn.Spawn(steel, Test.VehicleMap.Center, Test.VehicleMap);
  }

  [Test]
  public void MapItemsJoinMatchingTransferableWhenEnabled()
  {
    var caravan = (VehicleCaravan)WorldObjectMaker.MakeWorldObject(WorldObjectDefOfVehicles.VehicleCaravan);
    caravan.SetFaction(Faction.OfPlayer);
    caravan.VehiclesListForReading.Add(Test.Vehicle);
    var inventorySteel = ThingMaker.MakeThing(ThingDefOf.Steel);
    var transferable = new TransferableOneWay();
    transferable.things.Add(inventorySteel);
    List<TransferableOneWay> transferables = [transferable];
    var previousSetting = VehicleMapFramework.Settings.includeMapThings;
    try
    {
      VehicleMapFramework.Settings.includeMapThings = false;
      Patch_Dialog_StashVehicle_AddItemsToTransferables.Postfix(caravan, transferables);
      Expect.AreEqual(1, transferable.things.Count, "Disabled setting excludes map items");

      VehicleMapFramework.Settings.includeMapThings = true;
      Patch_Dialog_StashVehicle_AddItemsToTransferables.Postfix(caravan, transferables);
      Expect.AreEqual(1, transferables.Count, "Matching items share a transferable");
      Expect.IsTrue(transferable.things.Contains(steel), "Vehicle map steel is selectable");
    }
    finally
    {
      VehicleMapFramework.Settings.includeMapThings = previousSetting;
      inventorySteel.Destroy();
    }
  }

  [Test]
  public void MapPawnIsSelectableInBothDialogs()
  {
    GenSpawn.Spawn(Test.Pawn, Test.VehicleMap.Center, Test.VehicleMap);
    var caravan = (VehicleCaravan)WorldObjectMaker.MakeWorldObject(WorldObjectDefOfVehicles.VehicleCaravan);
    caravan.SetFaction(Faction.OfPlayer);
    caravan.VehiclesListForReading.Add(Test.Vehicle);
    List<TransferableOneWay> splitTransferables = [];
    List<TransferableOneWay> stashTransferables = [];
    var previousSetting = VehicleMapFramework.Settings.includeMapThings;
    try
    {
      VehicleMapFramework.Settings.includeMapThings = true;
      Patch_Dialog_SplitCaravan_AddPawnsToTransferables.Postfix(caravan, splitTransferables);
      Patch_Dialog_StashVehicle_AddItemsToTransferables.Postfix(caravan, stashTransferables);

      Expect.IsTrue(splitTransferables.Any(t => t.things.Contains(Test.Pawn)), "Split lists map pawn");
      Expect.IsTrue(stashTransferables.Any(t => t.things.Contains(Test.Pawn)), "Stash lists map pawn");
      var sourceHasColonist = false;
      Patch_Dialog_SplitCaravan_AnyNonDownedColonistLeftInSourceCaravan.Prefix(
        [Test.Vehicle], splitTransferables, ref sourceHasColonist);
      Expect.IsTrue(!sourceHasColonist, "Pawn aboard a departing vehicle does not remain in source");
    }
    finally
    {
      VehicleMapFramework.Settings.includeMapThings = previousSetting;
    }
  }

  [Test]
  public void MapCorpseIsSelectableAndTransferable()
  {
    GenSpawn.Spawn(Test.Pawn, Test.VehicleMap.Center, Test.VehicleMap);
    Test.Pawn.Kill(null);
    var corpse = Test.Pawn.Corpse;
    var caravan = (VehicleCaravan)WorldObjectMaker.MakeWorldObject(WorldObjectDefOfVehicles.VehicleCaravan);
    caravan.SetFaction(Faction.OfPlayer);
    caravan.VehiclesListForReading.Add(Test.Vehicle);
    List<TransferableOneWay> transferables = [];
    var previousSetting = VehicleMapFramework.Settings.includeMapThings;
    try
    {
      VehicleMapFramework.Settings.includeMapThings = true;
      Patch_Dialog_StashVehicle_AddItemsToTransferables.Postfix(caravan, transferables);
      Expect.IsTrue(transferables.Any(t => t.things.Contains(corpse)), "Stash lists map corpse");
      List<Thing> inventory = [];
      Patch_CaravanInventoryUtility_AllInventoryItems.Postfix(caravan, inventory);
      Expect.IsTrue(inventory.Contains(corpse), "Split lists map corpse");

      CaravanInventoryUtility.MoveInventoryToSomeoneElse(Test.Vehicle, corpse, [Group.pawns[1]], null, 1);
      Expect.IsTrue(Group.pawns[1].inventory.innerContainer.Contains(corpse), "Corpse moved to caravan member");
    }
    finally
    {
      VehicleMapFramework.Settings.includeMapThings = previousSetting;
      if (corpse is { Destroyed: false }) corpse.Destroy();
    }
  }

  [Test]
  public void StashMovesOnlySelectedMapPawnAndItems()
  {
    GenSpawn.Spawn(Group.pawns[0], Test.VehicleMap.Center, Test.VehicleMap);
    GenSpawn.Spawn(Group.pawns[1], Test.VehicleMap.Center + IntVec3.East, Test.VehicleMap);
    var vehicleCaravan = CaravanHelper.MakeVehicleCaravan([Test.Vehicle], Faction.OfPlayer, Test.Map.Tile, true);
    using var vehicleScope = new ScopeWorldObject(vehicleCaravan);
    List<TransferableOneWay> transferables = [];
    var previousSetting = VehicleMapFramework.Settings.includeMapThings;
    try
    {
      VehicleMapFramework.Settings.includeMapThings = true;
      var dialog = new Dialog_StashVehicle(vehicleCaravan);
      using var windowScope = new ScopeWindow(dialog);
      dialog.PreOpen();
      dialog.PostOpen();
      transferables = AccessTools.FieldRefAccess<Dialog_StashVehicle, List<TransferableOneWay>>("transferables")(dialog);
      Expect.IsTrue(Group.pawns[0].HostFaction is null, "Free colonist has no host faction");
      var widget = AccessTools.FieldRefAccess<Dialog_StashVehicle, TransferableOneWayWidget>("itemsTransfer")(dialog);
      AccessTools.Method(typeof(TransferableOneWayWidget), "CacheTransferables").Invoke(widget, null);
      var sections = (IList)AccessTools.Field(typeof(TransferableOneWayWidget), "sections").GetValue(widget);
      var visible = sections.Cast<object>().SelectMany(section =>
        (List<TransferableOneWay>)AccessTools.Field(section.GetType(), "cachedTransferables").GetValue(section));
      Expect.IsTrue(visible.Any(t => t.things.Contains(Group.pawns[0])), "Free colonist appears in stash widget");
      transferables.First(t => t.things.Contains(Group.pawns[0])).AdjustTo(1);
      transferables.First(t => t.things.Contains(steel)).AdjustTo(4);
      var succeeded = (bool)AccessTools.Method(typeof(Dialog_StashVehicle), "TransferPawns").Invoke(dialog, null);
      Assert.IsTrue(succeeded);
      var stash = Test.Vehicle.ParentHolder as StashedVehicle;
      var caravan = Group.pawns[0].GetCaravan();
      Assert.IsNotNull(stash);
      Assert.IsNotNull(caravan);
      using var stashScope = new ScopeWorldObject(stash);
      using var caravanScope = new ScopeWorldObject(caravan);
      Expect.IsTrue(caravan.PawnsListForReading.Contains(Group.pawns[0]), "Selected pawn joins caravan");
      Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
        "Unselected pawn remains on vehicle map");
      Expect.AreEqual(4, Group.pawns[0].inventory.innerContainer.TotalStackCountOfDef(ThingDefOf.Steel),
        "Selected steel joins caravan");
      Expect.AreEqual(6, steel.stackCount, "Unselected steel remains on vehicle map");
    }
    finally
    {
      VehicleMapFramework.Settings.includeMapThings = previousSetting;
    }
  }

  [Test]
  public void StashTransfersInventoryBeforeMapStackAndLeavesUnselectedPawn()
  {
    StashMixedItems(5, 8);
  }

  [Test]
  public void StashLeavesMapStackWhenInventoryCoversSelection()
  {
    StashMixedItems(2, 10);
  }

  private void StashMixedItems(int count, int remainingMapSteel)
  {
    GenSpawn.Spawn(Group.pawns[1], Test.VehicleMap.Center, Test.VehicleMap);
    var carriedSteel = ThingMaker.MakeThing(ThingDefOf.Steel);
    carriedSteel.stackCount = 3;
    Assert.IsTrue(Test.Vehicle.inventory.innerContainer.TryAdd(carriedSteel));
    var vehicleCaravan = CaravanHelper.MakeVehicleCaravan(
      [Test.Vehicle, Group.pawns[0]], Faction.OfPlayer, Test.Map.Tile, true);
    using var vehicleScope = new ScopeWorldObject(vehicleCaravan);
    var previousSetting = VehicleMapFramework.Settings.includeMapThings;
    try
    {
      VehicleMapFramework.Settings.includeMapThings = true;
      var dialog = new Dialog_StashVehicle(vehicleCaravan);
      using var windowScope = new ScopeWindow(dialog);
      dialog.PreOpen();
      dialog.PostOpen();
      var transferables = AccessTools.FieldRefAccess<Dialog_StashVehicle, List<TransferableOneWay>>("transferables")(dialog);
      var steelTransfer = transferables.First(t => t.things.Contains(steel));
      Expect.IsTrue(steelTransfer.things.Contains(carriedSteel), "Inventory and map steel share a row");
      steelTransfer.AdjustTo(count);
      Assert.IsTrue((bool)AccessTools.Method(typeof(Dialog_StashVehicle), "TransferPawns").Invoke(dialog, null));
      var stash = Test.Vehicle.ParentHolder as StashedVehicle;
      var caravan = Group.pawns[0].GetCaravan();
      Assert.IsNotNull(stash);
      Assert.IsNotNull(caravan);
      using var stashScope = new ScopeWorldObject(stash);
      using var caravanScope = new ScopeWorldObject(caravan);

      Expect.AreEqual(count, Group.pawns[0].inventory.innerContainer.TotalStackCountOfDef(ThingDefOf.Steel),
        "Selected steel moves to caravan");
      Expect.AreEqual(remainingMapSteel, steel.stackCount, "Only the required map steel is removed");
      Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
        "Unselected map pawn remains on vehicle");
    }
    finally
    {
      VehicleMapFramework.Settings.includeMapThings = previousSetting;
    }
  }

  [Test]
  public void HostileMapPawnIsNotListed()
  {
    GenSpawn.Spawn(Group.pawns[0], Test.VehicleMap.Center, Test.VehicleMap);
    GenSpawn.Spawn(Group.pawns[1], Test.VehicleMap.Center + IntVec3.East, Test.VehicleMap);
    Group.pawns[1].SetFaction(Faction.OfPirates);
    var caravan = (VehicleCaravan)WorldObjectMaker.MakeWorldObject(WorldObjectDefOfVehicles.VehicleCaravan);
    caravan.SetFaction(Faction.OfPlayer);
    caravan.VehiclesListForReading.Add(Test.Vehicle);
    List<TransferableOneWay> transferables = [];
    var previousSetting = VehicleMapFramework.Settings.includeMapThings;
    try
    {
      VehicleMapFramework.Settings.includeMapThings = true;
      Patch_Dialog_StashVehicle_AddItemsToTransferables.Postfix(caravan, transferables);
      Expect.IsTrue(transferables.Any(t => t.things.Contains(Group.pawns[0])), "Friendly pawn is listed");
      Expect.IsFalse(transferables.Any(t => t.things.Contains(Group.pawns[1])), "Hostile pawn is excluded");
    }
    finally
    {
      VehicleMapFramework.Settings.includeMapThings = previousSetting;
      Group.pawns[1].SetFaction(Faction.OfPlayer);
    }
  }

  [TearDown]
  public void TearDown()
  {
    if (steel is { Destroyed: false, Spawned: true })
      steel.Destroy();
    Group.Dispose();
  }

  [Test]
  public void TransferPartialStack()
  {
    CaravanInventoryUtility.MoveInventoryToSomeoneElse(Test.Vehicle, steel, [Test.Pawn], null, 4);

    Expect.AreEqual(6, steel.stackCount, "Steel remaining on vehicle map");
    Expect.IsTrue(steel.Spawned, "Remaining steel stays on vehicle map");
    Expect.AreEqual(4, Test.Pawn.inventory.innerContainer.TotalStackCountOfDef(ThingDefOf.Steel),
      "Steel transferred to caravan member");
  }

  [Test]
  public void TransferWholeStack()
  {
    CaravanInventoryUtility.MoveInventoryToSomeoneElse(Test.Vehicle, steel, [Test.Pawn], null, 10);

    Expect.IsTrue(!steel.Spawned, "Steel removed from vehicle map");
    Expect.AreEqual(10, Test.Pawn.inventory.innerContainer.TotalStackCountOfDef(ThingDefOf.Steel),
      "Steel transferred to caravan member");
  }
}
