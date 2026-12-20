using System.Collections;
using DevTools.Testing;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using UnityEngine.Assertions;
using Vehicles.Tests;
using Verse;
using VehicleMapFramework.VMF_HarmonyPatches;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
[TestCategory("ModCompat")]
[LoadIfModsActive("KindSeal.LOL")]
internal sealed class Test_UFHeavyIndustries
{
  private delegate void TestPrefix(ref Vector3 newExactPos, ref TestState __state);
  private delegate void TestPostfix(Vector3 newExactPos, TestState __state);
  private delegate void TestFinalizer(TestState __state);

  private struct TestState
  {
    public string value;
  }

  public Test_UFHeavyIndustries() { }

  [Test]
  private IEnumerator BombardmentOnVehicleMapUsesBaseMapShield()
  {
    var groundMap = Find.CurrentMap;
    var shield = (ThingWithComps)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("KT_ATFieldGenerator"));
    using var shieldScope = new ScopeEntity(shield);
    GenSpawn.Spawn(shield, groundMap.Center + IntVec3.South * 20, groundMap);
    var powerComp = shield.GetComp<CompPowerTrader>();
    Assert.IsNotNull(powerComp);
    powerComp.PowerOn = true;
    var warmupDeadline = Find.TickManager.TicksGame + 600;
    var frames = 0;
    using (new TimeSpeedScope(TimeSpeed.Ultrafast))
    {
      while (Find.TickManager.TicksGame < warmupDeadline && frames++ < 10000)
        yield return null;
    }
    Assert.IsTrue(Find.TickManager.TicksGame >= warmupDeadline, "The shield should finish its startup period.");

    using var group = CreateBasicMapVehicleGroup(new VehicleGroup.MockSettings
    {
      size = new IntVec2(40, 40)
    });
    var vehicle = group.vehicle;
    GenSpawn.Spawn(vehicle, groundMap.Center + IntVec3.North * 15, groundMap);
    Assert.IsNotNull(vehicle.VehicleMap);

    var intercept = AccessTools.Method("DeflectorShields.BombardmentInterception:TryIntercept");
    Assert.IsNotNull(intercept, "UFHeavyIndustries bombardment interception was not loaded.");
    var groundCell = (vehicle.VehicleMap.Center + IntVec3.South * 15).ToBaseMapCoord(vehicle);
    var interceptBombardment = AccessTools.MethodDelegate<Func<IntVec3, Map, Thing, DamageDef, bool>>(intercept);
    var intercepted = interceptBombardment(groundCell, groundMap, null, DamageDefOf.Bomb);

    Expect.IsTrue(intercepted,
      $"A ground-map shield should intercept bombardment targeting a vehicle map. Converted cell: {groundCell}.");

