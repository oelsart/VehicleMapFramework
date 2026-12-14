using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine.Assertions;
using Vehicles;
using Vehicles.Tests;
using Vehicles.World;
using Verse;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_CaravanRecoveryAndMerge : IGenericTest
{
  public MapVehicleGroup Group { get; set; }

  private IGenericTest Test => this;
  private PlanetTile tile;
  private Thing steel;
  private bool previousSetting;

  [SetUp]
  public void SetUp()
  {
    previousSetting = VehicleMapFramework.Settings.includeMapThings;
    VehicleMapFramework.Settings.includeMapThings = true;
    Group = MapVehicleGroup.CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings
    {
      vehicleDef = Crawler, passengers = 3, destroyInventory = true
    });
    TestUtils.ForceSpawn(Test.Vehicle);
    tile = Test.Map.Tile;
    GenSpawn.Spawn(Group.pawns[1], Test.VehicleMap.Center, Test.VehicleMap);
    steel = ThingMaker.MakeThing(ThingDefOf.Steel);
    steel.stackCount = 10;
    GenSpawn.Spawn(steel, Test.VehicleMap.Center + IntVec3.East, Test.VehicleMap);
  }

  [TearDown]
  public void TearDown()
  {
    VehicleMapFramework.Settings.includeMapThings = previousSetting;
    if (steel is { Destroyed: false, Spawned: true }) steel.Destroy();
    Group.Dispose();
  }

  [Test]
  public void RecoverPreservesInteriorPawnCorpseAndPartiallyTransferredStack()
  {
    GenSpawn.Spawn(Group.pawns[2], Test.VehicleMap.Center + IntVec3.North, Test.VehicleMap);
    Group.pawns[2].Kill(null);
    var corpse = Group.pawns[2].Corpse;
    Assert.IsNotNull(corpse);
    var source = CaravanHelper.MakeVehicleCaravan([Test.Vehicle, Group.pawns[0]], Faction.OfPlayer, tile, true);
    using var sourceScope = new ScopeWorldObject(source);
    var transferable = new TransferableOneWay();
    transferable.things.Add(steel);
    transferable.AdjustTo(4);
    var stash = StashedVehicle.Create(source, out var walkingCaravan, [transferable]);
    Assert.IsNotNull(stash);
    Assert.IsNotNull(walkingCaravan);
    using var stashScope = new ScopeWorldObject(stash);
    using var walkingScope = new ScopeWorldObject(walkingCaravan);
    Expect.AreEqual(6, steel.stackCount, "Unselected steel remains inside stashed vehicle");
    Expect.AreEqual(4, Group.pawns[0].inventory.innerContainer.TotalStackCountOfDef(ThingDefOf.Steel),
      "Selected steel is carried away");

    var recovered = stash.Notify_CaravanArrived(walkingCaravan);
    Assert.IsNotNull(recovered);
    using var recoveredScope = new ScopeWorldObject(recovered);
    Expect.IsTrue(stash.Destroyed && walkingCaravan.Destroyed, "Stash and old caravan are consumed");
    Expect.IsTrue(recovered.VehiclesListForReading.Contains(Test.Vehicle), "Recovered vehicle joins caravan");
    Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
      "Unselected pawn remains on vehicle map");
    Expect.IsTrue(corpse.Spawned && corpse.Map == Test.VehicleMap, "Corpse remains on vehicle map");
    Expect.AreEqual(6, steel.stackCount, "Interior stack is not duplicated or moved");
    Expect.AreEqual(4, Group.pawns[0].inventory.innerContainer.TotalStackCountOfDef(ThingDefOf.Steel),
      "Carried stack survives recovery");
    var items = CaravanInventoryUtility.AllInventoryItems(recovered);
    Expect.AreEqual(1, items.Count(t => t == steel), "Interior stack is listed once");
    Expect.AreEqual(1, items.Count(t => t == corpse), "Corpse is listed once");
  }

  [Test]
  public void RecoverIntoVehicleCaravanPreservesBothVehicleMaps()
  {
    var source = CaravanHelper.MakeVehicleCaravan([Test.Vehicle, Group.pawns[0]], Faction.OfPlayer, tile, true);
    using var sourceScope = new ScopeWorldObject(source);
    var stash = StashedVehicle.Create(source, out var walkingCaravan);
    Assert.IsNotNull(stash);
    using var stashScope = new ScopeWorldObject(stash);
    using var walkingScope = new ScopeWorldObject(walkingCaravan);

    using var other = CreateMapVehicle();
    var otherVehicle = other.vehicle;
    GenSpawn.Spawn(other.pawns[1], otherVehicle.VehicleMap.Center, otherVehicle.VehicleMap);
    var otherSteel = ThingMaker.MakeThing(ThingDefOf.Steel);
    otherSteel.stackCount = 7;
    GenSpawn.Spawn(otherSteel, otherVehicle.VehicleMap.Center + IntVec3.East, otherVehicle.VehicleMap);
    var arriving = CaravanHelper.MakeVehicleCaravan([other.vehicle, other.pawns[0]], Faction.OfPlayer, tile, true);
    using var arrivingScope = new ScopeWorldObject(arriving);

    var recovered = stash.Notify_CaravanArrived(arriving);
    Assert.IsNotNull(recovered);
    using var recoveredScope = new ScopeWorldObject(recovered);
    Expect.IsTrue(recovered.VehiclesListForReading.Contains(Test.Vehicle), "Stashed vehicle joins recovered caravan");
    Expect.IsTrue(recovered.VehiclesListForReading.Contains(other.vehicle), "Arriving vehicle joins recovered caravan");
    Expect.IsTrue(Group.pawns[1].Spawned, "Stashed vehicle pawn remains spawned");
    Expect.AreEqual(Test.VehicleMap, Group.pawns[1].Map, "Stashed vehicle pawn remains on vehicle map");
    Expect.IsTrue(other.pawns[1].Spawned && other.pawns[1].Map == otherVehicle.VehicleMap,
      "Arriving vehicle pawn remains inside");
    Expect.AreEqual(10, steel.stackCount, "Stashed vehicle stack remains intact");
    Expect.AreEqual(7, otherSteel.stackCount, "Arriving vehicle stack remains intact");
    var items = CaravanInventoryUtility.AllInventoryItems(recovered);
    Expect.AreEqual(1, items.Count(t => t == steel), "Stashed map stack is listed once");
    Expect.AreEqual(1, items.Count(t => t == otherSteel), "Arriving map stack is listed once");
  }

  [Test]
  public void AerialCaravanCannotRecoverAndLeavesStashIntact()
  {
    var source = CaravanHelper.MakeVehicleCaravan([Test.Vehicle, Group.pawns[0]], Faction.OfPlayer, tile, true);
    using var sourceScope = new ScopeWorldObject(source);
    var stash = StashedVehicle.Create(source, out var walkingCaravan);
    Assert.IsNotNull(stash);
    using var stashScope = new ScopeWorldObject(stash);
    using var walkingScope = new ScopeWorldObject(walkingCaravan);
    using var aircraft = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      type = VehicleType.Air, drivers = 1, destroyInventory = true
    });
    var arriving = CaravanHelper.MakeVehicleCaravan([aircraft.vehicle, aircraft.pawns[0]], Faction.OfPlayer, tile, true);
    using var arrivingScope = new ScopeWorldObject(arriving);
    Assert.IsTrue(arriving.AerialVehicle);

    var result = stash.Notify_CaravanArrived(arriving);
    Expect.IsTrue(result is null, "Aerial recovery is rejected");
    Expect.IsFalse(stash.Destroyed, "Stash remains available");
    Expect.IsFalse(arriving.Destroyed, "Arriving caravan remains intact");
    Expect.IsTrue(stash.Vehicles.Contains(Test.Vehicle), "Vehicle remains stashed");
    Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
      "Interior pawn remains inside");
    Expect.AreEqual(10, steel.stackCount, "Interior stack remains intact");
    Expect.IsFalse(CaravanArrivalAction_StashedVehicle.CanVisit(arriving, null), "Missing stash is not visitable");
  }

  [Test]
  public void VehicleCaravanCannotRecoverNonCaravanVehicle()
  {
    var source = CaravanHelper.MakeVehicleCaravan([Test.Vehicle, Group.pawns[0]], Faction.OfPlayer, tile, true);
    using var sourceScope = new ScopeWorldObject(source);
    var stash = StashedVehicle.Create(source, out var walkingCaravan);
    Assert.IsNotNull(stash);
    using var stashScope = new ScopeWorldObject(stash);
    using var walkingScope = new ScopeWorldObject(walkingCaravan);
    using var other = CreateMapVehicle();
    var arriving = CaravanHelper.MakeVehicleCaravan([other.vehicle, other.pawns[0]], Faction.OfPlayer, tile, true);
    using var arrivingScope = new ScopeWorldObject(arriving);
    var previousCanCaravan = Test.Vehicle.VehicleDef.canCaravan;
    try
    {
      Test.Vehicle.VehicleDef.canCaravan = false;
      Expect.IsTrue(stash.Notify_CaravanArrived(arriving) is null, "Non-caravan vehicle is rejected");
      Expect.IsFalse(stash.Destroyed, "Stash remains available");
      Expect.IsFalse(arriving.Destroyed, "Arriving caravan remains intact");
      Expect.IsTrue(stash.Vehicles.Contains(Test.Vehicle), "Vehicle remains stashed");
      Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
        "Interior pawn remains inside");
      Expect.AreEqual(10, steel.stackCount, "Interior stack remains intact");
    }
    finally
    {
      Test.Vehicle.VehicleDef.canCaravan = previousCanCaravan;
    }
  }

  [Test]
  public void AerialVehicleDisablesMergeCommand()
  {
    var ground = CaravanHelper.MakeVehicleCaravan([Test.Vehicle, Group.pawns[0]], Faction.OfPlayer, tile, true);
    using var groundScope = new ScopeWorldObject(ground);
    using var aircraft = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      type = VehicleType.Air, drivers = 1, destroyInventory = true
    });
    var aerial = CaravanHelper.MakeVehicleCaravan([aircraft.vehicle, aircraft.pawns[0]], Faction.OfPlayer, tile, true);
    using var aerialScope = new ScopeWorldObject(aerial);
    Assert.IsTrue(aerial.AerialVehicle);
    var selector = Find.WorldSelector;
    var previousSelection = selector.SelectedObjects.ToList();
    try
    {
      selector.ClearSelection();
      selector.Select(ground, false);
      selector.Select(aerial, false);
      Expect.IsTrue(CaravanMergeUtility.MergeCommand(ground).Disabled, "Aerial merge is disabled");
      Expect.IsFalse(ground.Destroyed || aerial.Destroyed, "Both caravans remain intact");
      Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
        "Interior pawn remains inside");
      Expect.AreEqual(10, steel.stackCount, "Interior stack remains intact");
    }
    finally
    {
      selector.ClearSelection();
      foreach (var selected in previousSelection) selector.Select(selected, false);
    }
  }

  [Test]
  public void MergeEmptyMapWithInventorySettingDisabledPreservesInteriors()
  {
    VehicleMapFramework.Settings.includeMapThings = false;
    var first = CaravanHelper.MakeVehicleCaravan([Test.Vehicle, Group.pawns[0]], Faction.OfPlayer, tile, true);
    using var firstScope = new ScopeWorldObject(first);
    using var other = CreateMapVehicle();
    var otherVehicle = other.vehicle;
    var emptyMap = otherVehicle.VehicleMap;
    var second = CaravanHelper.MakeVehicleCaravan([other.vehicle, other.pawns[0]], Faction.OfPlayer, tile, true);
    using var secondScope = new ScopeWorldObject(second);

    Merge([first, second]);
    var merged = Test.Vehicle.GetVehicleCaravan();
    Assert.IsNotNull(merged);
    using var mergedScope = new ScopeWorldObject(merged);
    Expect.IsTrue(merged.VehiclesListForReading.Contains(other.vehicle) && otherVehicle.VehicleMap == emptyMap,
      "Empty vehicle map is preserved");
    Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
      "Interior pawn remains inside with setting disabled");
    Expect.IsTrue(steel.Spawned && steel.Map == Test.VehicleMap && steel.stackCount == 10,
      "Interior stack remains inside with setting disabled");
    Expect.IsFalse(CaravanInventoryUtility.AllInventoryItems(merged).Contains(steel),
      "Disabled setting continues to exclude map inventory");
  }

  [Test]
  public void MergeTwoMapVehiclesKeepsTheirSeparateInteriors()
  {
    var first = CaravanHelper.MakeVehicleCaravan([Test.Vehicle, Group.pawns[0]], Faction.OfPlayer, tile, true);
    using var firstScope = new ScopeWorldObject(first);
    using var other = CreateMapVehicle();
    var otherVehicle = other.vehicle;
    GenSpawn.Spawn(other.pawns[1], otherVehicle.VehicleMap.Center, otherVehicle.VehicleMap);
    var otherSteel = ThingMaker.MakeThing(ThingDefOf.Steel);
    otherSteel.stackCount = 7;
    GenSpawn.Spawn(otherSteel, otherVehicle.VehicleMap.Center + IntVec3.East, otherVehicle.VehicleMap);
    var second = CaravanHelper.MakeVehicleCaravan([other.vehicle, other.pawns[0]], Faction.OfPlayer, tile, true);
    using var secondScope = new ScopeWorldObject(second);

    Merge([first, second]);
    var merged = Test.Vehicle.GetVehicleCaravan();
    Assert.IsNotNull(merged);
    using var mergedScope = new ScopeWorldObject(merged);
    Expect.IsTrue(merged.VehiclesListForReading.Contains(other.vehicle), "Both vehicles are in merged caravan");
    Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
      "First interior pawn stays on first map");
    Expect.IsTrue(other.pawns[1].Spawned && other.pawns[1].Map == otherVehicle.VehicleMap,
      "Second interior pawn stays on second map");
    Expect.AreEqual(10, steel.stackCount, "First interior stack remains intact");
    Expect.AreEqual(7, otherSteel.stackCount, "Second interior stack remains intact");
    var items = CaravanInventoryUtility.AllInventoryItems(merged);
    Expect.AreEqual(1, items.Count(t => t == steel), "First map stack is listed once");
    Expect.AreEqual(1, items.Count(t => t == otherSteel), "Second map stack is listed once");
  }

  [Test]
  public void MergeIntoLargerWalkingCaravanPreservesInterior()
  {
    var vehicleCaravan = CaravanHelper.MakeVehicleCaravan([Test.Vehicle, Group.pawns[0]], Faction.OfPlayer, tile, true);
    using var vehicleScope = new ScopeWorldObject(vehicleCaravan);
    using var other = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      passengers = 4, destroyInventory = true
    });
    var walkingCaravan = CaravanMaker.MakeCaravan(other.pawns, Faction.OfPlayer, tile, true);
    using var walkingScope = new ScopeWorldObject(walkingCaravan);
    Assert.IsTrue(walkingCaravan.PawnsListForReading.Count > vehicleCaravan.PawnsListForReading.Count);

    Merge([vehicleCaravan, walkingCaravan]);
    var merged = Test.Vehicle.GetVehicleCaravan();
    Assert.IsNotNull(merged);
    using var mergedScope = new ScopeWorldObject(merged);
    Expect.IsTrue(walkingCaravan.Destroyed && vehicleCaravan.Destroyed, "Walking survivor is converted to vehicle caravan");
    Expect.IsTrue(Group.pawns[1].Spawned && Group.pawns[1].Map == Test.VehicleMap,
      "Interior pawn remains on vehicle map");
    Expect.AreEqual(10, steel.stackCount, "Interior stack remains intact");
    Expect.IsTrue(other.pawns.All(p => p.GetCaravan() == merged), "Walking pawns join merged caravan");
    Expect.AreEqual(1, CaravanInventoryUtility.AllInventoryItems(merged).Count(t => t == steel),
      "Interior stack is listed once");
  }

  private static MapVehicleGroup CreateMapVehicle()
  {
    var group = MapVehicleGroup.CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings
    {
      size = new IntVec2(5, 5), passengers = 2, destroyInventory = true
    });
    TestUtils.ForceSpawn(group.vehicle);
    return group;
  }

  private static void Merge(List<Caravan> caravans) =>
    AccessTools.Method(typeof(CaravanMergeUtility), "MergeCaravans").Invoke(null, [caravans]);
}
