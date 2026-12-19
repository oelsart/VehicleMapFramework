using DevTools.Testing;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_Telescope : CrossMapJoyTestBase
{
  protected override string JoyName => "UseTelescope";
}