    var launcher = ThingMaker.MakeThing(ThingDefOf.Steel);
    using var launcherScope = new ScopeEntity(launcher);
    GenSpawn.Spawn(launcher, vehicle.VehicleMap.Center + IntVec3.North * 10, vehicle.VehicleMap);
    var beam = (Beam)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("Bullet_BeamRepeater"),
      launcher.PositionOnBaseMapSpawned, groundMap);
    using var beamScope = new ScopeEntity(beam);
    AccessTools.Field(typeof(Projectile), "launcher").SetValue(beam, launcher);
    var interceptBeam = AccessTools.Method("DeflectorShields.InstantBeamInterception:Intercept");
    Assert.IsNotNull(interceptBeam);
    var instantBeam = AccessTools.MethodDelegate<Func<Beam, Vector3, LocalTargetInfo, bool>>(interceptBeam);
    var beamIntercepted = instantBeam(beam, launcher.Position.ToVector3Shifted(), new LocalTargetInfo(groundMap.Center));
    Expect.IsTrue(beamIntercepted, "A ground-map shield should intercept a beam fired from a vehicle map.");
  }

  [Test]
  private IEnumerator AttacksUseShieldOnVehicleMap()
  {
    var groundMap = Find.CurrentMap;
    using var group = CreateBasicMapVehicleGroup(new MapVehicleGroup.MockSettings
    {
      size = new IntVec2(12, 12),
      disableThread = false
    });
    var vehicle = group.vehicle;
    GenSpawn.Spawn(vehicle, groundMap.Center, groundMap);
    var shield = (ThingWithComps)ThingMaker.MakeThing(DefDatabase<ThingDef>.GetNamed("KT_ATFieldGenerator"));
    using var shieldScope = new ScopeEntity(shield);
    GenSpawn.Spawn(shield, vehicle.VehicleMap.Center, vehicle.VehicleMap);
    shield.GetComp<CompPowerTrader>().PowerOn = true;

    var deadline = Find.TickManager.TicksGame + 600;
    var frames = 0;
    using (new TimeSpeedScope(TimeSpeed.Ultrafast))
    {
      while (Find.TickManager.TicksGame < deadline && frames++ < 10000)
        yield return null;
    }
    Assert.IsTrue(Find.TickManager.TicksGame >= deadline, "The shield should finish its startup period.");

    var bombardmentDef = DefDatabase<ThingDef>.AllDefs.First(def => def.thingClass == typeof(Bombardment));
    var bombardment = (Bombardment)ThingMaker.MakeThing(bombardmentDef);
    using var bombardmentScope = new ScopeEntity(bombardment);
    GenSpawn.Spawn(bombardment, groundMap.Center, groundMap);
    var start = groundMap.Center + IntVec3.West * 35;
    var end = groundMap.Center + IntVec3.West * 25;
    var trace = AccessTools.Method("DeflectorShields.BeamInterception:Trace");
    Assert.IsNotNull(trace);
    var traceBeam = MethodInvoker.GetHandler(trace);
    object[] beamArguments =
      [groundMap, null, start.ToVector3Shifted(), end.ToVector3Shifted(), IntVec3.Invalid, null, Vector3.zero];
    var beamIntercepted = (bool)traceBeam(null, beamArguments);
    Expect.IsTrue(beamIntercepted, "A shield on the vehicle map should intercept a ground-map beam.");
    Expect.IsNotNull(beamArguments[5], "Beam interception should return the shield span.");
    var contact = (Vector3)beamArguments[6];
    Expect.IsTrue(contact.x > start.x && contact.x < end.x && Math.Abs(contact.z - start.z - 0.5f) < 1f,
      "Beam interception should return the ground-map contact point.");

    var wallCell = start + IntVec3.East;
    var wall = ThingMaker.MakeThing(ThingDefOf.Wall, ThingDefOf.Steel);
    using (new ScopeEntity(wall))
    {
      GenSpawn.Spawn(wall, wallCell, groundMap);
      object[] blockedArguments =
        [groundMap, null, start.ToVector3Shifted(), end.ToVector3Shifted(), wallCell, null, Vector3.zero];
      var blocked = (bool)traceBeam(null, blockedArguments);
      Expect.IsFalse(blocked, "A wall before the vehicle shield should block the beam first.");
    }

    var beam = (Beam)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("Bullet_BeamRepeater"), start, groundMap);
    using var beamScope = new ScopeEntity(beam);
    AccessTools.Field(typeof(Projectile), "launcher").SetValue(beam, bombardment);
    var interceptBeam = AccessTools.Method("DeflectorShields.InstantBeamInterception:Intercept");
    Assert.IsNotNull(interceptBeam);
    var instantBeam = AccessTools.MethodDelegate<Func<Beam, Vector3, LocalTargetInfo, bool>>(interceptBeam);
    var actualBeamIntercepted = instantBeam(beam, start.ToVector3Shifted(), new LocalTargetInfo(end));
    Expect.IsTrue(actualBeamIntercepted, "A vehicle-map shield should intercept the actual beam attack.");

    var sweep = new Verb_ShootBeam
    {
      caster = bombardment,
      verbProps = new VerbProperties { ticksBetweenBurstShots = 1, beamDamageDef = DamageDefOf.Burn }
    };
    AccessTools.Field(typeof(Verb), "currentTarget").SetValue(sweep, new LocalTargetInfo(end));
    AccessTools.Field(typeof(Verb), "cachedTicksBetweenBurstShots").SetValue(sweep, 1);
    AccessTools.Field(typeof(Verb_ShootBeam), "initialTargetPosition").SetValue(sweep, end.ToVector3Shifted());
    AccessTools.Field(typeof(Verb_ShootBeam), "path").SetValue(sweep,
      new List<UnityEngine.Vector3> { end.ToVector3Shifted() });
    var resolveSweep = AccessTools.Method("DeflectorShields.SweepBeamInterception:ResolveShot");
    Assert.IsNotNull(resolveSweep);
    var resolveSweepBeam = MethodInvoker.GetHandler(resolveSweep);
    object[] sweepArguments = [sweep, start, end, IntVec3.Invalid];
    var sweepContinues = (bool)resolveSweepBeam(null, sweepArguments);
    Expect.IsTrue(((IntVec3)sweepArguments[3]).IsValid, "The sweep beam should find a valid hit cell.");
    Expect.IsFalse(sweepContinues, "A vehicle-map shield should intercept the sweep beam.");

    var shot = (Projectile)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("Bullet_AssaultRifle"), start, groundMap);
    using var shotScope = new ScopeEntity(shot);
    shot.Launch(bombardment, start.ToVector3Shifted(), end, end, ProjectileHitFlags.All);
    var projectileCheck = AccessTools.Method(typeof(Projectile), "CheckForFreeInterceptBetween");
    Assert.IsNotNull(projectileCheck);
    var checkProjectile = AccessTools.MethodDelegate<Func<Projectile, Vector3, Vector3, bool>>(projectileCheck);
    var missed = checkProjectile(shot, start.ToVector3Shifted(), (start + IntVec3.East).ToVector3Shifted());
    Expect.IsFalse(missed, "A projectile outside the shield should not be intercepted.");

    void ThrowAfterShieldPrefix() => throw new InvalidOperationException("Expected test exception.");
    var failingInterceptor = ProjectileInterceptors.Register(
      (Action)ThrowAfterShieldPrefix, null, null);
    try
    {
      Expect.Throws<InvalidOperationException>(() => checkProjectile(shot, start.ToVector3Shifted(), end.ToVector3Shifted()));
    }
    finally
    {
      failingInterceptor.Dispose();
    }
    var shotIntercepted = checkProjectile(shot, start.ToVector3Shifted(), end.ToVector3Shifted());
    Expect.IsTrue(shotIntercepted, "A shield should intercept the projectile after an earlier callback failed.");

    var network = AccessTools.FieldRefAccess<object>("DeflectorShields.ShieldSpan:Network")(beamArguments[5]);
    var controller = AccessTools.FieldRefAccess<object>("DeflectorShields.ShieldNetwork:Console")(network);
    var reflectionEnabled = AccessTools.FieldRefAccess<bool>(controller.GetType(), "ReflectionEnabled");
    var wasReflecting = reflectionEnabled(controller);
    try
    {
      reflectionEnabled(controller) = true;
      var reflected = (Projectile)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("Bullet_AssaultRifle"), start, groundMap);
      using var reflectedScope = new ScopeEntity(reflected);
      reflected.Launch(bombardment, start.ToVector3Shifted(), end, end, ProjectileHitFlags.All);
      var reflectedIntercepted = checkProjectile(reflected, start.ToVector3Shifted(), end.ToVector3Shifted());
      Expect.IsTrue(reflectedIntercepted, "A reflected projectile should count as intercepted.");
      Expect.IsFalse(reflected.Destroyed, "A reflected projectile should remain in flight.");
      var origin = AccessTools.FieldRefAccess<Projectile, Vector3>("origin");
      var destination = AccessTools.FieldRefAccess<Projectile, Vector3>("destination");
      Expect.IsTrue(destination(reflected).x < origin(reflected).x,
        "A reflected projectile should return toward its launcher.");
    }
    finally
    {
      reflectionEnabled(controller) = wasReflecting;
    }

    var shell = (Projectile)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("Bullet_Shell_HighExplosive"), groundMap.Center, groundMap);
    using var shellScope = new ScopeEntity(shell);
    shell.Launch(bombardment, start.ToVector3Shifted(), groundMap.Center, groundMap.Center, ProjectileHitFlags.All);
    var overhead = AccessTools.Method("DeflectorShields.OverheadLandingInterception:Prefix");
    Assert.IsNotNull(overhead);
    var interceptOverhead = AccessTools.MethodDelegate<Func<Projectile, bool>>(overhead);
    var continueLanding = interceptOverhead(shell);
    Expect.IsFalse(continueLanding, "A shield on the vehicle map should intercept an overhead projectile.");

    var projectile = new Bombardment.BombardmentProjectile(1, vehicle.VehicleMap.Center.ToBaseMapCoord(vehicle));
    var check = AccessTools.Method(typeof(Patch_Bombardment_TryDoExplosion), "CheckInterceptCrossMap");
    Assert.IsNotNull(check);
    var checkBombardment =
      AccessTools.MethodDelegate<Func<Bombardment, Bombardment.BombardmentProjectile, bool>>(check);
    var intercepted = checkBombardment(bombardment, projectile);
    Expect.IsTrue(intercepted, "A shield on the vehicle map should intercept bombardment on the ground map.");
  }

  [Test]
  private void ProjectileInterceptorsRestoreState()
  {
    var groundMap = Find.CurrentMap;
    using var group = CreateBasicMapVehicleGroup(new MapVehicleGroup.MockSettings
    {
      size = new IntVec2(12, 12),
      disableThread = false
    });
    GenSpawn.Spawn(group.vehicle, groundMap.Center, groundMap);
    var start = groundMap.Center + IntVec3.West * 35;
    var end = start + IntVec3.East * 10;
    var launcher = GenSpawn.Spawn(ThingDefOf.Steel, start, groundMap);
    using var launcherScope = new ScopeEntity(launcher);
    var projectile = (Projectile)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("Bullet_AssaultRifle"), start, groundMap);
    using var projectileScope = new ScopeEntity(projectile);
    projectile.Launch(launcher, start.ToVector3Shifted(), end, end, ProjectileHitFlags.All);
    var check = AccessTools.MethodDelegate<Func<Projectile, Vector3, Vector3, bool>>(
      AccessTools.Method(typeof(Projectile), "CheckForFreeInterceptBetween"));
    var events = new List<string>();
    var fail = false;
    var failFinalizer = false;
    var clipped = (start + IntVec3.East * 2).ToVector3Shifted();

    void FirstPrefix(ref Vector3 newExactPos, ref TestState __state)
    {
      events.Add("first prefix");
      __state.value = "first";
      newExactPos = clipped;
    }

    void SecondPrefix(ref Vector3 newExactPos, ref TestState __state)
    {
      events.Add("second prefix");
      Expect.AreEqual(clipped, newExactPos, "Later prefixes should see the shortened trajectory.");
      __state.value = "second";
      if (fail)
        throw new InvalidOperationException("Expected test exception.");
    }

    void FirstPostfix(Vector3 newExactPos, TestState __state)
    {
      events.Add($"first postfix {__state.value}");
      Expect.AreEqual(clipped, newExactPos, "Postfixes should see the shortened trajectory.");
    }

    void SecondPostfix(Vector3 newExactPos, TestState __state) =>
      events.Add($"second postfix {__state.value}");

    void FirstFinalizer(TestState __state) => events.Add($"first finalizer {__state.value}");
    void SecondFinalizer(TestState __state)
    {
      events.Add($"second finalizer {__state.value}");
      if (failFinalizer)
        throw new InvalidOperationException("Expected finalizer exception.");
    }

    void InterceptingPostfix(Projectile __instance, ref bool __result, Vector3 newExactPos)
    {
      events.Add("intercepting postfix");
      Expect.AreEqual(clipped, newExactPos, "Postfixes should see the shortened trajectory.");
      __instance.Destroy();
      __result = true;
    }

    var first = ProjectileInterceptors.Register(
      (TestPrefix)FirstPrefix, (TestPostfix)FirstPostfix, (TestFinalizer)FirstFinalizer);
    var second = ProjectileInterceptors.Register(
      (TestPrefix)SecondPrefix, (TestPostfix)SecondPostfix, (TestFinalizer)SecondFinalizer);
    try
    {
      Expect.IsFalse(check(projectile, start.ToVector3Shifted(), end.ToVector3Shifted()));
      Expect.AreEqual("first prefix,second prefix,first postfix first,second postfix second,second finalizer second,first finalizer first",
        string.Join(",", events), "Each callback should receive its own state and finalize in reverse order.");

      events.Clear();
      fail = true;
      Expect.Throws<InvalidOperationException>(() => check(projectile, start.ToVector3Shifted(), end.ToVector3Shifted()));
      Expect.AreEqual("first prefix,second prefix,second finalizer second,first finalizer first",
        string.Join(",", events), "Finalizers should run even when a prefix throws.");

      events.Clear();
      fail = false;
      failFinalizer = true;
      Expect.Throws<InvalidOperationException>(() => check(projectile, start.ToVector3Shifted(), end.ToVector3Shifted()));
      Expect.AreEqual("first prefix,second prefix,first postfix first,second postfix second,second finalizer second,first finalizer first",
        string.Join(",", events), "A failing finalizer should not prevent earlier finalizers from running.");

      events.Clear();
      failFinalizer = false;
      var intercepting = ProjectileInterceptors.Register(null, (Delegate)InterceptingPostfix, null,
        priority: HarmonyLib.Priority.High);
      try
      {
        Expect.IsTrue(check(projectile, start.ToVector3Shifted(), end.ToVector3Shifted()));
        Expect.IsTrue(projectile.Destroyed, "An intercepting postfix should destroy the projectile.");
        Expect.AreEqual("first prefix,second prefix,intercepting postfix,first postfix first,second postfix second,second finalizer second,first finalizer first",
          string.Join(",", events), "Callbacks should observe earlier interception results.");
      }
      finally
      {
        intercepting.Dispose();
      }
    }
    finally
    {
      second.Dispose();
      first.Dispose();
    }
  }
}
