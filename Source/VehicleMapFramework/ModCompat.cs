using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using JetBrains.Annotations;
using RimWorld;
using RimWorld.Planet;
using SmashTools;
using UnityEngine;
using VehicleMapFramework.VMF_HarmonyPatches;
using Vehicles;
using Verse;
using Verse.AI;
using MethodInvoker = HarmonyLib.MethodInvoker;

namespace VehicleMapFramework;

internal static class UnitTestDetector
{
  [UsedImplicitly] internal static bool IsTestingContext { get; set; }
}

[StaticConstructorOnStartup]
public static class ModCompat
{
  public static readonly bool AllowTool = IsModActive("UnlimitedHugs.AllowTool");
  public static readonly bool BillDoorsFramework = IsModActive("3HSTltd.Framework");
  public static readonly bool CombatExtended = IsModActive("CETeam.CombatExtended") || IsModActive("CETeam.CombatExtended_steam");
  public static readonly bool ColonyGroups = IsModActive("DerekBickley.LTOColonyGroupsFinal");
  public static readonly bool DeepStorage = IsModActive("LWM.DeepStorage");
  public static readonly bool Fortified = IsModActive("AOBA.Framework");
  public static readonly bool DrakkenLaserDrill = IsModActive("MYDE.DrakkenLaserDrill") || IsModActive("Mlie.DrakkenLaserDrill");
  public static readonly bool DrillTurret = IsModActive("Mlie.MiningCoDrillTurret");
  public static readonly bool ExosuitFramework = IsModActive("Aoba.Exosuit.Framework");
  public static readonly bool GiantImperialTurret = IsModActive("XMB.Giantimperialcannonturret.MO");
  public static readonly bool Gunplay = IsModActive("automatic.gunplay");
  public static readonly bool HospitalityCasino = IsModActive("Adamas.HospitalityCasino");
  public static readonly bool IRBM = IsModActive("kazepsi.irbm");
  public static readonly bool MuzzleFlash = IsModActive("IssacZhuang.MuzzleFlash");
  public static readonly bool ProjectRimFactory = IsModActive("spdskatr.projectrimfactory");
  public static readonly bool SmarterConstruction = IsModActive("dhultgren.smarterconstruction");
  public static readonly bool TabulaRasa = IsModActive("neronix17.toolbox");
  public static readonly bool VFEArchitect = IsModActive("VanillaExpanded.VFEArchitect");
  public static readonly bool VPsyE = IsModActive("VanillaExpanded.VPsycastsE");
  public static readonly bool VGE = IsModActive("vanillaexpanded.gravship");
  public static readonly bool VQEGenerator = IsModActive("vanillaquestsexpanded.generator");
  public static readonly bool Vivi = IsModActive("gguake.race.vivi");
  public static readonly bool WASDedPawn = IsModActive("addvans.WASDedPawn");
  public static readonly bool WhileYoureUp = IsModActive("CodeOptimist.JobsOfOpportunity") || IsModActive("zsbk.patch16.whileyoureup");
  public static readonly bool WVCWorkModes = IsModActive("wvc.sergkart.biotech.MoreMechanoidsWorkModes");
  public static readonly bool YayosCombat3 = IsModActive("Mlie.YayosCombat3");
  public static readonly bool PickUpAndHaul = IsModActive("Mehni.PickUpAndHaul");
  public static readonly bool PickUpAndHaulContinued = IsModActive("Memegoddess.PickUpAndHaul");
  public static readonly bool TextTool = IsModActive("ferny.TextTool");
  public static readonly bool TraderShips = IsModActive("automatic.traderships");
  public static readonly bool NightmareCore = IsModActive("Nightmare.Core");
  public static readonly bool SmartPistol = IsModActive("rabiosus.smartpistol");
  public static readonly bool RealFogOfWar = IsModActive("Mlie.NWNRealFogOfWar");
  public static readonly bool RimWorldOfMagic = IsModActive("Torann.ARimworldOfMagic");
  public static readonly bool CeleTech = IsModActive("TOT.CeleTech.MKIII");
  public static readonly bool PenTool = IsModActive("rabiosus.pentool");
  public static readonly bool PerspectiveShift = IsModActive("ferny.PerspectiveShift");
  public static readonly bool PauseOtherSettlements = IsModActive("esvn.PauseOtherSettlementsSimulation") || IsModActive("Kechna.PauseSettlementsFix");
  public static readonly bool AnimalCages = IsModActive("zal.animalcages");
  public static readonly bool AutoApparelPickup = IsModActive("Scorpio.AutoApparelPickup");
  public static readonly bool JustLeaveAlready = IsModActive("Timuttie.JustLeaveAlready.fork.mitasamodel");

  static ModCompat()
  {
    if (UnitTestDetector.IsTestingContext)
    {
      CctorException = new ThreadLocal<Exception>();
      return;
    }
    foreach (var type in AccessTools.InnerTypes(typeof(ModCompat)))
    {
      RuntimeHelpers.RunClassConstructor(type.TypeHandle);
    }
  }

  [UsedImplicitly] internal static ThreadLocal<Exception> CctorException { get; private set; }

  internal static bool AnyNull(params object[] args)
  {
    for (var i = 0; i < args.Length; i++)
    {
      if (args[i] is null)
      {
        LogError(new Exception($"Argument {i} is null."));
        return true;
      }
    }

    return false;
  }

  internal static void LogIncompat(string modName)
  {
    if (!UnitTestDetector.IsTestingContext)
      LogError(new Exception($"{modName} compatibility is broken."));
  }

  internal static bool IsModActive(string id)
  {
    return UnitTestDetector.IsTestingContext || ModsConfig.IsActive(id) || ModsConfig.IsActive(id + ModMetaData.SteamModPostfix);
  }

  private static void LogError(Exception ex)
  {
    if (UnitTestDetector.IsTestingContext)
    {
      CctorException.Value = ex;
      return;
    }
    VMF_Log.Error(ex.Message);
  }

  public abstract class CompatBase
  {
    protected virtual bool ShouldDrawSectionLayers => false;
    
    public virtual void DrawSectionLayers(VehicleSectionLayerManager component, Section section, Vector3 drawPos,
      Rot8 rot, float angle)
    {
    }
  }
  
  public abstract class CompatBase<T> : CompatBase where T : CompatBase<T>, new()
  {
    // ReSharper disable once StaticMemberInGenericType
    public static bool Active { get; protected set; }
    
    protected static void Initialize(string packageId, Action initialize, params ReadOnlySpan<string> alternativeIds)
    {
      Active = IsModActive(packageId);
      if (!Active && !alternativeIds.IsEmpty)
      {
        foreach (var alternativeId in alternativeIds)
        {
          if (IsModActive(alternativeId))
          {
            Active = true;
            break;
          }
        }
      }
      
      if (Active)
      {
        try
        {
          initialize?.Invoke();
        }
        catch (Exception ex)
        {
          LogError(ex);
          Active = false;
        }
        finally
        {
          if (AnyNull(AccessTools.GetDeclaredFields(typeof(T)).Select(f => f.GetValue(null))))
          {
            LogIncompat(typeof(T).Name);
            Active = false;
          }
        }
      }

      var t = new T();
      if (Active && t.ShouldDrawSectionLayers)
      {
        VehicleSectionLayerManager.CompatClassesForDrawLayers.Add(t);
      }
    }
  }

