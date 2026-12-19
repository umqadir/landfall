using System.Collections;
using Landfall.App;
using Landfall.Common;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Landfall.PlayModeTests
{
    /// <summary>The plotting sheet in the Main scene: builds with the demo plot; simulated controllers pan and zoom it.</summary>
    public sealed class DeskSheetTests : MainSceneFixture
    {
        const float HandHeight = 0.05f;   // above the paper
        const int SettleFrames = 3;

        static PlottingSheet Sheet => Bootstrap.Instance.Play.Desk.Sheet;

        [UnityTest]
        public IEnumerator BuildsWithDemo()
        {
            DebugHooks.Set(PlottingSheet.KeyDemo, "1");
            DebugHooks.Set(PlottingSheet.KeyZoom, "1");
            yield return WaitFrames(SettleFrames);
            var sheet = Sheet;
            Assert.That(sheet, Is.Not.Null);
            Assert.That(sheet.SightCount, Is.EqualTo(3));
            Assert.That(sheet.HasDr, Is.True);
            Assert.That(sheet.Zoom, Is.EqualTo(1f));
            Assert.That(sheet.HalfWidthNm, Is.EqualTo(PlottingSheet.FineHalfWidthNm).Within(1e-9));
            Assert.That(sheet.CentreLatDeg, Is.EqualTo(40.0).Within(1e-9));
            Assert.That(sheet.VisibleLabels(), Has.Some.Contains("′ N\n"), "fix coordinates printed");
            foreach (var r in sheet.GetComponentsInChildren<MeshRenderer>())
                Assert.That(r.sharedMaterial, Is.Not.Null, $"{r.name} has a material");
        }

        [UnityTest]
        public IEnumerator SimulatedControllersPanAndZoom()
        {
            DebugHooks.Set(PlottingSheet.KeyDemo, "1");
            DebugHooks.Set(PlottingSheet.KeyZoom, "0.4");
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            var left = SimulatedController(right: false);
            var right = SimulatedController(right: true);
            var sheet = Sheet;
            var cameraOffset = Rig.Origin.CameraFloorOffsetObject.transform;
            Vector3 Track(float x, float y) => cameraOffset.InverseTransformPoint(sheet.transform.TransformPoint(new Vector3(x, HandHeight, y)));
            var rot = Quaternion.identity;
            int zoomEvents = 0;
            float lastZoom = sheet.Zoom;
            sheet.ZoomChanged += z => { zoomEvents++; lastZoom = z; };

            // One hand: grip over the paper and drag 6 cm east; the view centre moves west (the chart follows the hand).
            QueueControllerState(left, new Vector3(-0.5f, 1.0f, 0.1f), rot, false);
            QueueControllerState(right, Track(0.02f, 0f), rot, false);
            yield return WaitUntil(() => Vector3.Distance(Rig.RightHand.position, sheet.transform.TransformPoint(new Vector3(0.02f, HandHeight, 0f))) < 0.01f,
                "right hand over the sheet");
            double lon0 = sheet.CentreLonDeg;
            QueueControllerState(right, Track(0.02f, 0f), rot, true);
            yield return WaitFrames(SettleFrames);
            QueueControllerState(right, Track(0.08f, 0f), rot, true);
            yield return WaitUntil(() => sheet.CentreLonDeg < lon0 - 0.01, "view centre moved west after dragging east");
            QueueControllerState(right, Track(0.08f, 0f), rot, false);
            yield return WaitFrames(SettleFrames);
            Assert.That(zoomEvents, Is.EqualTo(0), "panning does not zoom");

            // Two hands: grip 10 cm apart, pull to 20 cm apart: zoom in by log(2)/log(100).
            float z0 = sheet.Zoom;
            QueueControllerState(left, Track(-0.05f, 0.01f), rot, false);
            QueueControllerState(right, Track(0.05f, 0.01f), rot, false);
            yield return WaitUntil(() => Vector3.Distance(Rig.LeftHand.position, sheet.transform.TransformPoint(new Vector3(-0.05f, HandHeight, 0.01f))) < 0.01f
                                         && Vector3.Distance(Rig.RightHand.position, sheet.transform.TransformPoint(new Vector3(0.05f, HandHeight, 0.01f))) < 0.01f,
                "both hands over the sheet");
            QueueControllerState(left, Track(-0.05f, 0.01f), rot, true);
            QueueControllerState(right, Track(0.05f, 0.01f), rot, true);
            yield return WaitFrames(SettleFrames);
            QueueControllerState(left, Track(-0.10f, 0.01f), rot, true);
            QueueControllerState(right, Track(0.10f, 0.01f), rot, true);
            float expected = z0 + Mathf.Log(2f) / Mathf.Log((float)(PlottingSheet.OceanHalfWidthNm / PlottingSheet.FineHalfWidthNm));
            yield return WaitUntil(() => Mathf.Abs(sheet.Zoom - expected) < 0.01f, $"zoom {z0:F3} -> {expected:F3} after pulling the hands apart");
            Assert.That(zoomEvents, Is.GreaterThan(0), "ZoomChanged raised");
            Assert.That(lastZoom, Is.EqualTo(sheet.Zoom));
            QueueControllerState(left, Track(-0.10f, 0.01f), rot, false);
            QueueControllerState(right, Track(0.10f, 0.01f), rot, false);
            yield return WaitFrames(SettleFrames);

            sheet.Recentre();
            Assert.That(sheet.CentreLatDeg, Is.EqualTo(40.0).Within(1e-9));
            Assert.That(sheet.CentreLonDeg, Is.EqualTo(-40.0).Within(1e-9));
        }
    }
}
