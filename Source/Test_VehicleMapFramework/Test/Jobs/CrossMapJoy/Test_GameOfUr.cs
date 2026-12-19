using DevTools.Testing;

namespace VehicleMapFramework.Test;

[TestFixture(TestType.Playing)]
internal sealed class Test_GameOfUr : CrossMapJoyTestBase
{
  protected override string JoyName => "Play_GameOfUr";
}