  public static class VehicleFramework
  {
    public const string HarmonyId = "SmashPhil.VehicleFramework";

    public static readonly AccessTools.FieldRef<CompFueledTravel, CompPower> connectedPower;
    public static readonly AccessTools.StructFieldRef<MapGridOwners.PathConfig, VehicleDef> vehicleDef;

    static VehicleFramework()
    {
      if (!UnitTestDetector.IsTestingContext)
      {
        connectedPower = AccessTools.FieldRefAccess<CompFueledTravel, CompPower>(nameof(connectedPower));
        vehicleDef = AccessTools.StructFieldRefAccess<MapGridOwners.PathConfig, VehicleDef>(nameof(vehicleDef));
        if (AnyNull(connectedPower, vehicleDef))
        {
          LogIncompat("Vehicle Framework");
        }
      }
    }
  }

  public class AdaptiveStorage : CompatBase<AdaptiveStorage>
  {
    public static Type ThingClass { get; private set; }
    public static FastInvokeHandler Renderer { get; private set; }
    public static FastInvokeHandler SetAllPrintDatasDirty { get; private set; }
    private static Dictionary<Type, bool> SameOrSubClassDic { get; set; }

    static AdaptiveStorage()
    {
      Initialize("adaptive.storage.framework", () =>
      {
        ThingClass = AccessTools.TypeByName("AdaptiveStorage.ThingClass");
        Renderer = MethodInvoker.GetHandler(AccessTools.PropertyGetter(ThingClass, nameof(Renderer)));
        SetAllPrintDatasDirty =
          MethodInvoker.GetHandler(AccessTools.Method("AdaptiveStorage.StorageRenderer:SetAllPrintDatasDirty"));
        SameOrSubClassDic = [];
      });
    }

    public static bool IsAdaptiveStorageClass(Type type)
    {
      if (!SameOrSubClassDic.TryGetValue(type, out var result))
      {
        SameOrSubClassDic[type] = result = type.SameOrSubclassOf(ThingClass);
      }

      return result;
    }
  }

  public class CallTradeShips : CompatBase<CallTradeShips>
  {
    public static Type Job_CallTradeShip { get; private set; }
    public static AccessTools.FieldRef<Job, TraderKindDef> TraderKindDef { get; private set; }
    public static AccessTools.FieldRef<Job, int> TraderKind { get; private set; }

    static CallTradeShips()
    {
      Initialize("calltradeships.kv.rw", () =>
      {
        Job_CallTradeShip =
          GenTypes.GetTypeInAnyAssembly("CallTradeShips.Job_CallTradeShip", nameof(CallTradeShips));
        TraderKindDef = AccessTools.FieldRefAccess<TraderKindDef>(Job_CallTradeShip, nameof(TraderKindDef));
        TraderKind = AccessTools.FieldRefAccess<int>(Job_CallTradeShip, nameof(TraderKind));
      });
    }
  }

  public class DubsBadHygiene : CompatBase<DubsBadHygiene>
  {
    public static bool LiteMode { get; private set; }
    public static Type SectionLayer_ThingsSewagePipe { get; private set; }
    public static Type SectionLayer_SewagePipeOverlay { get; private set; }
    public static Type SectionLayer_AirDuctOverlay { get; private set; }
    public static Type SectionLayer_Irrigation { get; private set; }
    public static Type SectionLayer_FertilizerGrid { get; private set; }
    public static Type CompProperties_Pipe { get; private set; }
    public static AccessTools.FieldRef<object, int> CompProperties_Pipe_mode { get; private set; }
    public static AccessTools.FieldRef<object, int> SectionLayer_PipeOverlay_mode { get; private set; }
    
    static DubsBadHygiene()
    {
      Initialize("Dubwise.DubsBadHygiene", () =>
      {
        Patch_JobGiver_Work_PawnCanUseWorkGiver.NoNeedVirtualMapTransferList.Add(
          GenTypes.GetTypeInAnyAssembly("DubsBadHygiene.WorkGiver_PlaceFertilizer", nameof(DubsBadHygiene)));

        LiteMode = (bool)AccessTools.PropertyGetter("DubsBadHygiene.Settings:LiteMode").Invoke(null, null)!;
        if (LiteMode) return;

        SectionLayer_ThingsSewagePipe = GenTypes.GetTypeInAnyAssembly("DubsBadHygiene.SectionLayer_SewagePipeOverlay", nameof(DubsBadHygiene));
        if (SectionLayer_ThingsSewagePipe != null)
        {
          VehicleSectionLayerManager.OrientedSectionLayerTypes.Add(SectionLayer_ThingsSewagePipe);
        }
        SectionLayer_SewagePipeOverlay = GenTypes.GetTypeInAnyAssembly("DubsBadHygiene.SectionLayer_SewagePipeOverlay", nameof(DubsBadHygiene));
        SectionLayer_AirDuctOverlay = GenTypes.GetTypeInAnyAssembly("DubsBadHygiene.SectionLayer_AirDuctOverlay", nameof(DubsBadHygiene));
        SectionLayer_Irrigation = GenTypes.GetTypeInAnyAssembly("DubsBadHygiene.SectionLayer_Irrigation", nameof(DubsBadHygiene));
        SectionLayer_FertilizerGrid = GenTypes.GetTypeInAnyAssembly("DubsBadHygiene.SectionLayer_FertilizerGrid", nameof(DubsBadHygiene));
        CompProperties_Pipe = GenTypes.GetTypeInAnyAssembly("DubsBadHygiene.CompProperties_Pipe", nameof(DubsBadHygiene));
        CompProperties_Pipe_mode = AccessTools.FieldRefAccess<int>(CompProperties_Pipe, "mode");
        SectionLayer_PipeOverlay_mode = AccessTools.FieldRefAccess<int>("DubsBadHygiene.SectionLayer_PipeOverlay:mode");
      }, "Dubwise.DubsBadHygiene.Lite");
    }
    
    protected override bool ShouldDrawSectionLayers => !LiteMode;

