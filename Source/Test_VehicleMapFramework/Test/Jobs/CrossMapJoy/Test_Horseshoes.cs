using DevTools.Testing;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_Horseshoes : CrossMapJoyTestBase
{
  protected override string JoyName => "Play_Horseshoes";
}
