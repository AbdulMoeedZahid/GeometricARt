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

        public bool Found => Source != SurfaceSource.None;

        public static SurfaceHit On(SurfaceSource source, Ray ray, Vector3 point, Vector3 normal) =>
            new SurfaceHit { Source = source, Distance = Vector3.Dot(point - ray.origin, ray.direction.normalized), Point = point, Normal = normal };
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
        /// True if the crosshair is on <paramref name="wall"/> rather than <paramref name="table"/>: polygon hits come
        /// first (the nearer one), then the nearer extension.
        /// </summary>
        public static bool PreferWall(in SurfaceHit table, in SurfaceHit wall)
        {
            if (!wall.Found) return false;
            if (!table.Found) return true;
            bool tablePolygon = table.Source == SurfaceSource.Polygon, wallPolygon = wall.Source == SurfaceSource.Polygon;
            if (wallPolygon != tablePolygon) return wallPolygon;
            return wall.Distance < table.Distance;
        }
    }
}