    public override void DrawSectionLayers(VehicleSectionLayerManager component, Section section, Vector3 drawPos,
      Rot8 rot, float angle)
    {
      var selDesignator = Find.DesignatorManager.SelectedDesignator;
      var sewagePipeOverlay = component.GetLayer(section, SectionLayer_SewagePipeOverlay, default);
      var airDuctOverlay = component.GetLayer(section, SectionLayer_AirDuctOverlay, default);
      CompProperties compProperties;
      if (selDesignator is Designator_Build { PlacingDef: ThingDef thingDef } &&
          (compProperties =
            thingDef.comps.Find(c => CompProperties_Pipe?.IsAssignableFrom(c.GetType()) ?? false)) !=
          null)
      {
        var mode = CompProperties_Pipe_mode(compProperties);
        if (sewagePipeOverlay is not null & SectionLayer_PipeOverlay_mode(sewagePipeOverlay) == mode)
        {
          component.DrawLayer(section, SectionLayer_SewagePipeOverlay, drawPos.Yto0(), rot, angle);
        }

        if (airDuctOverlay is not null && SectionLayer_PipeOverlay_mode(airDuctOverlay) == mode)
        {
          component.DrawLayer(section, SectionLayer_AirDuctOverlay, drawPos.Yto0(), rot, angle);
        }

        if (Time.frameCount % 120 == 0)
        {
          component.GetLayer(section, SectionLayer_SewagePipeOverlay, rot)?.Regenerate();
          component.GetLayer(section, SectionLayer_AirDuctOverlay, rot)?.Regenerate();
        }
      }

      component.DrawLayer(section, SectionLayer_Irrigation, drawPos.Yto0(), rot, angle);
      component.DrawLayer(section, SectionLayer_FertilizerGrid, drawPos.Yto0(), rot, angle);
    }
  }

  public class Rimefeller : CompatBase<Rimefeller>
  {
    public static Type SectionLayer_SewagePipe { get; private set; }
    public static Type SectionLayer_ThingsPipe { get; private set; }
    public static Type XSectionLayer_Napalm { get; private set; }
    public static Type XSectionLayer_OilSpill { get; private set; }
    public static Type CompProperties_Pipe { get; private set; }
    public static AccessTools.FieldRef<object, int> CompProperties_Pipe_mode { get; private set; }
    public static AccessTools.FieldRef<object, int> SectionLayer_PipeOverlay_mode { get; private set; }

    static Rimefeller()
    {
      Initialize("Dubwise.Rimefeller", () =>
      {
        SectionLayer_SewagePipe = GenTypes.GetTypeInAnyAssembly("Rimefeller.SectionLayer_SewagePipe", nameof(Rimefeller));
        SectionLayer_ThingsPipe = GenTypes.GetTypeInAnyAssembly("Rimefeller.SectionLayer_ThingsPipe", nameof(Rimefeller));
        if (SectionLayer_ThingsPipe != null)
        {
          VehicleSectionLayerManager.OrientedSectionLayerTypes.Add(SectionLayer_ThingsPipe);
        }
        XSectionLayer_Napalm = GenTypes.GetTypeInAnyAssembly("Rimefeller.XSectionLayer_Napalm", nameof(Rimefeller));
        XSectionLayer_OilSpill = GenTypes.GetTypeInAnyAssembly("Rimefeller.XSectionLayer_OilSpill", nameof(Rimefeller));
        CompProperties_Pipe = GenTypes.GetTypeInAnyAssembly("Rimefeller.CompProperties_Pipe", nameof(Rimefeller));
        CompProperties_Pipe_mode = AccessTools.FieldRefAccess<int>(CompProperties_Pipe, "mode");
        SectionLayer_PipeOverlay_mode = AccessTools.FieldRefAccess<int>("Rimefeller.SectionLayer_PipeOverlay:mode");
      });
    }

    protected override bool ShouldDrawSectionLayers => true;
    
    public override void DrawSectionLayers(VehicleSectionLayerManager component, Section section, Vector3 drawPos,
      Rot8 rot, float angle)
    {
      var selDesignator = Find.DesignatorManager.SelectedDesignator;
      var sewagePipeOverlay = component.GetLayer(section, SectionLayer_SewagePipe, rot);
      CompProperties compProperties;
      if (selDesignator is Designator_Build { PlacingDef: ThingDef thingDef } &&
          (compProperties =
            thingDef.comps.Find(c => CompProperties_Pipe?.IsAssignableFrom(c.GetType()) ?? false)) != null)
      {
        var mode = CompProperties_Pipe_mode(compProperties);
        if (sewagePipeOverlay != null & SectionLayer_PipeOverlay_mode(sewagePipeOverlay) == mode)
        {
          component.DrawLayer(section, SectionLayer_SewagePipe, drawPos.Yto0(), rot, angle);
        }

        if (Time.frameCount % 120 == 0)
        {
          component.GetLayer(section, SectionLayer_SewagePipe, rot)?.Regenerate();
        }
      }

      component.DrawLayer(section, XSectionLayer_Napalm, drawPos, rot, angle);
      component.DrawLayer(section, XSectionLayer_OilSpill, drawPos, rot, angle);
      component.DrawLayer(section, SectionLayer_ThingsPipe, drawPos, rot, angle);
    }
  }

  public class DefenseGrid : CompatBase<DefenseGrid>
  {
    public static Type SectionLayer_DefenseGridOverlay { get; private set;}
    public static Type CompDefenseConduit { get; private set;}
    public static Type Designator_DeconstructConduit { get; private set;}
    public static Type InterceptorMapComponent { get; private set;}
    public static AccessTools.FieldRef<MapComponent, IList> grids { get; private set;}
    public static AccessTools.FieldRef<object, MapComponent> mapComponent { get; private set;}
    public static FastInvokeHandler RepaintGrid { get; private set;}
    public static FastInvokeHandler UnpaintGrid { get; private set;}

    static DefenseGrid()
    {
      Initialize("Aelanna.EccentricTech.DefenseGrid", () =>
      {
        SectionLayer_DefenseGridOverlay = AccessTools.TypeByName("EccentricDefenseGrid.SectionLayer_DefenseGridOverlay");
        CompDefenseConduit = AccessTools.TypeByName("EccentricDefenseGrid.CompDefenseConduit");
        Designator_DeconstructConduit = AccessTools.TypeByName("EccentricDefenseGrid.Designator_DeconstructConduit");
        InterceptorMapComponent = GenTypes.GetTypeInAnyAssembly("EccentricProjectiles.InterceptorMapComponent", "EccentricProjectiles");
        grids = AccessTools.FieldRefAccess<IList>(InterceptorMapComponent, nameof(grids));
        var t_InterceptorGrid = GenTypes.GetTypeInAnyAssembly("EccentricProjectiles.InterceptorGrid", "EccentricProjectiles");
        mapComponent = AccessTools.FieldRefAccess<MapComponent>(t_InterceptorGrid, nameof(mapComponent));
        RepaintGrid = MethodInvoker.GetHandler(AccessTools.Method(InterceptorMapComponent, nameof(RepaintGrid)));
        UnpaintGrid = MethodInvoker.GetHandler(AccessTools.Method(InterceptorMapComponent, nameof(UnpaintGrid)));
        VehiclePawnWithMap.ModCompatEvents += vehicle =>
        {
          vehicle.AddEvent(VehicleEventDefOf.PositionChanged, () => Repaint(vehicle));
          vehicle.AddEvent(VehicleEventDefOf.Spawned, () => FrameDelay.DelayOne(Repaint, vehicle));
          vehicle.AddEvent(VehicleEventDefOf.Despawned, () => Unpaint(vehicle));
        };
        return;

        static void Repaint(VehiclePawnWithMap vehicle)
        {
          if (vehicle.Map?.GetComponent(InterceptorMapComponent) is not { } component) return;
          foreach (var grid in grids(component))
          {
            UnpaintGrid(component, SingleParam.Get(grid));
          }
        }
        static void Unpaint(VehiclePawnWithMap vehicle)
        {
          if (vehicle.Map?.GetComponent(InterceptorMapComponent) is not { } component) return;
          foreach (var grid in grids(component))
          {
            UnpaintGrid(component, SingleParam.Get(grid));
          }
        }
      });
    }

