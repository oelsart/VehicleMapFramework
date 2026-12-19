using DevTools.Testing;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_Hoopstone : CrossMapJoyTestBase
{
  protected override string JoyName => "Play_Hoopstone";
}
