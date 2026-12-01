using GeoART.BoardRender;
using NUnit.Framework;
using UnityEngine;

namespace GeoART.Tests
{
    /// <summary>
    /// Which surface the crosshair is on when a table and a wall both lie on the view ray (ARBoardSpace.AcquireSurface
    /// composes the same steps: per surface its polygon hit, else its infinite extension, then SurfaceChoice.PreferWall).
    /// The scene is a desk against a wall: desk top y = 0.75 (z 0 to 0.6), wall z = 0.6 facing the user (-z), and an
    /// A4 sheet on the desk whose far edge is 10 cm from the wall. White paper is textureless, so the desk polygon
    /// misses the sheet; the wall polygon reaches down behind the desk (ARKit keeps what it saw from farther away).
    /// </summary>
    public class SurfaceChoiceTests
    {
        const float DeskY = 0.75f, WallZ = 0.6f;
        const float TableMargin = 0.75f, WallMargin = 1.5f;   // ARBoardSpace.PlaneExtensionMargin / WallExtensionMargin
        static readonly Vector3 DeskCenter = new Vector3(0f, DeskY, 0.3f), DeskExtents = new Vector3(0.6f, 0f, 0.3f);
        static readonly Vector3 WallCenter = new Vector3(0f, 0.9f, WallZ);
        const float WallHalfWidth = 1.0f, WallBottom = 0.3f, WallTop = 1.5f;

        // A4 portrait, far edge at z = 0.5: corners counter-clockwise seen from above.
        static readonly Vector3[] Sheet =
        {
            new Vector3(-0.105f, DeskY, 0.203f), new Vector3(0.105f, DeskY, 0.203f),
            new Vector3(0.105f, DeskY, 0.5f), new Vector3(-0.105f, DeskY, 0.5f),
        };

        static Ray RayTo(Vector3 camPos, Vector3 target) => new Ray(camPos, target - camPos);

        /// <summary>Desk: no polygon under the sheet (paper), else the extension (Corners mode).</summary>
        static SurfaceHit Desk(Ray ray, bool onPolygon)
        {
            var plane = new Plane(Vector3.up, DeskCenter);
            if (!SurfaceChoice.TryExtensionHit(ray, plane, DeskCenter, Mathf.Max(DeskExtents.x, DeskExtents.z) + TableMargin,
                                               out float t, out Vector3 point))
                return default;
            return SurfaceHit.On(onPolygon ? SurfaceSource.Polygon : SurfaceSource.Extension, ray, point, Vector3.up);
        }

        /// <summary>Wall: its polygon if the ray crosses it there, else the extension.</summary>
        static SurfaceHit Wall(Ray ray)
        {
            var normal = Vector3.back;
            var plane = new Plane(normal, WallCenter);
            if (plane.Raycast(ray, out float t) && t > 0f)
            {
                Vector3 p = ray.GetPoint(t);
                if (Mathf.Abs(p.x) <= WallHalfWidth && p.y >= WallBottom && p.y <= WallTop)
                    return SurfaceHit.On(SurfaceSource.Polygon, ray, p, normal);
            }
            float reach = Mathf.Max(WallHalfWidth, (WallTop - WallBottom) * 0.5f) + WallMargin;
            if (!SurfaceChoice.TryExtensionHit(ray, plane, WallCenter, reach, out t, out Vector3 point)) return default;
            return SurfaceHit.On(SurfaceSource.Extension, ray, point, normal);
        }

        static SurfaceHit Choose(Ray ray, bool deskPolygon = false)
        {
            SurfaceHit table = Desk(ray, deskPolygon), wall = Wall(ray);
            return SurfaceChoice.PreferWall(table, wall) ? wall : table;
        }

        [Test]
        public void SheetCornerOffDeskPolygon_WallPolygonBehindTheDesk_TakesTheDesk()
        {
            var cam = new Vector3(0.10f, 1.05f, 0.25f);   // about 37 cm from the far corner, looking down and forward
            var ray = RayTo(cam, Sheet[2]);
            SurfaceHit table = Desk(ray, false), wall = Wall(ray);

            Assert.AreEqual(SurfaceSource.Extension, table.Source);
            Assert.AreEqual(SurfaceSource.Polygon, wall.Source, "the ray goes on under the desk top into the wall polygon");
            Assert.Less(wall.Point.y, DeskY, "that wall point is below the desk top");
            Assert.Greater(wall.Distance, table.Distance);

            Assert.IsFalse(SurfaceChoice.PreferWall(table, wall), "a wall behind the desk top is hidden by the desk");
            SurfaceHit chosen = Choose(ray);
            Assert.That(Vector3.Distance(chosen.Point, Sheet[2]), Is.LessThan(1e-4f));
            Assert.That(chosen.Normal, Is.EqualTo(Vector3.up));
        }