    protected override bool ShouldDrawSectionLayers => true;
    
    public override void DrawSectionLayers(VehicleSectionLayerManager component, Section section, Vector3 drawPos,
      Rot8 rot, float angle)
    {
      var selDesignator = Find.DesignatorManager.SelectedDesignator;
      if (selDesignator is Designator_Build { PlacingDef: ThingDef thingDef } &&
          thingDef.HasComp(CompDefenseConduit) ||
          Designator_DeconstructConduit.IsInstanceOfType(selDesignator))
      {
        component.DrawLayer(section, SectionLayer_DefenseGridOverlay, drawPos.Yto0(), rot, angle);
      }
    }
  }

  public class MeleeAnimation : CompatBase<MeleeAnimation>
  {
    public static AccessTools.FieldRef<object, Map> AnimRenderer_Map { get; private set;}
    public static AccessTools.FieldRef<object, Matrix4x4> AnimRenderer_RootTransform { get; private set;}
    public static AccessTools.FieldRef<object, Def> AnimRenderer_Def { get; private set;}
    public static AccessTools.FieldRef<Def, IReadOnlyList<object>> AnimRenderer_cellData { get; private set;}
    public static MethodInfo m_GetWorldPosition { get; private set;}
    public static MethodInfo m_GetWorldPositionOffset { get; private set;}

    static MeleeAnimation()
    {
      Initialize("co.uk.epicguru.meleeanimation", () =>
      {
        AnimRenderer_Map = AccessTools.FieldRefAccess<Map>("AM.AnimRenderer:Map");
        AnimRenderer_RootTransform = AccessTools.FieldRefAccess<Matrix4x4>("AM.AnimRenderer:RootTransform");
        AnimRenderer_Def = AccessTools.FieldRefAccess<Def>("AM.AnimRenderer:Def");
        AnimRenderer_cellData = AccessTools.FieldRefAccess<IReadOnlyList<object>>("AM.AnimDef:cellData");
        m_GetWorldPosition = AccessTools.Method("AnimPartSnapshot:GetWorldPosition");
        m_GetWorldPositionOffset = ((Delegate)Patch_AnimRenderer_DrawPawns.GetWorldPositionOffset).Method;
      });
    }
  }

  public class UFHeavyIndustries : CompatBase<UFHeavyIndustries>
  {
    public static Func<IntVec3, Map, Thing, DamageDef, bool> BombardmentIntercept { get; private set; }
    public static Func<Projectile, bool> OverheadIntercept { get; private set; }
    public static ProjectileInterceptor ProjectileInterceptor { get; private set; }
    public static FastInvokeHandler TraceBeam { get; private set; }
    public static FastInvokeHandler ShieldGridHasDevices { get; private set; }
    public static FastInvokeHandler UpdateShieldNetwork { get; private set; }
    public static FastInvokeHandler ReindexShieldNetwork { get; private set; }
    public static Type ShieldGridType { get; private set; }

    static UFHeavyIndustries()
    {
      Initialize("KindSeal.LOL", () =>
      {
        BombardmentIntercept = AccessTools.MethodDelegate<Func<IntVec3, Map, Thing, DamageDef, bool>>(
          AccessTools.Method("DeflectorShields.BombardmentInterception:TryIntercept")
          ?? throw new MissingMethodException("DeflectorShields.BombardmentInterception", "TryIntercept"));
        OverheadIntercept = AccessTools.MethodDelegate<Func<Projectile, bool>>(
          AccessTools.Method("DeflectorShields.OverheadLandingInterception:Prefix")
          ?? throw new MissingMethodException("DeflectorShields.OverheadLandingInterception", "Prefix"));
        var projectilePrefix = AccessTools.Method("DeflectorShields.ProjectileInterception:Prefix")
          ?? throw new MissingMethodException("DeflectorShields.ProjectileInterception", "Prefix");
        var projectilePostfix = AccessTools.Method("DeflectorShields.ProjectileInterception:Postfix")
          ?? throw new MissingMethodException("DeflectorShields.ProjectileInterception", "Postfix");
        var projectileFinalizer = AccessTools.Method("DeflectorShields.ProjectileInterception:Finalizer")
          ?? throw new MissingMethodException("DeflectorShields.ProjectileInterception", "Finalizer");
        TraceBeam = MethodInvoker.GetHandler(
          AccessTools.Method("DeflectorShields.BeamInterception:Trace")
          ?? throw new MissingMethodException("DeflectorShields.BeamInterception", "Trace"));
        ShieldGridType = GenTypes.GetTypeInAnyAssembly("DeflectorShields.ShieldGrid", "DeflectorShields")
                         ?? throw new TypeLoadException("DeflectorShields.ShieldGrid");
        ShieldGridHasDevices = MethodInvoker.GetHandler(
          AccessTools.PropertyGetter(ShieldGridType, "HasDevices")
          ?? throw new MissingMemberException("DeflectorShields.ShieldGrid", "HasDevices"));
        UpdateShieldNetwork = MethodInvoker.GetHandler(
          AccessTools.Method("DeflectorShields.ShieldNetwork:Update")
          ?? throw new MissingMethodException("DeflectorShields.ShieldNetwork", "Update"));
        ReindexShieldNetwork = MethodInvoker.GetHandler(
          AccessTools.Method(ShieldGridType, "Reindex")
          ?? throw new MissingMethodException("DeflectorShields.ShieldGrid", "Reindex"));
        ProjectileInterceptor = ProjectileInterceptors.Register(projectilePrefix, projectilePostfix, projectileFinalizer,
          projectile => Patches_UFHeavyIndustries.HasShieldDevices(projectile.TargetMapOrMap));
        Patch_Bombardment_TryDoExplosion.Prefixes.Add(Patches_UFHeavyIndustries.InterceptBombardment);
      });
    }
  }

  public class CeleTechCompat : CompatBase<CeleTechCompat>
  {
    static CeleTechCompat()
    {
      Initialize("TOT.CeleTech.MKIII", () =>
        ProjectileInterceptors.Register(((Delegate)InterceptProjectile).Method, null, null, priority: Priority.High));
    }

    private static bool InterceptProjectile(Projectile __instance, Vector3 lastExactPos, Vector3 newExactPos,
      ref bool __result)
    {
      // The original prefix also returns false for an unintercepted zero-length path.
      return Patch_CheckForFreeInterceptBetween_Prefix.PrefixPatch(__instance, lastExactPos, newExactPos, ref __result)
             || !__result;
    }
  }

