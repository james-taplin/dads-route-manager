using System;
using System.Reflection;
using DV.OriginShift;
using DV.Teleporters;
using UnityEngine;
using UnityEngine.Rendering;
using UnityModManagerNet;

namespace DadsRouteManager
{
    // A cyan line along the planned route, on the rails or on the paper map. It shows the plan,
    // including points that are held, and is only redrawn once the train has moved.
    internal abstract class Guide
    {
        internal static readonly Guide Rail = new RailGuide();
        internal static readonly Guide Map = new MapGuide { Enabled = true };

        private static Material material;
        private Route drawn;
        private double drawnAt;
        protected LineRenderer line;
        internal bool Enabled { get; private set; }

        internal void Toggle()
        {
            Enabled = !Enabled;
            if (!Enabled) Hide();
        }

        internal void Hide()
        {
            if (line != null) UnityEngine.Object.Destroy(line.gameObject);
            line = null;
            drawn = null;
        }

        internal void Refresh(Route route, UnityModManager.ModEntry entry)
        {
            if (!Enabled) return;
            if (route.Arrived || route != drawn) Hide();
            if (route.Arrived || line != null && Math.Abs(route.MetresToEntry - drawnAt) < 0.1) return;
            try
            {
                if (!Draw(route)) return;
                drawn = route;
                drawnAt = route.MetresToEntry;
            }
            catch (Exception ex)
            {
                Toggle();
                entry.Logger.Warning(GetType().Name + " disabled. " + ex.Message);
            }
        }

        // Vertices sit at fixed distances from the destination, so they stay put as the train moves.
        protected abstract bool Draw(Route route);

        protected static LineRenderer Create(string name, Transform parent, Color colour, float width)
        {
            if (material == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) throw new InvalidOperationException("Missing line shader");
                material = new Material(shader);
            }
            var line = new GameObject("Yet Another Route Setter " + name).AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.useWorldSpace = false;
            line.sharedMaterial = material;
            line.startColor = line.endColor = colour;
            line.startWidth = line.endWidth = width;
            line.receiveShadows = false;
            line.shadowCastingMode = ShadowCastingMode.Off;
            return line;
        }

        protected static Vector3 Point(Route route, double toEntry, ref int section, float height)
        {
            var set = route.Locate(toEntry, ref section, out double at).GetKinkedPointSet();
            var points = set.points;
            if (points.Length < 2) throw new InvalidOperationException("Missing track geometry");
            // Points are evenly spaced, so the first guess is right or next to it.
            int i = Math.Min(points.Length - 2, (int)(at / set.span * (points.Length - 1)));
            while (i > 0 && points[i].span > at) i--;
            while (i < points.Length - 2 && points[i + 1].span <= at) i++;
            ref var a = ref points[i];
            ref var b = ref points[i + 1];
            return Vector3.Lerp((Vector3)a.position + a.up * height, (Vector3)b.position + b.up * height,
                Mathf.InverseLerp((float)a.span, (float)b.span, (float)at));
        }
    }

    internal sealed class RailGuide : Guide
    {
        private const double Reach = 500, Spacing = 4;
        private readonly Vector3[] vertices = new Vector3[(int)(Reach / Spacing) + 2];

        protected override bool Draw(Route route)
        {
            if (line == null)
            {
                // The game moves everything under this parent when it shifts the world origin.
                line = Create("guidance", WorldMover.OriginShiftParent, new Color(0.1f, 0.85f, 1f, 0.9f), 0.14f);
                line.transform.position = OriginShift.currentMove;
            }
            double from = route.MetresToEntry, to = Math.Max(0, from - Reach);
            int section = route.Cursor, count = 0;
            vertices[count++] = Point(route, from, ref section, 0.18f);
            for (double at = (Math.Ceiling(from / Spacing) - 1) * Spacing; at > to; at -= Spacing)
                vertices[count++] = Point(route, at, ref section, 0.18f);
            vertices[count++] = Point(route, to, ref section, 0.18f);
            line.positionCount = count;
            line.SetPositions(vertices);
            return true;
        }
    }

    // Drawn in the map's own space, so it stays on the paper wherever the map is held.
    internal sealed class MapGuide : Guide
    {
        private const double Spacing = 30; // strays under 2 m from the track, even on tight curves
        // Every map subscribes to this event for as long as it exists, stowed or not. Asking the
        // subscribers avoids searching every object in the game for one.
        private static readonly FieldInfo Subscribers =
            typeof(FastTravelDestination).GetField("DestinationUpdated", BindingFlags.Static | BindingFlags.NonPublic);
        private Vector3[] vertices; // from the destination back to the start of the route

        protected override bool Draw(Route route)
        {
            if (line == null)
            {
                var map = FindMap();
                if (map == null) return false;
                Plot(map, route);
            }
            else if (!line.gameObject.activeInHierarchy) return false;
            // Only the travelled end changes. The renderer ignores the vertices beyond its count.
            // A train to couple to can be very near, or be pushed along a little.
            int last = Math.Min(vertices.Length - 1, Math.Max(1, (int)Math.Ceiling(route.MetresToEntry / Spacing)));
            double before = (last - 1) * Spacing, step = Math.Max(0.1, Math.Min(route.Length, last * Spacing) - before);
            line.positionCount = last + 1;
            line.SetPositions(vertices);
            line.SetPosition(last, Vector3.Lerp(vertices[last - 1], vertices[last], (float)((route.MetresToEntry - before) / step)));
            return true;
        }

        private static MapMarkersController FindMap()
        {
            var subscribers = (Delegate)Subscribers.GetValue(null);
            if (subscribers == null) return null;
            foreach (var subscriber in subscribers.GetInvocationList())
                if (subscriber.Target is MapMarkersController map && map != null && map.isActiveAndEnabled) return map;
            return null;
        }

        private void Plot(MapMarkersController map, Route route)
        {
            var project = (Func<Vector3, bool, Vector3>)Delegate.CreateDelegate(typeof(Func<Vector3, bool, Vector3>), map, "GetMapPosition");
            vertices = new Vector3[Math.Max(1, (int)Math.Ceiling(route.Length / Spacing)) + 1];
            int section = 0;
            for (int i = vertices.Length - 1; i >= 0; i--)
            {
                var local = project(Point(route, Math.Min(route.Length, i * Spacing), ref section, 0), false);
                // Rotate the map's XZ plane onto the renderer's XY plane.
                vertices[i] = new Vector3(local.x, -local.z, local.y * 0.7f);
            }
            line = Create("planned route", map.transform, new Color(0.02f, 0.65f, 0.95f, 0.95f), 0.0014f);
            line.gameObject.layer = map.gameObject.layer;
            line.transform.localRotation = Quaternion.Euler(-90, 0, 0);
            line.alignment = LineAlignment.TransformZ;
        }
    }
}