        [Test]
        public void SheetOffDeskPolygon_EdgeToTheNextCornerLiesFlat()
        {
            var cam = new Vector3(0.10f, 1.05f, 0.25f);
            var s = new CornerPickSession();
            Ray ray = RayTo(cam, Sheet[2]);
            SurfaceHit first = Choose(ray);
            for (int i = 0; i < CornerPickSession.SteadyFrames; i++)
            {
                s.SetPlane(first.Point, first.Normal);   // UpdateAcquire, every frame before corner 1
                s.UpdateAim(ray);
            }
            Assert.IsTrue(s.TryAddCorner(), s.LastActionIssue.ToString());

            // Corner 2 along the far edge: corners 2 to 4 use the locked plane only.
            s.UpdateAim(RayTo(cam, Sheet[3]));
            Assert.IsTrue(s.AimValid, s.AimIssue.ToString());
            Vector3 edge = s.AimPoint - s.GetCorner(0);
            Assert.That(Mathf.Abs(edge.y), Is.LessThan(1e-4f), "the edge stays on the desk");
            Assert.That(edge.magnitude, Is.EqualTo(0.21f).Within(1e-3f));
            Assert.That(s.GetCorner(0).y, Is.EqualTo(DeskY).Within(1e-4f));

            // Or along the side edge, toward the user.
            s.UpdateAim(RayTo(cam, Sheet[1]));
            Assert.IsTrue(s.AimValid, s.AimIssue.ToString());
            edge = s.AimPoint - s.GetCorner(0);
            Assert.That(Mathf.Abs(edge.y), Is.LessThan(1e-4f));
            Assert.That(edge.magnitude, Is.EqualTo(0.297f).Within(1e-3f));
        }

        [Test]
        public void EveryCornerOffDeskPolygon_StandingOrSitting_TakesTheDesk()
        {
            Vector3[] cams =
            {
                new Vector3(0f, 1.10f, -0.05f), new Vector3(-0.15f, 1.05f, 0.15f), new Vector3(0.25f, 1.15f, 0.05f),
                new Vector3(0f, 1.35f, -0.25f),
            };
            foreach (var cam in cams)
                foreach (var corner in Sheet)
                {
                    SurfaceHit chosen = Choose(RayTo(cam, corner));
                    Assert.IsTrue(chosen.Found, $"{cam} -> {corner}");
                    Assert.That(chosen.Normal, Is.EqualTo(Vector3.up), $"{cam} -> {corner}: {chosen.Source}");
                    Assert.That(Vector3.Distance(chosen.Point, corner), Is.LessThan(1e-4f), $"{cam} -> {corner}");
                }
        }

        [Test]
        public void WallAboveTheDesk_AimedDownward_TakesTheWall()
        {
            var cam = new Vector3(0f, 1.30f, -0.20f);
            var onWall = new Vector3(0.1f, 1.0f, WallZ);   // on the wall polygon, above the desk
            var ray = RayTo(cam, onWall);
            SurfaceHit table = Desk(ray, false), wall = Wall(ray);
            Assert.IsTrue(table.Found, "the desk's extension is hit behind the wall, within its reach");
            Assert.AreEqual(SurfaceSource.Polygon, wall.Source);
            Assert.IsTrue(SurfaceChoice.PreferWall(table, wall));
            Assert.That(Vector3.Distance(Choose(ray).Point, onWall), Is.LessThan(1e-4f));
        }

        [Test]
        public void WallExtensionAboveTheDesk_AimedDownward_TakesTheWall()
        {
            var cam = new Vector3(0.75f, 1.25f, -0.10f);
            var offPolygon = new Vector3(1.05f, 0.85f, WallZ);   // just past the wall polygon's side, above the desk
            var ray = RayTo(cam, offPolygon);
            SurfaceHit table = Desk(ray, false), wall = Wall(ray);
            Assert.IsTrue(table.Found);
            Assert.AreEqual(SurfaceSource.Extension, wall.Source);
            Assert.IsTrue(SurfaceChoice.PreferWall(table, wall), "nearest extension, as before");
        }