  public class TabulaRasaCompat : CompatBase<TabulaRasaCompat>
  {
    static TabulaRasaCompat()
    {
      Initialize("neronix17.toolbox", () =>
        ProjectileInterceptors.Register(null,
          ((Delegate)Patch_Patch_Projectile_CheckForFreeInterceptBetween_Postfix.PostfixPatch).Method, null,
          priority: Priority.High));
    }
  }

  public class MiscRobots : CompatBase<MiscRobots>
  {
    public static Type X2_AIRobot { get; private set; }
    public static AccessTools.FieldRef<Pawn, Building> rechargeStation { get; private set;}

    static MiscRobots()
    {
      Initialize("Haplo.Miscellaneous.Robots", () =>
      {
        X2_AIRobot = GenTypes.GetTypeInAnyAssembly("AIRobot.X2_AIRobot", "AIRobot");
        rechargeStation = AccessTools.FieldRefAccess<Building>("AIRobot.X2_AIRobot:rechargeStation");
      });
    }
  }

  public class VFECore : CompatBase<VFECore>
  {
    public static Type PipeNetDef { get; private set; }
    public static Type SectionLayer_Resource { get; private set;}
    public static FastInvokeHandler ShouldDraw { get; private set;}
    public static AccessTools.FieldRef<Def> pipeNetDef { get; private set;}

    private static Def pipeNet;

    static VFECore()
    {
      Initialize("OskarPotocki.VanillaFactionsExpanded.Core", () =>
      {
        PipeNetDef = GenTypes.GetTypeInAnyAssembly("PipeSystem.PipeNetDef");
        SectionLayer_Resource = GenTypes.GetTypeInAnyAssembly("PipeSystem.SectionLayer_Resource", "PipeSystem");
        ShouldDraw = MethodInvoker.GetHandler(AccessTools.PropertyGetter(SectionLayer_Resource, nameof(ShouldDraw)));
        pipeNetDef = AccessTools.StaticFieldRefAccess<Def>(AccessTools.Field(SectionLayer_Resource, "pipeNet"));
      });
    }
    
    protected override bool ShouldDrawSectionLayers => true;

    public override void DrawSectionLayers(VehicleSectionLayerManager component, Section section, Vector3 drawPos,
      Rot8 rot, float angle)
    {
      var layer = component.GetLayer(section, SectionLayer_Resource, rot);
      if (layer != null && (bool)ShouldDraw(layer))
      {
        var curPipeNetDef = pipeNetDef();
        if (pipeNet != curPipeNetDef)
        {
          pipeNet = curPipeNetDef;
          if (component.map.IsVehicleMapOf(out var vehicle))
            vehicle.CurrentLevel.mapDrawer.WholeMapChanged(455UL);
        }

        VehicleSectionLayerManager.DrawLayer(layer, drawPos, angle);
      }
    }
  }

  public class VFESecurity : CompatBase<VFESecurity>
  {
    public static AccessTools.FieldRef<object, GlobalTargetInfo> worldTarget { get; private set;}
    public static AccessTools.FieldRef<object, int> worldMapAttackRange { get; private set;}

    static VFESecurity()
    {
      Initialize("VanillaExpanded.VFESecurity", () =>
      {
        worldTarget = AccessTools.FieldRefAccess<GlobalTargetInfo>("VFESecurity.CompWorldArtillery:worldTarget");
        worldMapAttackRange = AccessTools.FieldRefAccess<int>("VFESecurity.CompProperties_WorldArtillery:worldMapAttackRange");
      });
    }
  }

  public class VFEFactory : CompatBase<VFEFactory>
  {
    static VFEFactory()
    {
      Initialize("VanillaExpanded.VFEFactory", () => { });
    }
  }

  public class VanillaVehiclesExpanded : CompatBase<VanillaVehiclesExpanded>
  {
    public static AccessTools.FieldRef<CompProperties, float> refuelAmountPerTick { get; private set;}

    static VanillaVehiclesExpanded()
    {
      Initialize("OskarPotocki.VanillaVehiclesExpanded", () =>
      {
        refuelAmountPerTick = AccessTools.FieldRefAccess<float>("VanillaVehiclesExpanded.CompProperties_RefuelingPump:refuelAmountPerTick");
      });
    }
  }

  public class VanillaTemperatureExpanded : CompatBase<VanillaTemperatureExpanded>
  {
    public static Type ProxyHeatManager { get; private set; }
    public static FastInvokeHandler RemoveComp { get; private set; }

    static VanillaTemperatureExpanded()
    {
      Initialize("VanillaExpanded.Temperature", () =>
      {
        ProxyHeatManager = GenTypes.GetTypeInAnyAssembly("ProxyHeat.ProxyHeatManager", "ProxyHeat");
        RemoveComp = MethodInvoker.GetHandler(AccessTools.Method(ProxyHeatManager, nameof(RemoveComp)));
      });
    }
  }

  public class EnergyShield : CompatBase<EnergyShield>
  {
    public static Type Building_Shield { get; private set;}
    public static bool CECompat { get; private set;}

    static EnergyShield()
    {
      Initialize("zhuzi.AdvancedEnergy.Shields", () =>
      {
        Building_Shield = AccessTools.TypeByName("zhuzi.AdvancedEnergy.Shields.Shields.Building_Shield");
        CECompat = IsModActive("cn.zhuzijun.EnergyShieldCECompat");
      });
    }
  }

  public class Aquariums : CompatBase<Aquariums>
  {
    public static FastInvokeHandler CurrentTank { get; private set;}

    static Aquariums()
    {
      Initialize("Nightmare.Aquariums", () =>
      {
        CurrentTank =
          MethodInvoker.GetHandler(AccessTools.PropertyGetter("Aquariums.AquariumFish:CurrentTank"));
      });
    }
  }

  public class AsAboveSoBelow : CompatBase<AsAboveSoBelow>
  {
    public const string HarmonyId = "astryl.asabovesobelow";
    public static PropertyInfo Settings;
    public static FieldInfo upperLevels;
    public static Func<int, int> SlotFor;
    public static FieldInfo pending;
    public static ConstructorInfo PendingLayout;
    public static FieldInfo layout_bandCount;
    public static FieldInfo layout_bandHeight;
    public static Func<Map, MapComponent> CompOf;
    public static AccessTools.FieldRef<MapComponent, int> map_surfaceBand;
    public static AccessTools.FieldRef<MapComponent, int> map_bandCount;
    public static Func<MapComponent, bool> Banded;
    public static Func<MapComponent, int> Slot;
    public static Func<MapComponent, IntVec3, int> BandOf;
    public static Func<MapComponent, IntVec3, int, IntVec3> Translate;
    public static Func<MapComponent, int, bool> IsOpen;
    public static Func<Map, int> CurrentBand;
    public static Func<Map, int, CellRect> RectOfBand;
    public delegate bool GetBandRect(Map map, IntVec3 c, out CellRect band);
    public static GetBandRect TryBandRectOf;
    public static FastInvokeHandler TryResolveVisibleBelow;
    public static Lazy<TerrainDef> AB_OpenAir;
    public static Lazy<TerrainDef> AB_RoofSurface;
    
