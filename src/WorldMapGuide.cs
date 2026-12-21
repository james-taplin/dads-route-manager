using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityModManagerNet;

namespace DadsRouteManager
{
    // Map-local geometry stays attached to the paper even as the world origin moves.
    internal static class WorldMapGuide
    {
        private static readonly List<double> distances = new List<double>();
        private static readonly List<Vector3> positions = new List<Vector3>();
        private static LineRenderer line;
        private static Material material;
        private static Route drawn;
        private static MapMarkersController[] candidates = new MapMarkersController[0];
        private static float rescanAfter;
        private static double originalLength;
        internal static bool Enabled { get; private set; } = true;

        internal static void Toggle()
        {
            Enabled = !Enabled;
            if (!Enabled) Clear();
        }

        internal static void Clear()
        {
            if (line != null) UnityEngine.Object.Destroy(line.gameObject);
            if (material != null) UnityEngine.Object.Destroy(material);
            line = null;
            material = null;
            drawn = null;
            distances.Clear();
            positions.Clear();
        }

        internal static void Refresh(Route route, UnityModManager.ModEntry entry)
        {
            if (!Enabled || route.Arrived)
            {
                if (drawn != null) Clear();
                return;
            }
            try
            {
                if (drawn != route || line == null || route.MetresToEntry > originalLength + 0.5)
                {
                    Clear();
                    var map = FindMap();
                    if (map == null) return;
                    Create(map, route);
                }
                if (!line.gameObject.activeInHierarchy) return;
                // Vertices start at the destination. Trim only the travelled end.
                int last = MapProgress.Endpoint(distances, route.MetresToEntry);
                int previousLast = line.positionCount - 1;
                line.positionCount = last + 1;
                // Backing up can expose vertices previously trimmed from the renderer.
                for (int i = Math.Max(0, previousLast); i < last; i++)
                    line.SetPosition(i, positions[i]);
                if (last == 0) return;
                int previous = last - 1;
                float fraction = (float)((route.MetresToEntry - distances[previous]) /
                    (distances[last] - distances[previous]));
                line.SetPosition(last, Vector3.Lerp(positions[previous], positions[last], fraction));
            }
            catch (Exception ex)
            {
                Clear();
                Enabled = false;
                entry.Logger.Warning("Map route unavailable. " + ex.Message);
            }
        }

        // FindObjectsOfTypeAll walks every loaded object. A stowed map is inactive but
        // stays loaded, so keep the scene maps from one scan and only check whether one
        // has been taken out. Rescan occasionally for a newly spawned map.
        private static MapMarkersController FindMap()
        {
            foreach (var item in candidates)
                if (item != null && item.isActiveAndEnabled) return item;
            if (Time.unscaledTime < rescanAfter) return null;
            rescanAfter = Time.unscaledTime + 30;
            candidates = Array.FindAll(Resources.FindObjectsOfTypeAll<MapMarkersController>(),
                item => item != null && item.gameObject.scene.isLoaded);
            return Array.Find(candidates, item => item.isActiveAndEnabled);
        }

        private static void Create(MapMarkersController map, Route route)
        {
            var method = typeof(MapMarkersController).GetMethod("GetMapPosition",
                BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Vector3), typeof(bool) }, null);
            if (method == null) throw new MissingMethodException("MapMarkersController.GetMapPosition");
            var project = (Func<Vector3, bool, Vector3>)Delegate.CreateDelegate(
                typeof(Func<Vector3, bool, Vector3>), map, method);

            originalLength = route.MetresToEntry;
            double remaining = originalLength;
            foreach (var segment in route.GuideSegments(double.PositiveInfinity))
            {
                var points = segment.track.GetKinkedPointSet().points;
                if (points.Length < 2) throw new InvalidOperationException("Incomplete track geometry");
                double length = Math.Abs(segment.to - segment.from);
                int divisions = Math.Max(1, (int)Math.Ceiling(length / 15));
                for (int i = 0; i <= divisions; i++)
                {
                    if (i == 0 && positions.Count > 0) continue;
                    double t = (double)i / divisions;
                    double span = segment.from + t * (segment.to - segment.from);
                    int lo = 0;
                    int hi = points.Length - 1;
                    while (hi - lo > 1)
                    {
                        int mid = (lo + hi) / 2;
                        if (points[mid].span <= span) lo = mid;
                        else hi = mid;
                    }
                    var a = points[lo];
                    var b = points[hi];
                    float ratio = Mathf.InverseLerp((float)a.span, (float)b.span, (float)span);
                    var local = project(Vector3.Lerp((Vector3)a.position, (Vector3)b.position, ratio), false);
                    // Rotate the renderer's XY plane onto the native map XZ plane.
                    positions.Add(new Vector3(local.x, -local.z, local.y * 0.7f));
                    distances.Add(remaining - t * length);
                }
                remaining -= length;
            }
            if (positions.Count < 2) throw new InvalidOperationException("Missing map path");
            positions.Reverse();
            distances.Reverse();
            distances[0] = 0;
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) throw new InvalidOperationException("Missing map shader");
            material = new Material(shader);
            line = new GameObject("Yet Another Route Setter planned route").AddComponent<LineRenderer>();
            line.gameObject.layer = map.gameObject.layer;
            line.transform.SetParent(map.transform, false);
            line.transform.localRotation = Quaternion.Euler(-90, 0, 0);
            line.useWorldSpace = false;
            line.alignment = LineAlignment.TransformZ;
            line.sharedMaterial = material;
            line.startColor = line.endColor = new Color(0.02f, 0.65f, 0.95f, 0.95f);
            line.startWidth = line.endWidth = 0.0014f;
            line.receiveShadows = false;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.positionCount = positions.Count;
            line.SetPositions(positions.ToArray());
            drawn = route;
        }
    }
}
