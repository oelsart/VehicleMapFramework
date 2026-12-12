global using static VehicleMapFramework.MethodInfoCache;
global using static VehicleMapFramework.ModCompat;
using System.Reflection;
using HarmonyLib;
using ManualHarmony.Runtime;
using Verse;

namespace VehicleMapFramework.VMF_HarmonyPatches;

public enum Level
{
  Mandatory,
  Sensitive,
  Cautious,
  Safe,
  All
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class PatchLevelAttribute(Level level) : Attribute
{
  public readonly Level level = level;
}

public static class VMF_Harmony
{
  internal static readonly Harmony Instance = new("OELS.VehicleMapFramework");

  internal static readonly List<IManualPatches> ManualPatchApis = [new ManualPatches_VMF()];

  private static readonly List<string> Categories = [];

  internal static Dictionary<string, List<Type>> PatchesInCategories
  {
    get
    {
      if (field is null)
      {
        var assemblies = VehicleMapFramework.Mod.Content.assemblies.loadedAssemblies;
        field = GenTypes.AllTypes.AsParallel()
          .Where(t => assemblies.Contains(t.Assembly) &&
                      t.CustomAttributes
                        .Select(attribute => attribute.AttributeType)
                        .Contains(typeof(HarmonyPatch)))
          .GroupBy(t =>
          {
            var patchCategory = t.CustomAttributes
              .FirstOrDefault(attribute => attribute.AttributeType == typeof(HarmonyPatchCategory));

            if (patchCategory is null) return "";
            var category = patchCategory.ConstructorArguments
              .Select(c => c.Value).OfType<string>().FirstOrDefault();
            return category ?? "";
          }).ToDictionary(group => group.Key, group =>
          {
            if (group.Key == PatchCategories.VehicleFramework)
            {
              return group.Where(t => t.GetCustomAttribute<VFVersionalPatchAttribute>() is not { } attr ||
                                      attr.Available).ToList();
            }

            return
            [
              .. group.Where(t => t.GetDeclaredMethods()
	                                  .FirstOrDefault(m =>
                                      m.Name == "Prepare" ||
                                      m.GetCustomAttribute<HarmonyPrepare>() is not null) is not { } prepare ||
                                  prepare.Invoke(null, []) is true)
            ];
          });
      }
      
      return field;
    }
  }

  internal static Level CurrentPatchLevel { get; private set; } =
    (VehicleMapFramework.Settings?.dynamicPatchEnabled ?? false)
      ? VehicleMapFramework.Settings.dynamicPatchLevel
      : Level.All;

  internal static Level PrevPatchLevel { get; set; } = Level.Mandatory;
  
  private static bool ManualPatchEnabled => VehicleMapFramework.Settings.manualPatchEnabled;

  private static readonly AccessTools.FieldRef<PatchClassProcessor, object> patchMethodsRef =
    AccessTools.FieldRefAccess<PatchClassProcessor, object>("patchMethods");

  private static readonly AccessTools.FieldRef<object, HarmonyMethod> infoRef =
    AccessTools.FieldRefAccess<HarmonyMethod>("HarmonyLib.AttributePatch:info");

  private static readonly MethodInfo m_RemoveAll = AccessTools.Method(
    typeof(List<>).MakeGenericType(AccessTools.TypeByName("HarmonyLib.AttributePatch")), nameof(List<>.RemoveAll));

  private static bool OutOfRange(Level level)
  {
    if ((level < PrevPatchLevel && level < CurrentPatchLevel) ||
        (level > PrevPatchLevel && level > CurrentPatchLevel))
      return true;
    
    var max = PrevPatchLevel > CurrentPatchLevel ? PrevPatchLevel : CurrentPatchLevel;
    return level == max;
  }

  private static void AdjustPatchLevel(PatchClassProcessor patchClassProcessor)
  {
    m_RemoveAll.Invoke(patchMethodsRef(patchClassProcessor), SingleParam.Get((Predicate<object>)Predicate));
    return;

    static bool Predicate(object attributePatch)
    {
      return !CheckMethodPatchLevel(infoRef(attributePatch).method);
    }
  }

