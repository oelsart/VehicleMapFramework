using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using UnityEngine.Assertions;
using Vehicles.Tests;
using Verse;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
[TestCategory("Combat")]
internal sealed class Test_CrossMapProjectile
{
  [Test]
  [TestCase(0, false, false, false)]
  [TestCase(0, false, true, false)]
  [TestCase(0, true, false, false)]
  [TestCase(0, true, true, false)]
  [TestCase(1, false, false, false)]
  [TestCase(1, false, true, false)]
  [TestCase(1, true, false, false)]
  [TestCase(1, true, true, false)]
  [TestCase(2, false, false, false)]
  [TestCase(2, false, true, false)]
  [TestCase(2, true, false, false)]
  [TestCase(2, true, true, false)]
  [TestCase(0, false, false, true)]
  [TestCase(0, false, true, true)]
  [TestCase(0, true, false, true)]
  [TestCase(0, true, true, true)]
  [TestCase(1, false, false, true)]
  [TestCase(1, false, true, true)]
  [TestCase(1, true, false, true)]
  [TestCase(1, true, true, true)]
  [TestCase(2, false, false, true)]
  [TestCase(2, false, true, true)]
  [TestCase(2, true, false, true)]
  [TestCase(2, true, true, true)]
  [TestDescription("Checks projectile destinations for pawn and manned-turret shots across ground and vehicle maps.")]
  private void FireAcrossMaps(int direction, bool mannedTurret, bool targetThing, bool rotated)
  {
    var ground = Find.CurrentMap;
    using var groupA = CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings { size = new IntVec2(12, 12) });
    using var groupB = CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings { size = new IntVec2(12, 12) });
    var vehicleA = (VehiclePawnWithMap)groupA.vehicle;
    var vehicleB = (VehiclePawnWithMap)groupB.vehicle;
    GenSpawn.Spawn(vehicleA, ground.Center + IntVec3.West * 8, ground, rotated ? Rot4.East : Rot4.North);
    GenSpawn.Spawn(vehicleB, ground.Center + IntVec3.East * 12, ground, rotated ? Rot4.South : Rot4.East);
    Assert.IsNotNull(vehicleA.VehicleMap);
    Assert.IsNotNull(vehicleB.VehicleMap);

    var sourceMap = direction == 0 ? ground : vehicleA.VehicleMap;
    var targetMap = direction == 1 ? ground : vehicleB.VehicleMap;
    var sourceCell = direction == 0 ? ground.Center + IntVec3.West * 18 : sourceMap.Center;
    var targetCell = direction == 1 ? ground.Center + IntVec3.West * 20 : targetMap.Center + IntVec3.North * 2;
    var expectedCell = direction == 1 ? targetCell : targetCell.ToBaseMapCoord(vehicleB);
    var pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
    using var pawnScope = new ScopeEntity(pawn);
    GenSpawn.Spawn(pawn, sourceCell, sourceMap);
    Thing target = null;
    Building_TurretGun turret = null;
    var projectilesBefore = ground.listerThings.ThingsInGroup(ThingRequestGroup.Projectile).ToHashSet();
    try
    {
      if (targetThing)
      {
        target = ThingMaker.MakeThing(ThingDefOf.Steel);
        GenSpawn.Spawn(target, targetCell, targetMap);
      }

      Verb verb;
      if (mannedTurret)
      {
        turret = (Building_TurretGun)ThingMaker.MakeThing(ThingDefOf.Turret_Mortar, ThingDefOf.Steel);
        GenSpawn.Spawn(turret, sourceCell + IntVec3.North, sourceMap);
        turret.GetComp<CompMannable>().ManForATick(pawn);
        Assert.AreEqual(pawn, turret.GetComp<CompMannable>().ManningPawn);
        turret.TargetMap = targetMap;
        // The operator's map can differ from the turret's actual target map.
        pawn.TargetMap = sourceMap;
        verb = turret.AttackVerb;
      }
      else
      {
        var weapon = (ThingWithComps)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("Gun_AssaultRifle"));
        pawn.equipment.AddEquipment(weapon);
        pawn.TargetMap = targetMap;
        verb = weapon.GetComp<CompEquippable>().PrimaryVerb;
      }

      // Isolate coordinate conversion from accuracy, cover and map-generated obstacles.
      verb.verbProps = verb.verbProps.MemberwiseClone();
      verb.verbProps.defaultProjectile = DefDatabase<ThingDef>.GetNamed("Bullet_AssaultRifle");
      verb.verbProps.canGoWild = false;
      verb.verbProps.requireLineOfSight = false;
      verb.verbProps.minRange = 0f;
      verb.verbProps.range = 100f;
      AccessTools.Field(typeof(VerbProperties), "forcedMissRadius").SetValue(verb.verbProps, 0f);
      AccessTools.Field(typeof(VerbProperties), "forcedMissRadiusClassicMortars").SetValue(verb.verbProps, 0f);
      AccessTools.Field(typeof(Verb), "currentTarget").SetValue(verb, target != null ? new LocalTargetInfo(target) : new LocalTargetInfo(targetCell));

      var fired = (bool)AccessTools.Method(typeof(Verb_LaunchProjectile), "TryCastShot").Invoke(verb, null)!;
      Assert.IsTrue(fired, "The firing verb should launch a projectile.");
      var projectile = ground.listerThings.ThingsInGroup(ThingRequestGroup.Projectile)
        .OfType<Projectile>().FirstOrDefault(p => !projectilesBefore.Contains(p));
      Assert.IsNotNull(projectile, "The firing verb did not spawn a projectile on the ground map.");
      Assert.AreEqual(pawn, projectile!.Launcher, "The pawn should be the projectile's launcher.");
      Assert.AreEqual(mannedTurret ? turret.def : pawn.equipment.Primary.def, projectile.EquipmentDef,
        "The projectile should record the actual firing equipment.");
      var origin = (Vector3)AccessTools.Field(typeof(Projectile), "origin").GetValue(projectile)!;
      var expectedOrigin = verb.caster.PositionOnBaseMap.ToVector3Shifted();
      Assert.IsTrue(Vector2.Distance(new Vector2(origin.x, origin.z), new Vector2(expectedOrigin.x, expectedOrigin.z)) < 2f,
        $"Expected ground origin near {expectedOrigin}, actual origin {origin}.");
      var destination = (Vector3)AccessTools.Field(typeof(Projectile), "destination").GetValue(projectile)!;
      Expect.IsTrue(Vector3.Distance(destination, expectedCell.ToVector3Shifted()) < 1f,
        $"Expected ground cell {expectedCell}, actual destination {destination}; used target {projectile.usedTarget.Cell}, direction={direction}, manned={mannedTurret}, thing={targetThing}, rotated={rotated}.");
    }
    finally
    {
      foreach (var projectile in ground.listerThings.ThingsInGroup(ThingRequestGroup.Projectile)
                 .OfType<Projectile>().Where(p => !projectilesBefore.Contains(p)).ToList())
        projectile.Destroy();
      if (target is { Destroyed: false }) target.Destroy();
      if (turret is { Destroyed: false }) turret.Destroy();
    }
  }
}
