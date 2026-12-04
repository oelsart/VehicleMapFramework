namespace VehicleMapFramework.Test;

public static class Configurations
{
  public const string Version = "1.7";

  public const string SteamWorkshopRoot = BuildConstants.SteamWorkshopRoot;

  public const string TestProjectRoot = "../../..";

  public static readonly string LocalModsRoot =
    Environment.GetEnvironmentVariable("LocalModsRoot") ?? TestProjectRoot + "/../../..";

  public const string WorkshopIdsFileName = "WorkshopIds.yml";

  public const string TestPlansFileName = "TestPlans.yml";
  
  public static readonly bool IsRemote = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

  public static readonly bool UseWorkshopVersion = Environment.GetEnvironmentVariable("UseWorkshopVersion") == "true";

  public static readonly string RimWorldAssemblyFolder =
    Environment.GetEnvironmentVariable("RimWorldDirectory") ?? LocalModsRoot + "/../";
}