  private static bool ShouldPatch(ManualPatchContext context)
  {
    if (context.Category == PatchCategories.VehicleFramework &&
        context.PatchType.GetCustomAttribute<VFVersionalPatchAttribute>() is { Available: false })
      return false;
    return CheckMethodPatchLevel(context.PatchMethod);
  }
  
  private static bool CheckMethodPatchLevel(MethodInfo method)
  {
    var attribute = method.GetCustomAttribute<PatchLevelAttribute>();
    var level = attribute?.level ??
                method.DeclaringType?.GetCustomAttribute<PatchLevelAttribute>()?.level ?? Level.Mandatory;
    return !OutOfRange(level);
  }

  private static bool CheckClassPatchLevel(Type type)
  {
    var attribute = type.GetCustomAttribute<PatchLevelAttribute>();
    if (attribute is null) return true;
    return !OutOfRange(attribute.level);
  }

  internal static void DynamicPatchAllNow(Level patchLevel)
  {
    if (CurrentPatchLevel < patchLevel)
    {
      PrevPatchLevel = CurrentPatchLevel;
      CurrentPatchLevel = patchLevel;
      var patchCountBefore = Instance.GetPatchedMethodCount;
      PatchAllUncategorized();
      foreach (var category in Categories)
      {
        PatchCategory(category);
      }

      var patchCountAfter = Instance.GetPatchedMethodCount;
      VMF_Log.DebugMessage($"Dynamic patches applied: {(patchCountAfter - patchCountBefore).ToString()} Total: {patchCountAfter.ToString()}");
    }
    else if (VehicleMapFramework.Settings.dynamicUnpatchEnabled && CurrentPatchLevel != patchLevel)
    {
      PrevPatchLevel = CurrentPatchLevel;
      CurrentPatchLevel = patchLevel;
      var patchCountBefore = Instance.GetPatchedMethodCount;
      UnpatchAllUncategorized();
      foreach (var category in Categories)
      {
        UnpatchCategory(category);
      }

      var patchCountAfter = Instance.GetPatchedMethodCount;
      VMF_Log.DebugMessage($"Dynamic patches unapplied: {(patchCountBefore - patchCountAfter).ToString()} Total: {patchCountAfter.ToString()}");
    }
  }

  internal static void DynamicPatchAll(Level patchLevel)
  {
    if (CurrentPatchLevel < patchLevel)
    {
      LongEventHandler.QueueLongEvent(() =>
      {
        DynamicPatchAllNow(patchLevel);
      }, "VMF_ApplyingDynamicPatches", false, null, false);
    }
    else if (VehicleMapFramework.Settings.dynamicUnpatchEnabled && CurrentPatchLevel != patchLevel)
    {
      LongEventHandler.QueueLongEvent(() =>
      {
        DynamicPatchAllNow(patchLevel);
      }, "VMF_UnpatchingDynamicPatches", false, null, false);
    }
  }

  private static List<Type> PatchClassesInCategory(string category)
  {
    if (!PatchesInCategories.TryGetValue(category, out var list))
    {
      VMF_Log.Error($"Patches for category ({category}) not included in this mod");
      return [];
    }
    return list;
  }
  
  internal static void PatchCategory(string category)
  {
    if (!Categories.Contains(category))
      Categories.Add(category);
    
    if (ManualPatchEnabled)
    {
      foreach (var patchApi in ManualPatchApis)
      {
        patchApi.PatchCategory(Instance, category, ManualPatchOptions.Default with
        {
          ShouldPatch = ShouldPatch,
          Logger = ex => VMF_Log.Error($"Error while apply patching.\n{ex}")
        });
      }
      return;
    }
    
    var patches = PatchClassesInCategory(category)
      .Where(CheckClassPatchLevel);
    if (category == PatchCategories.VehicleFramework)
    {
      patches = patches.Where(t => t.GetCustomAttribute<VFVersionalPatchAttribute>() is not { } attr ||
                                   attr.Available);
    }

    patches.Select(t => Instance.CreateClassProcessor(t))
      .Do(patchClass =>
      {
        try
        {
          AdjustPatchLevel(patchClass);
          patchClass.Patch();
        }
        catch (Exception ex)
        {
          VMF_Log.Error($"Error while apply patching.\n{ex}");
        }
      });
  }

