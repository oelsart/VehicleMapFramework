using System.Runtime.CompilerServices;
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

[TestFixture(TestType.Playing)]
[TestCategory("Combat")]
internal sealed class Test_ProjectileInterceptors
{
  private delegate bool SkipPrefix(Projectile __instance, Vector3 __0, ref Vector3 __1, Vector3 ___origin,
    out string __state, ref bool __result);
  private delegate void StatePostfix(bool __runOriginal, Vector3 newExactPos, string __state);
  private delegate void StateFinalizer(string __state, Exception __exception);
  private delegate void ReferencePrefix(ref string __state);
  private delegate void ThrowingPrefix(out string __state);
  private delegate void NullablePrefix(ref int? __state);
  private delegate bool ResultPrefix(ref bool __result);

  private struct ConstructedState
  {
    public int value;
    public ConstructedState() => value = 7;
  }

  public Test_ProjectileInterceptors() { }

  private static bool ReversePatchSource(ref bool __result)
  {
    __result = true;
    return false;
  }

  [MethodImpl(MethodImplOptions.NoInlining)]
  private static bool ReversePatchStandin(ref bool __result) => throw new NotImplementedException();

  [Test]
  private void HarmonyStyleArgumentsAndLifecycle()
  {
    var ground = Find.CurrentMap;
    using var group = CreateBasicMapVehicleGroup(new MapVehicleGroup.MockSettings
    {
      size = new IntVec2(12, 12),
      disableThread = false
    });
    GenSpawn.Spawn(group.vehicle, ground.Center, ground);
    var start = ground.Center + IntVec3.West * 35;
    var end = start + IntVec3.East * 10;
    var launcher = GenSpawn.Spawn(ThingDefOf.Steel, start, ground);
    using var launcherScope = new ScopeEntity(launcher);
    var projectile = (Projectile)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("Bullet_AssaultRifle"), start, ground);
    using var projectileScope = new ScopeEntity(projectile);
    projectile.Launch(launcher, start.ToVector3Shifted(), end, end, ProjectileHitFlags.All);
    var nested = (Projectile)GenSpawn.Spawn(DefDatabase<ThingDef>.GetNamed("Bullet_AssaultRifle"), start, ground);
    using var nestedScope = new ScopeEntity(nested);
    nested.Launch(launcher, start.ToVector3Shifted(), end, end, ProjectileHitFlags.All);
    var check = AccessTools.MethodDelegate<Func<Projectile, Vector3, Vector3, bool>>(
      AccessTools.Method(typeof(Projectile), "CheckForFreeInterceptBetween"));
    var startPos = start.ToVector3Shifted();
    var endPos = end.ToVector3Shifted();
    var clipped = (start + IntVec3.East * 2).ToVector3Shifted();
    var events = new List<string>();

    bool Skip(Projectile __instance, Vector3 __0, ref Vector3 __1, Vector3 ___origin,
      out string __state, ref bool __result)
    {
      Expect.ReferencesAreEqual(projectile, __instance);
      Expect.ReferencesAreEqual(ground, Patches_UFHeavyIndustries.ProjectileShieldMap(__instance));
      Expect.AreEqual(startPos, __0);
      Expect.AreEqual(startPos, ___origin);
      __1 = clipped;
      __state = "state";
      __result = true;
      events.Add("prefix");
      return false;
    }

    void Postfix(bool __runOriginal, Vector3 newExactPos, string __state)
    {
      Expect.IsFalse(__runOriginal);
      Expect.AreEqual(clipped, newExactPos);
      Expect.AreEqual("state", __state);
      events.Add("postfix");
    }

    void Finalizer(string __state, Exception __exception)
    {
      Expect.AreEqual("state", __state);
      Expect.IsNull(__exception);
      events.Add("finalizer");
    }

    bool Skipped() { events.Add("skipped"); return true; }
    void Unaffected() => events.Add("unaffected");
    void HighPriority() => events.Add("high priority");
    var first = ProjectileInterceptors.Register(
      (SkipPrefix)Skip, (StatePostfix)Postfix, (StateFinalizer)Finalizer);
    var second = ProjectileInterceptors.Register((Func<bool>)Skipped, null, null);
    var third = ProjectileInterceptors.Register((Action)Unaffected, null, null);
    var high = ProjectileInterceptors.Register((Action)HighPriority, null, null, priority: HarmonyLib.Priority.High);
    try
    {
      Expect.IsTrue(check(projectile, startPos, endPos));
      Expect.AreEqual("high priority,prefix,unaffected,postfix,finalizer", string.Join(",", events));
      Expect.IsFalse(projectile.Destroyed);
    }
    finally
    {
      high.Dispose();
      third.Dispose();
      second.Dispose();
      first.Dispose();
    }