        [Test]
        public void WallStraightAhead_TableTooFlatToAim_TakesTheWall()
        {
            var ray = RayTo(new Vector3(0f, 1.2f, -0.4f), new Vector3(0f, 1.15f, WallZ));
            Assert.IsFalse(Desk(ray, false).Found, "within 15 degrees of grazing the desk");
            SurfaceHit chosen = Choose(ray);
            Assert.AreEqual(SurfaceSource.Polygon, chosen.Source);
            Assert.That(chosen.Normal, Is.EqualTo(Vector3.back));
        }

        [Test]
        public void WallAboveAShelfAboveThePhone_AimedUpward_TakesTheWall()
        {
            // A shelf top (upward plane) at 1.25 m in front of the wall, seen earlier from above; the phone is below it.
            var shelfCenter = new Vector3(0f, 1.25f, 0.45f);
            var cam = new Vector3(0f, 1.10f, -0.30f);
            var onWall = new Vector3(0f, 1.40f, WallZ);
            var ray = RayTo(cam, onWall);
            Assert.IsTrue(SurfaceChoice.TryExtensionHit(ray, new Plane(Vector3.up, shelfCenter), shelfCenter, 0.4f + TableMargin,
                                                        out _, out Vector3 point));
            SurfaceHit shelf = SurfaceHit.On(SurfaceSource.Extension, ray, point, Vector3.up), wall = Wall(ray);
            Assert.Less(shelf.Distance, wall.Distance, "the ray crosses the shelf's plane first, from below");
            Assert.Less(shelf.Facing, 0f);
            Assert.AreEqual(SurfaceSource.Polygon, wall.Source);
            Assert.IsTrue(SurfaceChoice.PreferWall(shelf, wall), "polygons first, as before");
        }

        // ---------- the rule itself ----------

        static SurfaceHit Hit(SurfaceSource source, float distance, float facing = 0.7f) =>
            new SurfaceHit { Source = source, Distance = distance, Facing = facing };

        [Test]
        public void PreferWall_OnlyOneFound_TakesThatOne()
        {
            Assert.IsFalse(SurfaceChoice.PreferWall(default, default));
            Assert.IsFalse(SurfaceChoice.PreferWall(Hit(SurfaceSource.Extension, 0.4f), default));
            Assert.IsTrue(SurfaceChoice.PreferWall(default, Hit(SurfaceSource.Extension, 0.9f)));
            Assert.IsTrue(SurfaceChoice.PreferWall(default, Hit(SurfaceSource.Polygon, 0.9f)));
        }

        [Test]
        public void PreferWall_WallBehindTheTable_TakesTheTable()
        {
            foreach (var tableSource in new[] { SurfaceSource.Polygon, SurfaceSource.Extension })
                foreach (var wallSource in new[] { SurfaceSource.Polygon, SurfaceSource.Extension })
                    Assert.IsFalse(SurfaceChoice.PreferWall(Hit(tableSource, 0.4f), Hit(wallSource, 0.6f)), $"{tableSource} / {wallSource}");
        }

        [Test]
        public void PreferWall_WallBehindATablePlaneSeenFromBelow_PolygonsFirstAsBefore()
        {
            Assert.IsTrue(SurfaceChoice.PreferWall(Hit(SurfaceSource.Extension, 0.4f, -0.5f), Hit(SurfaceSource.Polygon, 0.6f)));
            Assert.IsFalse(SurfaceChoice.PreferWall(Hit(SurfaceSource.Polygon, 0.4f, -0.5f), Hit(SurfaceSource.Polygon, 0.6f)));
            Assert.IsFalse(SurfaceChoice.PreferWall(Hit(SurfaceSource.Extension, 0.4f, -0.5f), Hit(SurfaceSource.Extension, 0.6f)));
        }

        [Test]
        public void PreferWall_WallInFront_TakesTheWallUnlessOnlyItsExtensionMeetsTheTablePolygon()
        {
            Assert.IsTrue(SurfaceChoice.PreferWall(Hit(SurfaceSource.Polygon, 0.6f), Hit(SurfaceSource.Polygon, 0.4f)));
            Assert.IsTrue(SurfaceChoice.PreferWall(Hit(SurfaceSource.Extension, 0.6f), Hit(SurfaceSource.Polygon, 0.4f)));
            Assert.IsTrue(SurfaceChoice.PreferWall(Hit(SurfaceSource.Extension, 0.6f), Hit(SurfaceSource.Extension, 0.4f)));
            Assert.IsFalse(SurfaceChoice.PreferWall(Hit(SurfaceSource.Polygon, 0.6f), Hit(SurfaceSource.Extension, 0.4f)),
                           "the table ARKit sees there beats a guessed wall");
        }
    }
}
