using DevTools.Testing;
using RimWorld;
using RimWorld.Planet;
using SmashTools;
using UnityEngine.Assertions;
using Vehicles;
using Vehicles.Tests;
using Vehicles.World;
using Verse;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_UniqueVehiclePathData
{
  [Test]
  private void EnemyResizeBeforeDeferredEdgeSpawnInitializesRegions()
  {
    using var testMap = new TestMap(lazy: true);
    using var unique = new MockUniqueMapVehicle(new MapVehicleGroup.MockSettings { disableThread = false });
    using var group = CreateBasicMapVehicleGroup(new MapVehicleGroup.MockSettings
      { vehicleDef = unique.def, disableThread = false });
    var map = testMap.Map;
    var vehicle = group.vehicle;
    var def = vehicle.VehicleDef;
    var pathing = map.GetCachedMapComponent<VehiclePathingSystem>();
    Assert.AreEqual(def, pathing.GridOwners.GetOwner(def));
    Assert.IsFalse(pathing.GridOwners.GetPiggies(def).Any());
    Assert.IsTrue(pathing.ThreadAvailable);

    DebugHelper.DestroyArea(CellRect.WholeMap(map), map, TerrainDefOf.Concrete);
    var npcProps = new CompProperties_NpcVehicleMap
    {
      mapParams =
      [
        new CompProperties_NpcVehicleMap.VehicleMapParams
        {
          pawnCountRange = new IntRange(0, 0),
          prefabDef = new PrefabDef { size = IntVec2.One }
        }
      ]
    };
    var npc = new CompNpcVehicleMap { parent = vehicle };
    npc.Initialize(npcProps);
    vehicle.AddComp(npc);
    _ = vehicle.VehicleMap;
    def.size = IntVec2.One;
    vehicle.resizeRequest = true;
    Assert.IsTrue(vehicle.ValidMapRect.Size.Area > def.size.Area);
    def.EnsureMapInitialized(map);

    var started = false;
    var deferred = false;
    Exception eventError = null;
    LongEventHandler.QueueLongEvent(() =>
    {
      started = true;
      VehicleCaravanIncidentUtility.SpawnEnemies(map, [vehicle], [], Rot4.North);
      deferred = !vehicle.Spawned;
    }, null, false, ex => eventError = ex, forceHideUI: true);
    for (var i = 0; i < 10 && (!started || LongEventHandler.AnyEventNowOrWaiting); i++)
      LongEventHandler.LongEventsUpdate(out _);

    Assert.IsNull(eventError);
    Assert.IsTrue(started);
    Assert.IsTrue(deferred);
    Assert.IsTrue(vehicle.Spawned);
    Assert.AreEqual(map, vehicle.Map);
    Assert.IsTrue(pathing[def].VehicleRegionAndRoomUpdater.Enabled);
    CellFinderExtended.RandomClosewalkCellNear(vehicle.Position, map, def, 5);
  }

  [Test]
  private void GrowingUnspawnedVehicleDoesNotCheckMissingOuterMap()
  {
    using var unique = new MockUniqueMapVehicle(new VehicleGroup.MockSettings());
    using var group = CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings{ vehicleDef = unique.def });
    var vehicle = group.vehicle;
    _ = vehicle.VehicleMap;
    var def = vehicle.VehicleDef;
    var previousSize = def.size;

    def.size = IntVec2.One;
    Assert.IsTrue(vehicle.ValidMapRect.Size.Area > def.size.Area);
    vehicle.ResizeNow();
    Assert.AreEqual(vehicle.ValidMapRect.Size, def.size);
    def.size = previousSize;
    UniqueVehicleUtility.ReinitializeComponents(def);
    UniqueVehicleUtility.GeneratePathData(def);
  }

  [Test]
  private void GrowingSpawnedVehicleCanRespawnAndSearch()
  {
    using var testMap = new TestMap(lazy: true);
    using var unique = new MockUniqueMapVehicle(new MapVehicleGroup.MockSettings { disableThread = false });
    using var group = CreateBasicMapVehicleGroup(new MapVehicleGroup.MockSettings
      { vehicleDef = unique.def, disableThread = false });
    var vehicle = group.vehicle;
    var def = vehicle.VehicleDef;
    var previousSize = def.size;
    var props = vehicle.VehicleMapProps;
    var previousMapSize = props.size;
    try
    {
      props.size = new IntVec2(previousSize.x + 4, previousSize.z + 4);
      _ = vehicle.VehicleMap;
      Assert.IsTrue(vehicle.ValidMapRect.Size.Area > previousSize.Area);
      DebugHelper.DestroyArea(CellRect.CenteredOn(testMap.Map.Center, 15), testMap.Map, TerrainDefOf.Concrete);
      def.EnsureMapInitialized(testMap.Map);
      GenSpawn.Spawn(vehicle, testMap.Map.Center, testMap.Map, Rot4.North);

      vehicle.ResizeNow();

      Assert.IsTrue(vehicle.Spawned);
      Assert.AreEqual(vehicle.ValidMapRect.Size, def.size);
      CellFinderExtended.RandomClosewalkCellNear(vehicle.Position, testMap.Map, def, 5);
    }
    finally
    {
      if (vehicle.Spawned) vehicle.DeSpawn();
      props.size = previousMapSize;
      def.size = previousSize;
      UniqueVehicleUtility.ReinitializeComponents(def);
      UniqueVehicleUtility.GeneratePathData(def);
    }
  }

  private sealed class MockUniqueMapVehicle : IDisposable
  {
    public readonly VehicleDef def;
    private readonly List<DefModExtension> extensions;
    private readonly IntVec2 size;
    private readonly float iconScale;
    private readonly float visibilityWeight;

    public MockUniqueMapVehicle(VehicleGroup.MockSettings settings)
    {
      def = MapVehicleDefGenerator.CreateVehicleDef(settings);
      extensions = def.modExtensions;
      size = def.size;
      iconScale = def.uiIconScale;
      visibilityWeight = def.properties.visibilityWeight;
      var props = def.GetModExtension<VehicleMapProps>();
      def.modExtensions = [.. extensions.Where(extension => extension != props),
        new VehicleMapProps_Unique { baseDef = Gen.MemberwiseClone(def), size = new IntVec2(size.x + 2, size.z + 2) }];
    }

    public void Dispose()
    {
      def.modExtensions = extensions;
      def.size = size;
      def.uiIconScale = iconScale;
      def.properties.visibilityWeight = visibilityWeight;
      UniqueVehicleUtility.ReinitializeComponents(def);
      UniqueVehicleUtility.GeneratePathData(def);
    }
  }

  private sealed class TestMap : IDisposable
  {
    public Map Map { get; }
    private readonly WorldObject parent;

    public TestMap(bool lazy = false)
    {
      var tile = Find.WorldGrid.Tiles
        .Select(surface => surface.tile)
        .First(candidate => Find.WorldPathGrid.Passable(candidate) &&
          !Find.WorldObjects.AnyWorldObjectAt(candidate) && SettleInEmptyTileUtility.CanCreateMapAt(candidate) &&
          !candidate.Tile.Mutators.Any(m => m.Worker is TileMutatorWorker_River));
      using var warnings = new GenStepWarningDisabler();
      var runningTests = TestWatcher.RunningTests;
      try
      {
        if (lazy) TestWatcher.RunningTests = false;
        Map = GetOrGenerateMapUtility.GetOrGenerateMap(tile, new IntVec3(75, 1, 75), WorldObjectDefOf.Camp);
      }
      finally
      {
        TestWatcher.RunningTests = runningTests;
      }
      parent = Map.Parent;
    }

    public void Dispose()
    {
      Current.Game.DeinitAndRemoveMap(Map, false);
      if (!parent.Destroyed) parent.Destroy();
    }
  }
}
