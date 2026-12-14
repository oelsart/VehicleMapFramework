global using static VehicleMapFramework.Test.TestUtility;
using System.Collections;
using DevTools.Testing;
using RimWorld;
using UnityEngine.Assertions;
using Vehicles;
using Vehicles.Tests;
using Verse;
using Verse.AI;

namespace VehicleMapFramework.Test;

public static class TestUtility
{
  public static VehicleDef Crawler => DefDatabase<VehicleDef>.GetNamed("MV_Crawler");
  public static VehicleDef Pantodon => DefDatabase<VehicleDef>.GetNamed("MV_Pantodon");

  public static MapVehicleGroup DefaultVehicleGroup =>
    MapVehicleGroup.CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings
    {
      size = new IntVec2(5, 5), drivers = 1
    });

  public static bool EvacuateFromTestArea(Pawn pawn)
  {
    var map = pawn.Map;
    if (map is null)
      return false;
    const int padding = 5;
    var size = map.Size;
    IntVec3[] candidates =
    [
      new(padding, 0, padding),
      new(size.x / 2, 0, padding),
      new(size.x - padding, 0, padding),
      new(padding, 0, size.z / 2),
      new(size.x - padding, 0, size.z / 2),
      new(padding, 0, size.z - padding),
      new(size.x / 2, 0, size.z - 10),
      new(size.x - padding, 0, size.z - padding)
    ];
    foreach (var candidate in candidates)
    {
      var cell = RCellFinder.BestOrderedGotoDestNear(candidate, pawn);
      if (cell.IsValid)
      {
        pawn.Position = cell;
        return true;
      }
    }

    return false;
  }

  public static void MakePawnPerfect(Pawn pawn)
  {
    foreach (var skillDef in DefDatabase<SkillDef>.AllDefs)
    {
      pawn.skills.Learn(skillDef, 100000000f);
    }
    pawn.health.RemoveAllHediffs();
    pawn.workSettings.EnableAndInitializeIfNotAlreadyInitialized();
    pawn.story.AllBackstories?.Clear();
    pawn.story.traits.allTraits?.Clear();
    pawn.Notify_DisabledWorkTypesChanged();
    foreach (var workTypeDef in DefDatabase<WorkTypeDef>.AllDefs)
    {
      pawn.workSettings.SetPriority(workTypeDef, 3);
    }
  }

  public static Pawn GenerateBaby(Faction faction)
  {
    return PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist,
      faction,
      PawnGenerationContext.PlayerStarter,
      developmentalStages: DevelopmentalStage.Baby,
      fixedBiologicalAge: 1f,
      allowDowned: true));
  }

  public static Pawn GeneratePatient(Faction faction)
  {
    var pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist,
      faction,
      PawnGenerationContext.PlayerStarter));
    pawn.health.AddHediff(HediffDefOf.Misc, pawn.health.hediffSet.GetBodyPartRecord(BodyPartDefOf.Torso))
      .Severity = 0.5f;
    return pawn;
  }

  public static MapVehicleGroup CreateBasicMapVehicleGroup(VehicleGroup.MockSettings settings)
  {
    settings.vehicleDef ??= MapVehicleDefGenerator.CreateVehicleDef(settings);
    return MapVehicleGroup.CreateBasicMapVehicleGroup(settings);
  }

  public static Ability_GrapplingHook GrapplingAbility =>
    new()
    {
      def = new AbilityDef
      {
        defName = "VMF_Mock_GrapplingHookAbility",
        label = "grappling hook",
        abilityClass = typeof(Ability_GrapplingHook),
        casterMustBeCapableOfViolence = false,
        verbProperties = new VerbProperties
        {
          verbClass = typeof(Verb_LaunchZipline),
          defaultProjectile = DefDatabase<ThingDef>.GetNamed("VMF_Bullet_ZiplineTurret"),
          range = 4.9f,
          warmupTime = 0.5f,
          defaultCooldownTime = 1f,
          targetParams = TargetingParameters.ForCell()
        }
      }
    };

  public static void AddGrapplingAbility(Pawn pawn)
  {
    var ability = GrapplingAbility;
    ability.pawn = pawn;
    ability.Initialize();
    pawn.abilities.abilities.Add(ability);
  }

  public static IntVec3 FromRUCorner(Map map, int dist)
  {
    return new IntVec3(dist, 0, dist).Reversed(map);
  }

  extension(IntVec3 c)
  {
    public IntVec3 Reversed(Map map)
    {
      return new IntVec3(map.Size.x - c.x - 1, c.y, map.Size.z - c.z - 1);
    }
  }

  extension(Job job)
  {
    public Job ActualJob(Pawn pawn) => (job.GetCachedDriver(pawn) as JobDriver_GotoDestMap)?.nextJob ?? job;
  }

  extension(Pawn pawn)
  {
    public IEnumerator WaitUntilIdle()
    {
      pawn.jobs.jobQueue.EnqueueLast(JobMaker.MakeJob(JobDefOf.Wait));
      yield return ExpectOrSuspend.AreNotEqual(JobDefOf.Wait, pawn.CurJobDef, "Pawn is already idle");
      using (new TimeSpeedScope(TimeSpeed.Ultrafast))
      {
        yield return pawn.WaitJob(JobDefOf.Wait, 10000, waitJobType: WaitJobType.StartsJob);
      }
    }
  }

  public readonly struct AllowedAreaScope : IDisposable
  {
    private readonly Area_Allowed area;
    
    public AllowedAreaScope(Pawn pawn, VehiclePawnWithMap vehicle)
    {
      var map = vehicle.VehicleMap;
      Assert.IsTrue(map.areaManager.TryMakeNewAllowed(out area));
      foreach (var c in vehicle.ValidMapRect.ContractedBy(1))
      {
        area[c] = true;
      }

      using var _ = new VirtualTeleporter(pawn, map);
      pawn.playerSettings.AreaRestrictionInPawnCurrentMap = area;
      Assert.AreEqual(pawn.playerSettings.AreaRestrictionInPawnCurrentMap, area, "AreaRestrictionInPawnCurrentMap");
    }

    public void Dispose()
    {
      area.Delete();
    }
  }
  

  public struct DeepOceanCellRectScope : IDisposable
  {
    private readonly Map map;
    private TerrainDef[] underTerrains;
    private TerrainDef[] topTerrains;
    private CellRect cellRect;

    public DeepOceanCellRectScope(Map map) : this(map, map.Size.x)
    {
    }

    public DeepOceanCellRectScope(Map map, int size)
    {
      this.map = map;
      cellRect = CellRect.CenteredOn(map.Center, size, size).ClipInsideMap(map);
      underTerrains = new TerrainDef[cellRect.Area];
      topTerrains = new TerrainDef[cellRect.Area];
      var terrainGrid = map.terrainGrid;
      var i = 0;
      foreach (var cell in cellRect)
      {
        underTerrains[i] = terrainGrid.UnderTerrainAt(i);
        topTerrains[i] = terrainGrid.TopTerrainAt(i);
        i++;
        terrainGrid.SetTerrain(cell, TerrainDefOf.WaterOceanDeep);
      }
    }

    public void Dispose()
    {
      var terrainGrid = map.terrainGrid;
      var i = 0;
      foreach (var cell in cellRect)
      {
        if (underTerrains[i] is { } underTerrain)
          terrainGrid.SetUnderTerrain(cell, underTerrain);

        if (topTerrains[i] is { } topTerrain)
          terrainGrid.SetTerrain(cell, topTerrain);
        i++;
      }

      underTerrains = null;
      topTerrains = null;
    }
  }
  
  public struct WalledScope : IDisposable
  {
    private List<Thing> walls;

    [Obsolete("The constructor with no arguments is prohibited.", error: true)]
    public WalledScope()
    {
    }

    public WalledScope(VehiclePawnWithMap vehicle)
    {
      var cells = vehicle.CachedMapEdgeCells;
      var count = cells.Count;
      Assert.AreNotEqual(count, 0);
      walls = SimplePool<List<Thing>>.Get();
      walls.Clear();
      for (var i = 0; i < count; i++)
      {
        var wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.WoodLog);
        wall.SetFactionDirect(Faction.OfPlayer);
        walls.Add(wall);
        Assert.IsNotNull(GenSpawn.Spawn(wall, cells[i], vehicle.VehicleMap));
      }
    }

    public void Dispose()
    {
      for (var i = 0; i < walls.Count; i++)
      {
        var wall = walls[i];
        if (wall is { Destroyed: false })
          wall.Destroy();
      }

      walls.Clear();
      SimplePool<List<Thing>>.Return(walls);
      walls = null;
    }
  }
}