  private static void UnpatchCategory(string category)
  {
    if (ManualPatchEnabled)
    {
      foreach (var patchApi in ManualPatchApis)
      {
        patchApi.UnpatchCategory(Instance, category, ManualPatchOptions.Default with
        {
          ShouldUnpatch = ShouldPatch,
          Logger = ex => VMF_Log.Error($"Error while apply unpatching.\n{ex}")
        });
      }
      return;
    }
    
    PatchClassesInCategory(category)
      .Where(CheckClassPatchLevel)
      .Select(t => Instance.CreateClassProcessor(t))
      .Do(patchClass =>
      {
        try
        {
          AdjustPatchLevel(patchClass);
          patchClass.Unpatch();
        }
        catch (Exception ex)
        {
          VMF_Log.Error($"Error while apply unpatching.\n{ex}");
        }
      });
  }

  internal static void PatchAllUncategorized()
  {
    if (ManualPatchEnabled)
    {
      foreach (var patchApi in ManualPatchApis)
      {
        patchApi.PatchUncategorized(Instance, ManualPatchOptions.Default with
        {
          ShouldPatch = ShouldPatch,
          Logger = ex => VMF_Log.Error($"Error while apply patching.\n{ex}")
        });
      }
      return;
    }
    
    PatchClassesInCategory("")
      .Where(CheckClassPatchLevel)
      .Select(t => Instance.CreateClassProcessor(t))
      .Do(patchClass =>
      {
        try
        {
          AdjustPatchLevel(patchClass);
          patchClass.Patch();
        }
        catch (Exception ex)
        {
          VMF_Log.Error($"Error while apply patching\n{ex}");
        }
      });
  }

  internal static void UnpatchAllUncategorized()
  {
    if (ManualPatchEnabled)
    {
      foreach (var patchApi in ManualPatchApis)
      {
        patchApi.UnpatchUncategorized(Instance, ManualPatchOptions.Default with
        {
          ShouldUnpatch = ShouldPatch,
          Logger = ex => VMF_Log.Error($"Error while apply unpatching.\n{ex}")
        });
      }
      return;
    }
    
    PatchClassesInCategory("")
      .Where(CheckClassPatchLevel)
      .Select(t => Instance.CreateClassProcessor(t))
      .Do(patchClass =>
      {
        try
        {
          AdjustPatchLevel(patchClass);
          patchClass.Unpatch();
        }
        catch (Exception ex)
        {
          VMF_Log.Error($"Error while apply unpatching\n{ex}");
        }
      });
  }
}

public static class EarlyPatchCore
{
  public const string Category = "VehicleMapFramework.EarlyPatches";

  public static void EarlyPatch()
  {
    VMF_Harmony.PatchCategory(Category);
  }
}

[StaticConstructorOnStartupPriority(Priority.Normal)]
public static class Core
{
  static Core()
  {
    VMF_Harmony.PatchAllUncategorized();
    VMF_Harmony.PatchCategory(PatchCategories.VehicleFramework);
  }
}

[StaticConstructorOnStartupPriority(Priority.Last)]
public static class LatePatchCore
{
  static LatePatchCore()
  {
    LongEventHandler.ExecuteWhenFinished(() =>
    {
      var version = Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version.Split('.');
      if (version != null)
      {
        var major = version.ElementAtOrDefault(0) ?? "0";
        var minor = version.ElementAtOrDefault(1) ?? "0";
        var build = version.ElementAtOrDefault(2) ?? "0";
        var revision = version.ElementAtOrDefault(3) ?? "0";
        var text = $"{major}.{minor}.{build} rev{revision}";
#if DEV
        text += " Dev";
#endif
        VMF_Log.Message(text);
      }

      VMF_Log.DebugMessage($"[VehicleMapFramework] {VMF_Harmony.Instance.GetPatchedMethodCount} patches applied.");
    });
  }
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class StaticConstructorOnStartupPriorityAttribute(int priority) : Attribute
{
  public readonly int priority = priority;
}