    events.Clear();
    var insideNested = false;
    void NestedPrefix(ref string __state)
    {
      __state = insideNested ? "inner" : "outer";
      if (insideNested) return;
      insideNested = true;
      try { check(nested, startPos, endPos); }
      finally { insideNested = false; }
    }
    void NestedPostfix(string __state) => events.Add(__state);
    var reentrant = ProjectileInterceptors.Register(
      (ReferencePrefix)NestedPrefix, (Action<string>)NestedPostfix, null);
    try
    {
      Expect.IsFalse(check(projectile, startPos, endPos));
      Expect.AreEqual("inner,outer", string.Join(",", events));
    }
    finally
    {
      reentrant.Dispose();
    }

    events.Clear();
    void Throw(out string __state)
    {
      __state = "before exception";
      throw new InvalidOperationException("Expected test exception.");
    }
    Exception Suppress(Exception __exception, string __state)
    {
      Expect.IsTrue(__exception is InvalidOperationException);
      events.Add(__state);
      return null;
    }
    var failing = ProjectileInterceptors.Register(
      (ThrowingPrefix)Throw, null, (Func<Exception, string, Exception>)Suppress);
    try
    {
      Expect.IsFalse(check(projectile, startPos, endPos));
      Expect.AreEqual("before exception", string.Join(",", events));
    }
    finally
    {
      failing.Dispose();
    }

    int? observed = null;
    void SetNullable(ref int? __state) => __state = 42;
    void ReadNullable(int? __state) => observed = __state;
    var nullable = ProjectileInterceptors.Register(
      (NullablePrefix)SetNullable, (Action<int?>)ReadNullable, null);
    try
    {
      Expect.IsFalse(check(projectile, startPos, endPos));
      Expect.AreEqual(42, observed);
    }
    finally
    {
      nullable.Dispose();
    }

    void CheckDefaultState(ConstructedState __state) => Expect.AreEqual(0, __state.value);
    using (ProjectileInterceptors.Register(null, (Action<ConstructedState>)CheckDefaultState, null))
      check(projectile, startPos, endPos);

    var calls = 0;
    ProjectileInterceptor removed = null;
    void UnregisterDuringPrefix() => removed.Dispose();
    void StillPostfix() => calls++;
    var remover = ProjectileInterceptors.Register((Action)UnregisterDuringPrefix, null, null,
      priority: HarmonyLib.Priority.High);
    removed = ProjectileInterceptors.Register(null, (Action)StillPostfix, null);
    try
    {
      check(projectile, startPos, endPos);
      check(projectile, startPos, endPos);
      Expect.AreEqual(1, calls, "Unregistering a callback should not alter the current invocation.");
    }
    finally
    {
      remover.Dispose();
      removed.Dispose();
    }

    bool PassThrough(bool previousResult) => !previousResult;
    using (ProjectileInterceptors.Register(null, (Func<bool, bool>)PassThrough, null))
      Expect.IsTrue(check(projectile, startPos, endPos));

    void ThrowPrefix() => throw new InvalidOperationException("Expected prefix exception.");
    void ThrowFinalizer() => throw new ApplicationException("Expected finalizer exception.");
    using (ProjectileInterceptors.Register((Action)ThrowPrefix, null, (Action)ThrowFinalizer))
    {
      var exception = Expect.Throws<AggregateException>(() => check(projectile, startPos, endPos));
      Assert.IsNotNull(exception);
      Expect.AreEqual(2, exception.InnerExceptions.Count);
    }

    Expect.Throws<ArgumentException>(() => ProjectileInterceptors.Register((Delegate)null, null, null));
    Action single = () => { };
    var multicast = single + single;
    Expect.Throws<ArgumentException>(() => ProjectileInterceptors.Register(multicast, null, null));

    var standin = ((ResultPrefix)ReversePatchStandin).Method;
    using (ProjectileInterceptors.Register(standin, null, null))
    {
      new Harmony("VehicleMapFramework.Test.ProjectileInterceptors")
        .CreateReversePatcher(((ResultPrefix)ReversePatchSource).Method, new HarmonyMethod(standin))
        .Patch();
      Expect.IsTrue(check(projectile, startPos, endPos),
        "A reverse patch applied after registration should be used.");
    }
  }
}