    static AsAboveSoBelow()
    {
      Initialize("astryl.AsAboveSoBelow2", () =>
      {
        Settings = AccessTools.Property("AsAboveSoBelow.ABMod:Settings");
        upperLevels = AccessTools.Field("AsAboveSoBelow.ABSettings:upperLevels");
        SlotFor = AccessTools.MethodDelegate<Func<int, int>>("AsAboveSoBelow.ABBandMap:SlotFor");
        pending = AccessTools.Field("AsAboveSoBelow.ABBandedGeneration:pending");
        var t_PendingLayout = GenTypes.GetTypeInAnyAssembly("AsAboveSoBelow.ABBandedGeneration+PendingLayout");
        PendingLayout = AccessTools.Constructor(t_PendingLayout);
        layout_bandCount = AccessTools.Field(t_PendingLayout, "bandCount");
        layout_bandHeight = AccessTools.Field(t_PendingLayout, "bandHeight");
        CompOf = AccessTools.MethodDelegate<Func<Map, MapComponent>>("AsAboveSoBelow.ABBands:CompOf");
        map_surfaceBand = AccessTools.FieldRefAccess<int>("AsAboveSoBelow.ABBandMap:surfaceBand");
        map_bandCount = AccessTools.FieldRefAccess<int>("AsAboveSoBelow.ABBandMap:bandCount");
        var handler = MethodInvoker.GetHandler(AccessTools.PropertyGetter("AsAboveSoBelow.ABBandMap:Banded"));
        Banded = component => (bool)handler(component);
        var handler2 = MethodInvoker.GetHandler(AccessTools.PropertyGetter("AsAboveSoBelow.ABBandMap:Slot"));
        Slot = component => (int)handler2(component);
        var handler3 = MethodInvoker.GetHandler(AccessTools.Method("AsAboveSoBelow.ABBandMap:BandOf"));
        BandOf = (component, c) => (int)handler3(component, Params<ValueTuple<IntVec3>>.Get(new ValueTuple<IntVec3>(c)));
        var handler4 = MethodInvoker.GetHandler(AccessTools.Method("AsAboveSoBelow.ABBandMap:Translate"));
        Translate = (component, c, toBand) => (IntVec3)handler4(component, Params<(IntVec3, int)>.Get((c, toBand)));
        var handler5 = MethodInvoker.GetHandler(AccessTools.Method("AsAboveSoBelow.ABBandMap:IsOpen"));
        IsOpen = (component, delta) => (bool)handler5(component, Params<ValueTuple<int>>.Get(new ValueTuple<int>(delta)));
        CurrentBand = AccessTools.MethodDelegate<Func<Map, int>>("AsAboveSoBelow.ABBandView:CurrentBand");
        RectOfBand = AccessTools.MethodDelegate<Func<Map, int, CellRect>>("AsAboveSoBelow.ABBands:RectOfBand");
        TryBandRectOf = AccessTools.MethodDelegate<GetBandRect>("AsAboveSoBelow.ABBandSafety:TryBandRectOf");
        TryResolveVisibleBelow = MethodInvoker.GetHandler(AccessTools.Method("AsAboveSoBelow.ABBands:TryResolveVisibleBelow"));
        AB_OpenAir = new Lazy<TerrainDef>(() => DefDatabase<TerrainDef>.GetNamed("AB_OpenAir"));
        AB_RoofSurface = new Lazy<TerrainDef>(() => DefDatabase<TerrainDef>.GetNamed("AB_RoofSurface"));
      });
    }
    
    public static void UpperFloorAction<T>(Map map, Action<T, MapComponent, int> action, T args)
    {
      if (!Active || CompOf(map) is not { } comp || !Banded(comp)) return;
      
      for (var i = map_surfaceBand(comp) + 1; i < map_bandCount(comp); i++)
      {
        action(args, comp, i);
      }
    }

    public static void CopyBoolGrid(VehiclePawnWithMap vehicle, BoolGrid grid)
    {
      UpperFloorAction(vehicle.VehicleMap, static (state, _, i) =>
      {
        var origin = RectOfBand(state.vehicle.VehicleMap, i).Min;
        foreach (var c in state.vehicle.MapRect)
        {
          state.grid[c + origin] = state.grid[c];
        }
      }, (vehicle, grid));
    }

    public static void UnlockUpperCells(Map map, IntVec3 c)
    {
      var prev = c;
      UpperFloorAction(map, (_c, comp, i) =>
      {
        var c2 = Translate(comp, _c, i);
        var terrain = prev.Roofed(comp.map) ? AB_RoofSurface.Value : AB_OpenAir.Value;
        comp.map.terrainGrid.SetTerrain(c2, terrain);
        prev = c2;
      }, c);
    }
    
    public static void LockUpperCells(Map map, IntVec3 c)
    {
      UpperFloorAction(map, static (c, comp, i) =>
      {
        comp.map.terrainGrid.SetTerrain(Translate(comp, c, i), VMF_DefOf.VMF_ImpassableFloor);
      }, c);
    }

    public static float AltitudeOffset(int band) => Altitudes.AltInc * 10f * band;

    public static IntVec3 TranslateToThingBand(IntVec3 c, Thing thing)
    {
      if (!Active) return c;
      if (CompOf(thing.Map) is { } comp && Banded(comp))
      {
        return Translate(comp, c, BandOf(comp, thing.Position));
      }

      return c;
    }

    public static TargetBand? GetTargetBand(Thing thing)
    {
      if (!Active || thing is null) return null;

      var comp = CompOf(thing.Map);
      if (comp is null) return null;

      if (!Banded(comp)) return null;

      var band = BandOf(comp, thing.Position);
      if (band == map_surfaceBand(comp)) return null;

      return new TargetBand(comp, band);
    }

    public readonly struct TargetBand(MapComponent comp, int band)
    {
      public readonly MapComponent comp = comp;
      public readonly int band = band;
      public Map Map => comp.map;
    }
  }

  public class ResourceDeliveryHelper : CompatBase<ResourceDeliveryHelper>
  {
    public static Action<Thing, CellRect, Map, int> TryDisplayOverlay;

    static ResourceDeliveryHelper()
    {
      Initialize("ferny.ResourceDeliveryHelper", () =>
      {
        TryDisplayOverlay = AccessTools.MethodDelegate<Action<Thing, CellRect, Map, int>>("ResourceDeliveryHelper.ThingOverlays_ThingOverlaysOnGUI_Patch:TryDisplayOverlay");
      });
    }
  }

  public class Rimatomics : CompatBase<Rimatomics>
  {
    public static Type CompProperties_Pipe { get; private set;}
    public static AccessTools.FieldRef<object, int> CompProperties_Pipe_mode { get; private set;}
    public static AccessTools.FieldRef<object, int> SectionLayer_OverlayPipe_mode { get; private set;}
    public static List<Type> SectionLayer_OverlayPipes { get; private set;}
    public static Type Designator_RemovePipe { get; private set;}
    public static AccessTools.FieldRef<Designator, int> Designator_RemovePipe_RemovalMode { get; private set;}
    public static Type SectionLayer_ThingsPipe { get; private set;}
    public static Type BaseMissile { get; private set;}

