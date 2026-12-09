using HarmonyLib;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Vehicles.Rendering;
using Verse;
using Object = UnityEngine.Object;

namespace VehicleMapFramework;

// TODO 1.8: Rename to Command_VehicleMap
public class Command_SelectVehicleMap(VehiclePawnWithMap vehicle) : Command_ToggleWithIcon
{
  private readonly Command[] controls = [];
  private int selectedControl = -1;
  private const float Padding = 5f;
  private const float Spacing = 2f;
  private const float MapSize = Height - Padding * 2f;
  private const float ButtonSize = (MapSize - Spacing) / 2f;

  public VehiclePortrait portrait;

  internal Command_SelectVehicleMap(VehiclePawnWithMap vehicle, Command[] controls) : this(vehicle)
  {
    this.controls = controls;
    foreach (var control in controls)
    {
      control.defaultDesc = control.defaultLabel + "\n\n" + control.defaultDesc;
    }
  }

  public override float GetWidth(float maxWidth) =>
    controls.Length == 0 ? Height : Padding * 2f + MapSize * 2f + Spacing;

  public override GizmoResult GizmoOnGUI(Vector2 loc, float maxWidth, GizmoRenderParms parms)
  {
    if (controls.Length == 0)
      return base.GizmoOnGUI(loc, maxWidth, parms);

    var outerRect = new Rect(loc.x, loc.y, GetWidth(maxWidth), Height);
    if (parms.highLight)
    {
      Widgets.DrawStrongHighlight(outerRect.ExpandedBy(4f));
      parms.highLight = false;
    }
    Widgets.DrawWindowBackground(outerRect);

    selectedControl = -1;
    var mapRect = new Rect(loc.x + Padding, loc.y + Padding, MapSize, MapSize).ContractedBy(2f);
    var result = GizmoOnGUIInt(mapRect, parms);
    if (!disabled || !hideIconIfDisabled)
    {
      Widgets.DrawTextureFitted(new Rect(mapRect.xMax - miniIconSize, mapRect.y, miniIconSize, miniIconSize),
        miniIcon, 1f, isActive() ? 1f : 0.3f);
    }

    parms.isFirst = false;
    for (var i = 0; i < controls.Length; i++)
    {
      var position = new Vector2(loc.x + Padding + MapSize + Spacing + i % 2 * (ButtonSize + Spacing),
        loc.y + Padding + Mathf.Floor(i / 2f) * (ButtonSize + Spacing));
      var controlResult = controls[i].GizmoOnGUIShrunk(position, ButtonSize, parms);
      if (controls[i] is Command_Toggle toggle && (!toggle.Disabled || !toggle.hideIconIfDisabled))
      {
        var iconSize = miniIconSize / 2f;
        GUI.DrawTexture(new Rect(position.x + ButtonSize - iconSize, position.y, iconSize, iconSize),
          toggle.isActive() ? Widgets.CheckboxOnTex : Widgets.CheckboxOffTex);
      }

      switch (controlResult.State)
      {
        case GizmoState.Interacted or GizmoState.OpenedFloatMenu:
          selectedControl = i;
          result = controlResult;
          break;
        case GizmoState.Mouseover when result.State == GizmoState.Clear:
          result = controlResult;
          break;
      }
    }
    return result;
  }

  public override void ProcessInput(Event ev)
  {
    if (selectedControl < 0)
    {
      base.ProcessInput(ev);
      return;
    }

    controls[selectedControl].ProcessInput(ev);
  }

  public override bool InheritInteractionsFrom(Gizmo other) =>
    selectedControl < 0 && base.InheritInteractionsFrom(other);

  public override void ProcessGroupInput(Event ev, List<Gizmo> group) => selectedControl = -1;

  public override void DrawIcon(Rect rect, Material buttonMat, GizmoRenderParms parms)
  {
    var min = Mathf.Min(rect.width, rect.height);
    var rect2 = rect.ContractedBy((min - min * 0.95f) / 2f);
    Widgets.BeginGroup(rect2);
    
    var request = BlitRequest.For(vehicle);
    var parentRect = rect2.AtZero();
    var mapRect = vehicle.VehicleMapBlitter.GetRenderRect(parentRect, request, true);
    var zoom = Mathf.Min(parentRect.width / mapRect.width, parentRect.width / mapRect.height);
    var drawRect = new Rect(parentRect.center - mapRect.center * zoom, parentRect.size * zoom);
    portrait.Draw(drawRect, in request);
    Widgets.EndGroup();
  }

  [DebugOutput(VehicleMapFramework.CategoryName, true, name = "Write Command_SelectVehicleMap texture")]
  private static void Write()
  {
    if (Find.Selector.SingleSelectedObject is not VehiclePawnWithMap vehicle)
      return;
    
    var g_RenderTexture = AccessTools.PropertyGetter(typeof(VehiclePortrait), "RenderTexture");
    var renderTexture = (RenderTexture)g_RenderTexture.Invoke(vehicle.VehicleMapGizmo.portrait, []);
    if (renderTexture is null)
      return;
    
    var active = RenderTexture.active;
    var texture = new Texture2D(renderTexture.width, renderTexture.height, TextureFormat.RGB24, false);

    RenderTexture.active = renderTexture;
    texture.ReadPixels(new Rect(0, 0, renderTexture.width, renderTexture.height), 0, 0);
    texture.Apply();

    var fullPath = Path.Combine(Application.persistentDataPath, $"{vehicle.ThingID}");
    File.WriteAllBytes(fullPath, texture.EncodeToPNG());
    Messages.Message($"Saved render texture to {fullPath}", MessageTypeDefOf.NeutralEvent, false);
    Object.Destroy(texture);
    RenderTexture.active = active;
  }
}