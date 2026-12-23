using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NOFuelTime
{
    public enum DistanceUnit { Kilometres, Miles }

    [BepInPlugin("nofueltime", "NOFuelTime", "1.4.1")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ConfigEntry<float> Size, OffsetX, OffsetY;

        internal static ConfigEntry<bool> ShowTravelled;
        internal static ConfigEntry<DistanceUnit> Units;

        private void Awake()
        {
            ShowTravelled = Config.Bind("Display", "ShowDistanceTravelled", true,
                "Show the distance flown this flight under the fuel time.");
            Units = Config.Bind("Display", "DistanceUnit", DistanceUnit.Kilometres,
                "Unit for distance. Miles are ordinary (statute) miles, not nautical miles.");
            Size = Config.Bind("Display", "Size", 1f, new ConfigDescription(
                "Text size compared with the FUEL label.", new AcceptableValueRange<float>(0.5f, 2f)));
            OffsetX = Config.Bind("Display", "MoveRight", 0f, new ConfigDescription(
                "Moves the text right (negative: left), in text heights.", new AcceptableValueRange<float>(-20f, 20f)));
            OffsetY = Config.Bind("Display", "MoveDown", 0f, new ConfigDescription(
                "Moves the text down (negative: up), in text heights.", new AcceptableValueRange<float>(-20f, 20f)));

            var host = new GameObject("NOFuelTime");
            DontDestroyOnLoad(host);
            host.hideFlags = HideFlags.HideAndDontSave;
            host.AddComponent<FlightDistance>();

            var harmony = new Harmony("nofueltime");
            harmony.PatchAll(typeof(CockpitGaugePatch));
            harmony.PatchAll(typeof(FlatGaugePatch));
            Logger.LogInfo("NOFuelTime 1.4.1 loaded.");
        }
    }

    // The 3D cockpit HUD.
    [HarmonyPatch(typeof(PhysicalFuelGauge), "Refresh")]
    internal static class CockpitGaugePatch
    {
        private static void Postfix(PhysicalFuelGauge __instance, Aircraft ___aircraft,
            TextMeshPro ___fuelLabel, TextMeshPro ___fuelReading, MeshRenderer ___fuelArcRenderer)
        {
            if (___fuelArcRenderer == null) return;
            FuelTimeText.Show(__instance.transform, ___aircraft, ___fuelLabel, ___fuelReading,
                ___fuelArcRenderer.transform, ___fuelArcRenderer.localBounds);
        }
    }

    // The flat (legacy) HUD.
    [HarmonyPatch(typeof(FuelGauge), "Refresh")]
    internal static class FlatGaugePatch
    {
        private static void Postfix(FuelGauge __instance, Aircraft ___aircraft,
            TextMeshProUGUI ___fuelLabel, TextMeshProUGUI ___fuelReading, Image ___fuelArc)
        {
            if (___fuelArc == null) return;
            Rect rect = ___fuelArc.rectTransform.rect;
            FuelTimeText.Show(__instance.transform, ___aircraft, ___fuelLabel, ___fuelReading,
                ___fuelArc.transform, new Bounds(rect.center, rect.size));
        }
    }

    // Time left = fuel on board divided by what the engines are burning right now.
    internal static class BurnRate
    {
        private static readonly AccessTools.FieldRef<Turbojet, JetNozzle[]> JetNozzles =
            AccessTools.FieldRefAccess<Turbojet, JetNozzle[]>("nozzles");
        private static readonly AccessTools.FieldRef<Turbojet, bool> JetRunning =
            AccessTools.FieldRefAccess<Turbojet, bool>("operable");
        private static readonly AccessTools.FieldRef<Turbofan, JetNozzle[]> FanNozzles =
            AccessTools.FieldRefAccess<Turbofan, JetNozzle[]>("nozzles");
        private static readonly AccessTools.FieldRef<Turbofan, bool> FanRunning =
            AccessTools.FieldRefAccess<Turbofan, bool>("operable");
        private static readonly AccessTools.FieldRef<TurbineEngine, float> TurbineMax =
            AccessTools.FieldRefAccess<TurbineEngine, float>("maxFuelConsumption");
        private static readonly AccessTools.FieldRef<TurbineEngine, bool> TurbineRunning =
            AccessTools.FieldRefAccess<TurbineEngine, bool>("operable");

        // Seconds of flight left, or -1 when no fuel is being burnt.
        internal static float SecondsLeft(Aircraft aircraft)
        {
            float fuel = aircraft.GetFuelQuantity();
            if (fuel <= 0f) return 0f;

            // The game takes one "consumption" worth of fuel each time slightly more than
            // a second has passed: one physics step late for jets, one frame late for turbines.
            if (!aircraft.Ignition) return -1f;
            float jetRate = 0f, turbineRate = 0f;
            // Use the aircraft's own engine list: the parts holding the engines are not
            // children of the aircraft object, so searching under it finds nothing.
            foreach (IEngine engine in aircraft.engineStates)
            {
                Turbojet jet = engine as Turbojet;
                if (jet != null && JetRunning(jet)) jetRate += Burn(JetNozzles(jet));
                Turbofan fan = engine as Turbofan;
                if (fan != null && FanRunning(fan)) jetRate += Burn(FanNozzles(fan));
                TurbineEngine turbine = engine as TurbineEngine;
                if (turbine != null && TurbineRunning(turbine)) turbineRate += turbine.powerRatio * TurbineMax(turbine);
            }

            float rate = jetRate / (1f + Time.fixedDeltaTime) + turbineRate / (1f + Time.smoothDeltaTime);
            return rate > 0.0001f ? fuel / rate : -1f;
        }

        private static float Burn(JetNozzle[] nozzles)
        {
            float total = 0f;
            if (nozzles == null) return total;
            foreach (JetNozzle nozzle in nozzles)
                if (nozzle != null) total += nozzle.GetFuelConsumption();
            return total;
        }
    }

    // Adds up the ground covered by your aircraft. Starts again when you get a new one.
    internal class FlightDistance : MonoBehaviour
    {
        private static Aircraft tracked;
        private static float metres;

        private void FixedUpdate()
        {
            Aircraft mine;
            if (!GameManager.GetLocalAircraft(out mine) || mine == null) return;
            if (mine != tracked)
            {
                tracked = mine;
                metres = 0f;
            }
            if (mine.disabled || mine.cockpit == null || mine.cockpit.rb == null) return;

            Vector3 velocity = mine.cockpit.rb.linearVelocity;
            velocity.y = 0f;
            float speed = velocity.magnitude;
            // Ignore the slight wobble of a parked aircraft.
            if (speed > 1f) metres += speed * Time.fixedDeltaTime;
        }

        // Null when watching an aircraft that is not yours.
        internal static string Text(Aircraft aircraft)
        {
            if (aircraft != tracked) return null;
            bool miles = Plugin.Units.Value == DistanceUnit.Miles;
            float distance = Mathf.Min(metres / (miles ? 1609.344f : 1000f), 999f);
            return distance.ToString(distance < 10f ? "0.0" : "0") + (miles ? " mi" : " km");
        }
    }

    // Our own line of text, copied from the gauge's FUEL label so it matches the HUD.
    internal class FuelTimeText : MonoBehaviour
    {
        private TMP_Text text;
        private float nextUpdate;

        internal static void Show(Transform gauge, Aircraft aircraft, TMP_Text label, TMP_Text reading,
            Transform arc, Bounds arcBounds)
        {
            if (aircraft == null || label == null || reading == null) return;
            FuelTimeText own = gauge.GetComponent<FuelTimeText>();
            if (own == null) own = gauge.gameObject.AddComponent<FuelTimeText>();
            own.Draw(aircraft, label, reading, arc, arcBounds);
        }

        private void Draw(Aircraft aircraft, TMP_Text label, TMP_Text reading, Transform arc, Bounds arcBounds)
        {
            if (text == null)
            {
                GameObject copy = Instantiate(label.gameObject, label.transform.parent, false);
                copy.name = "NOFuelTime";
                text = copy.GetComponent<TMP_Text>();
                text.enableAutoSizing = false;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Overflow;
                text.alignment = TextAlignmentOptions.Center;
                nextUpdate = 0f;
            }

            // Follows the game's "show gauges" option.
            text.enabled = label.enabled;
            if (!text.enabled || Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + 0.25f;

            text.fontSize = label.fontSize * Plugin.Size.Value;
            text.color = reading.color;
            string readout = Format(BurnRate.SecondsLeft(aircraft));
            string travelled = Plugin.ShowTravelled.Value ? FlightDistance.Text(aircraft) : null;
            text.text = travelled == null ? readout : readout + "\n" + travelled;

            // Find the bottom of the dial and label, measured in the gauge's own space.
            float bottom = float.MaxValue, top = float.MinValue, left = float.MaxValue, right = float.MinValue;
            Measure(arc, arcBounds, ref left, ref right, ref bottom, ref top);
            float centre = (left + right) * 0.5f;

            label.ForceMeshUpdate();
            float labelLeft = float.MaxValue, labelRight = float.MinValue, labelBottom = float.MaxValue, labelTop = float.MinValue;
            Measure(label.transform, label.textBounds, ref labelLeft, ref labelRight, ref labelBottom, ref labelTop);
            float height = Mathf.Max(labelTop - labelBottom, 0.0001f);
            bottom = Mathf.Min(bottom, labelBottom);

            var position = new Vector3(
                centre + Plugin.OffsetX.Value * height,
                bottom - height * (0.3f * Plugin.Size.Value + Plugin.OffsetY.Value),
                transform.InverseTransformPoint(label.transform.position).z);

            // Position by the top of the letters, so a second line grows downwards.
            text.ForceMeshUpdate();
            Bounds letters = text.textBounds;
            Vector3 topMiddle = text.transform.TransformPoint(new Vector3(letters.center.x, letters.max.y, letters.center.z))
                - text.transform.position;
            text.transform.position = transform.TransformPoint(position) - topMiddle;
        }

        private void Measure(Transform source, Bounds bounds, ref float left, ref float right, ref float bottom, ref float top)
        {
            Vector3 min = bounds.min, max = bounds.max;
            for (int corner = 0; corner < 8; corner++)
            {
                var point = new Vector3((corner & 1) == 0 ? min.x : max.x,
                    (corner & 2) == 0 ? min.y : max.y, (corner & 4) == 0 ? min.z : max.z);
                Vector3 local = transform.InverseTransformPoint(source.TransformPoint(point));
                left = Mathf.Min(left, local.x);
                right = Mathf.Max(right, local.x);
                bottom = Mathf.Min(bottom, local.y);
                top = Mathf.Max(top, local.y);
            }
        }

        private static string Format(float seconds)
        {
            if (seconds < 0f) return "--:--";
            if (seconds >= 36000f) return "10H+";
            int total = Mathf.FloorToInt(seconds);
            if (total >= 3600)
                return string.Format("{0}H:{1:00}", total / 3600, total / 60 % 60);
            return string.Format("{0}:{1:00}", total / 60, total % 60);
        }
    }
}