    static Rimatomics()
    {
      Initialize("Dubwise.Rimatomics", () =>
      {
        var t_SectionLayer_OverlayPipe =
          GenTypes.GetTypeInAnyAssembly("Rimatomics.SectionLayer_OverlayPipe", nameof(Rimatomics));
        CompProperties_Pipe = GenTypes.GetTypeInAnyAssembly("Rimatomics.CompProperties_Pipe", nameof(Rimatomics));
        CompProperties_Pipe_mode = AccessTools.FieldRefAccess<int>(CompProperties_Pipe, "mode");
        SectionLayer_OverlayPipe_mode = AccessTools.FieldRefAccess<int>(t_SectionLayer_OverlayPipe, "mode");
        SectionLayer_OverlayPipes = t_SectionLayer_OverlayPipe.AllSubclassesNonAbstract();
        Designator_RemovePipe = GenTypes.GetTypeInAnyAssembly("Rimatomics.Designator_RemovePipe", nameof(Rimatomics));
        Designator_RemovePipe_RemovalMode = AccessTools.FieldRefAccess<int>(Designator_RemovePipe, "RemovalMode");
        SectionLayer_ThingsPipe = GenTypes.GetTypeInAnyAssembly("Rimatomics.SectionLayer_ThingsPipe", nameof(Rimatomics))
                                  ?? throw new TypeLoadException("Rimatomics.SectionLayer_ThingsPipe");
        BaseMissile = GenTypes.GetTypeInAnyAssembly("Rimatomics.BaseMissile", nameof(Rimatomics))
                      ?? throw new TypeLoadException("Rimatomics.BaseMissile");
        ProjectileInterceptors.Register(((Delegate)InterceptProjectile).Method, null, null, priority: Priority.High);
      });
    }

    private static bool InterceptProjectile(Projectile __instance, Vector3 lastExactPos, Vector3 newExactPos,
      ref bool __result)
    {
      // The original prefix also returns false for an unintercepted zero-length path.
      return Patch_Patch_HarmonyPatches_H_CheckForFreeInterceptBetween_Prefix.PrefixPatch(
        __instance, lastExactPos, newExactPos, ref __result) || !__result;
    }
    
    protected override bool ShouldDrawSectionLayers => true;

    public override void DrawSectionLayers(VehicleSectionLayerManager component, Section section, Vector3 drawPos,
      Rot8 rot, float angle)
    {
      var designator = Find.DesignatorManager.SelectedDesignator;
      if (designator?.GetType() == Designator_RemovePipe)
      {
        var mode = Designator_RemovePipe_RemovalMode(designator);
        foreach (var layer in SectionLayer_OverlayPipes)
        {
          if (mode == SectionLayer_OverlayPipe_mode(component.GetLayer(section, layer, rot)))
            component.DrawLayer(section, layer, drawPos, rot, angle);
        }
      }
      else if (designator is Designator_Build { PlacingDef: ThingDef thingDef })
      {
        foreach (var compProperties in thingDef.comps.Where(c =>
                   c.GetType().SameOrSubclassOf(CompProperties_Pipe)))
        {
          var mode = CompProperties_Pipe_mode(compProperties);
          foreach (var layer in SectionLayer_OverlayPipes)
          {
            if (mode == SectionLayer_OverlayPipe_mode(component.GetLayer(section, layer, rot)))
              component.DrawLayer(section, layer, drawPos, rot, angle);
          }
        }
      }

      component.DrawLayer(section, SectionLayer_ThingsPipe, drawPos, rot, angle);
    }
  }

  public class ReGrowth : CompatBase<ReGrowth>
  {
    static ReGrowth()
    {
      Initialize("ReGrowth.BOTR.Core", null);
    }
  }

  public class MultiFloors : CompatBase<MultiFloors>
  {
    public static Func<Map, Map> GroundMap { get; private set;}
    public static Func<Map, int> GetLevel { get; private set;}
    public static Action<Map> RevalidateLaunchSiteState { get; private set;}
    public static Type SectionLayer_LowerLevel { get; private set;}
    private static Func<Map, MapComponent> GetCachedLevelMapComp { get; set;}
    private static FastInvokeHandler GetOtherMapVerticallyOutwardFromCache { get; set;}

    private static readonly object MinusOne = -1;

    static MultiFloors()
    {
      Initialize("telardo.MultiFloors", () =>
      {
        GroundMap = AccessTools.MethodDelegate<Func<Map, Map>>("MultiFloors.HarmonyPatches.HarmonyPatch_CallBossGroupOnGround:GetGroundMap");
        GetLevel = AccessTools.MethodDelegate<Func<Map, int>>("MultiFloors.HarmonyPatches.HarmonyPatch_SortMapInColonistBarByLevel:GetLevel");
        RevalidateLaunchSiteState = AccessTools.MethodDelegate<Action<Map>>("MultiFloors.HarmonyPatches.HarmonyPatch_OnGravshipLaunch:RevalidateLaunchSiteState");
        SectionLayer_LowerLevel = GenTypes.GetTypeInAnyAssembly("MultiFloors.Maps.SectionLayer_LowerLevel", "MultiFloors.Maps");
        if (SectionLayer_LowerLevel is not null)
        {
          VehicleSectionLayerManager.OrientedSectionLayerTypes.Add(SectionLayer_LowerLevel);
        }
        GetCachedLevelMapComp = AccessTools.MethodDelegate<Func<Map, MapComponent>>(
          AccessTools.Method(
            typeof(MapComponentCache<>).MakeGenericType(GenTypes.GetTypeInAnyAssembly("MultiFloors.MF_LevelMapComp", nameof(MultiFloors))),
            "GetComponent",
            [typeof(Map)]));
        GetOtherMapVerticallyOutwardFromCache = MethodInvoker.GetHandler(AccessTools.Method("MultiFloors.LevelUtility:GetOtherMapVerticallyOutwardFromCache"));
      }, "telardo.MultiFloorsDev");
    }

    public static IEnumerable<Map> GetOtherLevels(Map map)
    {
      return (IEnumerable<Map>)GetOtherMapVerticallyOutwardFromCache(null,
        Params<ValueTuple<object, object, object>>.Get((map, GetCachedLevelMapComp(map), MinusOne)));
    }
    
    protected override bool ShouldDrawSectionLayers => true;

    public override void DrawSectionLayers(VehicleSectionLayerManager component, Section section, Vector3 drawPos,
      Rot8 rot, float angle)
    {
      if (component.map.IsVehicleMapOf(out var vehicle) && vehicle.CurrentLevel != vehicle.VehicleMap)
        component.DrawLayer(section, SectionLayer_LowerLevel, drawPos, rot, angle);
    }
  }
  
  public class SRALib : CompatBase<SRALib>
  {
    public static List<Type> Building_TurretGunHasSpeed;
    public static FastInvokeHandler GetTargetingCount;
    
