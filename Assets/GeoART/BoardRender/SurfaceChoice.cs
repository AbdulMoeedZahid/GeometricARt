using UnityEngine;

namespace GeoART.BoardRender
{
    /// <summary>How the surface under the crosshair was found.</summary>
    public enum SurfaceSource : byte
    {
        None,
        /// <summary>The view ray hits the plane's detected polygon (ARKit/ARCore raycast).</summary>
        Polygon,
        /// <summary>Off the polygon: the ray hits the plane's infinite extension close to the plane.</summary>
        Extension,
        /// <summary>A wall fitted to feature points (<see cref="WallEstimator"/>); no detected plane.</summary>
        EstimatedWall,
    }

    /// <summary>One candidate surface on the view ray: a table (upward plane, also the floor) or a wall (vertical plane).</summary>
    public struct SurfaceHit
    {
        public SurfaceSource Source;
        /// <summary>Distance along the view ray, metres.</summary>
        public float Distance;
        public Vector3 Point, Normal;
        /// <summary>-cos(view ray, normal): positive when the view comes onto the surface's front (a table from above).</summary>
        public float Facing;

        public bool Found => Source != SurfaceSource.None;

        public static SurfaceHit On(SurfaceSource source, Ray ray, Vector3 point, Vector3 normal)
        {
            Vector3 dir = ray.direction.normalized;
            return new SurfaceHit
            {
                Source = source, Distance = Vector3.Dot(point - ray.origin, dir), Point = point, Normal = normal,
                Facing = -Vector3.Dot(dir, normal.normalized),
            };
        }
    }

    /// <summary>
    /// Surface choice under the crosshair, shared by ARBoardSpace and the EditMode tests (no AR Foundation).
    /// ARBoardSpace finds the nearest table and the nearest wall on the view ray separately (each: polygon hit first,
    /// else the infinite extension) and asks <see cref="PreferWall"/> which one the crosshair is on.
    /// </summary>
    public static class SurfaceChoice
    {
        /// <summary>
        /// The ray against a plane's infinite extension: faced (not within 15 degrees of grazing), in front of the ray,
        /// within <see cref="CornerPickSession.MaxAimDistance"/>, and within <paramref name="reach"/> of the plane's centre.
        /// </summary>
        public static bool TryExtensionHit(Ray ray, Plane infinite, Vector3 center, float reach, out float t, out Vector3 point)
        {
            point = default;
            t = 0f;
            if (Mathf.Abs(Vector3.Dot(ray.direction, infinite.normal)) < CornerPickSession.MinAimCos) return false;
            if (!infinite.Raycast(ray, out t) || t <= 0f || t > CornerPickSession.MaxAimDistance) return false;
            point = ray.GetPoint(t);
            return (point - center).sqrMagnitude <= reach * reach;
        }

        /// <summary>
        /// True if the crosshair is on <paramref name="wall"/> rather than <paramref name="table"/>. The wall must be in
        /// front of the table on the ray: a wall the ray reaches only after crossing the table's plane is below the table
        /// top, hidden by it. That happens on a desk against a wall: the paper corner is off the desk polygon (white
        /// paper is textureless), so the ray goes on under the desk top into the wall polygon, which ARKit keeps from
        /// farther away. Taking that wall locked corner 1 on it, and the edges to the next corners stood up off the
        /// table. A wall in front still wins (above the desk, aimed downward), except that a wall's extension never
        /// beats a table polygon (the surface ARKit actually sees there), as before. Seen from below (a shelf top above
        /// the phone), a table's plane hides nothing above it: polygons first, then the nearer, as before.
        /// </summary>
        public static bool PreferWall(in SurfaceHit table, in SurfaceHit wall)
        {
            if (!wall.Found) return false;
            if (!table.Found) return true;
            bool wallPolygon = wall.Source == SurfaceSource.Polygon, tablePolygon = table.Source == SurfaceSource.Polygon;
            if (wall.Distance < table.Distance) return wallPolygon || !tablePolygon;
            return table.Facing <= 0f && wallPolygon && !tablePolygon;
        }
    }
}
