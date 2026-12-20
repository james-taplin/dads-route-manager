using System;
using System.Collections.Generic;
using DV.OriginShift;
using DV.PointSet;
using UnityEngine;
using UnityModManagerNet;

namespace DadsRouteManager
{
    internal static class RailGuide
    {
        private static readonly List<Vector3> vertices = new List<Vector3>(512);
        private static LineRenderer line;
        private static Material material;
        internal static bool Enabled { get; private set; }

        internal static void Toggle()
        {
            Enabled = !Enabled;
            if (!Enabled) Hide();
        }

        internal static void Hide()
        {
            if (line != null) UnityEngine.Object.Destroy(line.gameObject);
            if (material != null) UnityEngine.Object.Destroy(material);
            line = null;
            material = null;
            vertices.Clear();
        }

        internal static void FollowOrigin()
        {
            if (line != null) line.transform.position = OriginShift.currentMove;
        }

        private static void Create()
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) throw new InvalidOperationException("Route line shader unavailable");
            material = new Material(shader);
            line = new GameObject("Yet Another Route Setter guidance").AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.sharedMaterial = material;
            line.startColor = line.endColor = new Color(0.1f, 0.85f, 1f, 0.9f);
            line.startWidth = line.endWidth = 0.14f;
            line.receiveShadows = false;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            FollowOrigin();
        }

        internal static void Refresh(Route route, UnityModManager.ModEntry entry)
        {
            if (!Enabled || route.Arrived)
            {
                if (line != null) Hide();
                return;
            }
            try
            {
                vertices.Clear();
                foreach (var segment in route.GuideSegments(500))
                    Append(segment.track.GetKinkedPointSet().points, segment.from, segment.to);
                if (line == null) Create();
                line.positionCount = vertices.Count;
                for (int i = 0; i < vertices.Count; i++) line.SetPosition(i, vertices[i]);
            }
            catch (Exception ex)
            {
                Enabled = false;
                Hide();
                entry.Logger.Warning("Route line disabled. " + ex.Message);
            }
        }

        private static Vector3 Raised(EquiPointSet.Point point) => (Vector3)point.position + point.up * 0.18f;

        private static void Append(EquiPointSet.Point[] points, double from, double to)
        {
            if (points.Length < 2) throw new InvalidOperationException("Missing track geometry");
            double lower = Math.Min(from, to);
            double upper = Math.Max(from, to);
            int start = vertices.Count;
            int low = 0;
            int high = points.Length - 1;
            while (low + 1 < high)
            {
                int middle = (low + high) / 2;
                if (points[middle].span <= lower) low = middle;
                else high = middle;
            }
            for (int i = low; i + 1 < points.Length; i++)
            {
                var a = points[i];
                var b = points[i + 1];
                double length = b.span - a.span;
                if (length <= 0) continue;
                if (vertices.Count == start)
                    vertices.Add(Vector3.Lerp(Raised(a), Raised(b), (float)((lower - a.span) / length)));
                if (b.span >= upper)
                {
                    vertices.Add(Vector3.Lerp(Raised(a), Raised(b), (float)((upper - a.span) / length)));
                    break;
                }
                vertices.Add(Raised(b));
            }
            if (from > to) vertices.Reverse(start, vertices.Count - start);
        }
    }
}