    static SRALib()
    {
      Initialize("DiZhuan.SRALib", () =>
      {
        Building_TurretGunHasSpeed = [.. GenTypes.AllTypes.Where(t => t.Name == "Building_TurretGunHasSpeed")];
        GetTargetingCount = MethodInvoker.GetHandler(AccessTools.Method("SRA.MapComponent_LaserADSManager:GetTargetingCount"));
      });
    }
  }
  
  public class StackGap : CompatBase<StackGap>
  {
    public const string HarmonyId = "Andromeda.StackGap";

    static StackGap()
    {
      Initialize("Andromeda.StackGap", null);
    }
  }

  public static class ProgressionEducation
  {
    public const string HarmonyId = "ProgressionEducationMod";
  }

  public class ColonyManagerRedux : CompatBase<ColonyManagerRedux>
  {
    static ColonyManagerRedux()
    {
      Initialize("ilyvion.colonymanagerredux", () =>
      {
        var type = GenTypes.GetTypeInAnyAssembly("ColonyManagerRedux.WorkGiver_Manage", nameof(ColonyManagerRedux));
        if (type is not null)
          JobAcrossMapsUtility.WorkGiverClassesNeedWrap.Add(type);
        else LogIncompat(nameof(ColonyManagerRedux));
      });
    }
  }

  public static class GestaltEngine
  {
    public const string HarmonyId = "GestaltEngine.Mod";
  }

  public class PowerPoles : CompatBase<PowerPoles>
  {
    public static Type Building_LongDistancePower { get; private set; }
    public static Type Building_LongDistanceCabled { get; private set; }
    public static FastInvokeHandler IsLinkedTo { get; private set; }
    public static FastInvokeHandler TryRemoveLink { get; private set; }
    public static FastInvokeHandler GeneratePointsAsync { get; private set; }
    public static AccessTools.FieldRef<float> CableMaxDistance { get; private set; }
    public static AccessTools.FieldRef<Thing, IDictionary> connectionToPoints { get; private set; }

    static PowerPoles()
    {
      Initialize("co.uk.epicguru.rimforgepoles", () =>
      {
        Building_LongDistancePower = GenTypes.GetTypeInAnyAssembly("RimForge.Buildings.Building_LongDistancePower", "RimForge.Buildings");
        Building_LongDistanceCabled = GenTypes.GetTypeInAnyAssembly("RimForge.Buildings.Building_LongDistanceCabled", "RimForge.Buildings");
        IsLinkedTo = MethodInvoker.GetHandler(AccessTools.Method(Building_LongDistancePower, "IsLinkedTo"));
        TryRemoveLink = MethodInvoker.GetHandler(AccessTools.Method(Building_LongDistancePower, "TryRemoveLink"));
        GeneratePointsAsync = MethodInvoker.GetHandler(AccessTools.Method(Building_LongDistanceCabled, "GeneratePointsAsync"));
        CableMaxDistance = AccessTools.StaticFieldRefAccess<float>(AccessTools.Field("RimForge.PolesSettings.PolesModSettings:CableMaxDistance"));
        connectionToPoints = AccessTools.FieldRefAccess<Thing, IDictionary>(AccessTools.Field(Building_LongDistanceCabled, "connectionToPoints"));
      });
    }
  }

  public class VehicleRaidFramework : CompatBase<VehicleRaidFramework>
  {
    public const string HarmonyId = "VRF.VehicleRaidFramework";
    public static Type CompVehicleHover { get; private set; }
    public static AccessTools.FieldRef<VehicleComp, int> State { get; private set; }
    
    static VehicleRaidFramework()
    {
      Initialize("gabrieel1482.raidvehicleframework", () =>
      {
        CompVehicleHover = GenTypes.GetTypeInAnyAssembly("VehicleRaid.CompVehicleHover", "VehicleRaid");
        State = AccessTools.FieldRefAccess<int>(CompVehicleHover, "State");
      });
    }
  }

  public class DefensiveNetwork : CompatBase<DefensiveNetwork>
  {
    public static FastInvokeHandler CountWatchersTargeting;
    
    static DefensiveNetwork()
    {
      Initialize("wuhuansuiyue.defensivenetworkexpanded", () =>
      {
        CountWatchersTargeting = MethodInvoker.GetHandler(
          AccessTools.Method(
            GenTypes.GetTypeInAnyAssembly("DNX.WatcherTargetingUtility", "DNX"),
            "CountWatchersTargeting"));
      });
    }
  }

  public class ManipulatorBeamEmitter : CompatBase<ManipulatorBeamEmitter>
  {
    public static FastInvokeHandler TryFindBestStorageCellCore;
    public static FastInvokeHandler FillTransferQueue;
    public static AccessTools.FieldRef<object, Thing> thing;
    public static FastInvokeHandler Manipulator;
    public static FastInvokeHandler Pawn;
    
    static ManipulatorBeamEmitter()
    {
      Initialize("natsuki.manipulatorbeam", () =>
      {
        var type = GenTypes.GetTypeInAnyAssembly("ManipulatorBeam.WorkGiver_OperateBeamManipulator", "ManipulatorBeam");
        if (type is not null)
          JobAcrossMapsUtility.WorkGiverClassesNeedWrap.Add(type);
        
        var t_BeamManipulatorUtility = GenTypes.GetTypeInAnyAssembly("ManipulatorBeam.BeamManipulatorUtility", "ManipulatorBeam");
        TryFindBestStorageCellCore = MethodInvoker.GetHandler(AccessTools.Method(t_BeamManipulatorUtility, "TryFindBestStorageCellCore"), true);
        FillTransferQueue = MethodInvoker.GetHandler(AccessTools.Method(t_BeamManipulatorUtility, "FillTransferQueue"));
        thing = AccessTools.FieldRefAccess<Thing>("ManipulatorBeam.BeamTransfer:thing");
        var t_IBeamOperator = GenTypes.GetTypeInAnyAssembly("ManipulatorBeam.IBeamOperator", "ManipulatorBeam");
        Manipulator = MethodInvoker.GetHandler(AccessTools.PropertyGetter(t_IBeamOperator, "Manipulator"));
        Pawn = MethodInvoker.GetHandler(AccessTools.PropertyGetter(t_IBeamOperator, "Pawn"));
      });
    }

    public static Thing OperatorThing(object op)
    {
      return (Thing)Pawn(op) ?? (Thing)Manipulator(op);
    }
  }

  public class HaulersDream : CompatBase<HaulersDream>
  {
    static HaulersDream()
    {
      Initialize("giwaffed.HaulersDream", null);
    }
  }

  public class AvoidFriendlyFire : CompatBase<AvoidFriendlyFire>
  {
    static AvoidFriendlyFire()
    {
      Initialize("falconne.AFF", null);
    }
  }
  
  public class DesignationsTooltip : CompatBase<DesignationsTooltip>
  {
    public const string HarmonyId = "com.cheatereater.designationstooltip";
  }
  
  public class GravshipRoofMountedTurrets : CompatBase<GravshipRoofMountedTurrets>
  {
    public const string HarmonyId = "BTD.RoofTurrets";
	  
    static GravshipRoofMountedTurrets()
    {
      Initialize("btd.remix.gravshiproofmountedturrets", null);
    }
  }
}
