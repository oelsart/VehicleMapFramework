using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using UnityEngine.Assertions;
using Vehicles;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
[TestCategory("VehicleTurret")]
internal sealed class Test_VehicleTurretProjectile
{
  [Test]
  [TestCase(0, 0, true)]
  [TestCase(1, 0, true)]
  [TestCase(0, 1, true)]
  [TestCase(1, 2, true)]
  [TestCase(0, 0, false)]
  [TestCase(1, 1, false)]
  [TestCase(0, 2, false)]
  [TestCase(1, 3, true)]
  public void FireAtTarget(int rotation, int targetKind, bool forcedMiss)
  {
    var map = Find.CurrentMap;
    using var carrierGroup = CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings
    {
      size = new IntVec2(12, 12)
    });
    var carrier = (VehiclePawnWithMap)carrierGroup.vehicle;
    GenSpawn.Spawn(carrier, map.Center, map, new Rot4(rotation));
    Assert.IsNotNull(carrier.VehicleMap);

    var turretDef = new VehicleTurretDef
    {
      defName = "VMF_TestTurret",
      projectile = DefDatabase<ThingDef>.GetNamed("Bullet_AssaultRifle"),
      fireModes = [new FireMode { forcedMissRadius = forcedMiss ? 0.01f : 0f, canMiss = false }]
    };
    using var gunGroup = VehicleGroup.CreateBasicVehicleGroup(new VehicleGroup.MockSettings
    {
      size = new IntVec2(1, 1),
      comps =
      [
        new CompProperties_VehicleTurrets
        {
          compClass = typeof(CompVehicleTurrets),
          turrets = [new VehicleTurret { key = "test", def = turretDef }]
        }
      ]
    });
    var gun = gunGroup.vehicle;
    GenSpawn.Spawn(gun, carrier.VehicleMap.Center, carrier.VehicleMap, Rot4.North);
    var turret = gun.CompVehicleTurrets.Turrets[0];
    var targetMap = targetKind == 2 ? carrier.VehicleMap : map;
    var targetCell = targetKind == 2
      ? carrier.VehicleMap.Center + IntVec3.East * 3
      : map.Center + IntVec3.East * 15;
    Thing targetThing = null;
    if (targetKind is 1 or 2)
    {
      targetThing = ThingMaker.MakeThing(ThingDefOf.Steel);
      GenSpawn.Spawn(targetThing, targetCell, targetMap);
    }

    var expectedCell = targetThing?.PositionOnBaseMapSpawned ?? targetCell;
    gun.TargetMap = targetKind == 3 ? map : carrier.VehicleMap;
    turret.targetInfo = targetThing != null ? targetThing : targetCell;

    var projectilesBefore = map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile).ToHashSet();
    try
    {
      turret.FireTurret();
      var projectile = map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile)
        .OfType<Projectile>().FirstOrDefault(p => !projectilesBefore.Contains(p));
      Assert.IsNotNull(projectile, "Turret did not spawn a projectile on the ground map.");
      var destination = (Vector3)AccessTools.Field(typeof(Projectile), "destination").GetValue(projectile)!;
      Expect.IsTrue(Vector3.Distance(destination, expectedCell.ToVector3Shifted()) < 1f,
        $"Expected ground target {expectedCell}, actual destination {destination}.");
      Expect.IsNull(projectile.TargetMap, "Launching should not modify the projectile's target map.");

      if (targetKind == 0 && forcedMiss && rotation == 0)
      {
        var f_destination = AccessTools.Field(typeof(Projectile), "destination");
        var localCell = carrier.VehicleMap.Center + IntVec3.North * 3;
        var groundCell = localCell.ToBaseMapCoord(carrier.VehicleMap);
        var directProjectile = (Projectile)GenSpawn.Spawn(turretDef.projectile, gun.PositionOnBaseMapSpawned, map);
        directProjectile.Launch(gun, gun.DrawPos, groundCell, groundCell, ProjectileHitFlags.All, equipment: gun);
        var directDestination = (Vector3)f_destination.GetValue(directProjectile)!;
        Expect.IsTrue(Vector3.Distance(directDestination, groundCell.ToVector3Shifted()) < 1f,
          $"Expected direct projectile target {groundCell}, actual destination {directDestination}.");

        var mappedProjectile = (Projectile)GenSpawn.Spawn(turretDef.projectile, gun.PositionOnBaseMapSpawned, map);
        mappedProjectile.TargetMap = carrier.VehicleMap;
        mappedProjectile.Launch(gun, gun.DrawPos, groundCell, groundCell, ProjectileHitFlags.All, equipment: gun);
        var mappedDestination = (Vector3)f_destination.GetValue(mappedProjectile)!;
        Expect.IsTrue(Vector3.Distance(mappedDestination, groundCell.ToVector3Shifted()) < 1f,
          $"Expected ground target {groundCell} despite projectile target map, actual destination {mappedDestination}.");
        Expect.AreEqual(carrier.VehicleMap, mappedProjectile.TargetMap, "Launching should preserve the projectile's target map.");
      }
    }
    finally
    {
      foreach (var projectile in map.listerThings.ThingsInGroup(ThingRequestGroup.Projectile)
                 .OfType<Projectile>().Where(p => !projectilesBefore.Contains(p)).ToList())
        projectile.Destroy();
      if (targetThing is { Destroyed: false })
        targetThing.Destroy();
    }
  }
}
