using System.Collections.Generic;
using GeoART.BoardRender;
using NUnit.Framework;
using UnityEngine;

namespace GeoART.Tests.Verifier
{
    /// <summary>
    /// VERIFIER: which surface the crosshair takes in Corners and Quick place (ARBoardSpace.AcquireSurface with
    /// SurfaceChoice). AR Foundation is not available in EditMode, so the scene is modelled here: planes with
    /// rectangular polygons, an ARKit-style polygon raycast (all polygons on the ray, sorted by distance), and three
    /// versions of AcquireSurface written out line by line: before 2926801 (tables only), at 2926801 (first polygon
    /// of either kind, else the nearest extension), and now (nearest table and nearest wall, then PreferWall).
    /// Tables-only scenes must match before-2926801 exactly; walls-only scenes must match 2926801 exactly; mixed
    /// scenes may differ from 2926801 only where a table's extension, faced from above, lies in front of a wall polygon.
    /// </summary>
    public sealed class VerifierSurfaceChoiceTests
    {
        const float TableMargin = 0.75f, WallMargin = 1.5f;   // ARBoardSpace.PlaneExtensionMargin / WallExtensionMargin

        enum Align { Up, Down, Vertical }

        sealed class P
        {
            public string Name;
            public Align Align;
            public Vector3 Center, Normal, U, V;   // polygon: Center + a U + b V, |a| <= HalfU, |b| <= HalfV
            public float HalfU, HalfV;
            public bool Tracking = true, Subsumed;
            public Plane Infinite => new Plane(Normal, Center);
            public float MaxExtent => Mathf.Max(HalfU, HalfV);

            public static P Table(string name, Vector3 center, float halfX, float halfZ, float yawDeg = 0f)
            {
                var r = Quaternion.Euler(0f, yawDeg, 0f);
                return new P { Name = name, Align = Align.Up, Center = center, Normal = Vector3.up, U = r * Vector3.right,
                               V = r * Vector3.forward, HalfU = halfX, HalfV = halfZ };
            }

            /// <summary>A wall facing <paramref name="facing"/> (horizontal), polygon from y = bottom to top.</summary>
            public static P Wall(string name, Vector3 onWall, Vector3 facing, float halfWidth, float bottom, float top)
            {
                Vector3 n = new Vector3(facing.x, 0f, facing.z).normalized;
                return new P { Name = name, Align = Align.Vertical, Center = new Vector3(onWall.x, (bottom + top) * 0.5f, onWall.z),
                               Normal = n, U = Vector3.Cross(Vector3.up, n).normalized, V = Vector3.up,
                               HalfU = halfWidth, HalfV = (top - bottom) * 0.5f };
            }
        }

        struct Pick
        {
            public P Plane;
            public Vector3 Point, Normal;
            public bool Found => Plane != null;
        }

        struct PolyHit
        {
            public P Plane;
            public float T;
            public Vector3 Point;
        }

        static readonly List<PolyHit> s_Poly = new List<PolyHit>();

        /// <summary>ARKit PlaneWithinPolygon raycast: every polygon the ray crosses (either side), nearest first.</summary>
        static List<PolyHit> PolygonHits(List<P> scene, Ray ray)
        {
            s_Poly.Clear();
            foreach (var p in scene)
            {
                if (!p.Infinite.Raycast(ray, out float t) || t <= 0f) continue;
                Vector3 x = ray.GetPoint(t), d = x - p.Center;
                if (Mathf.Abs(Vector3.Dot(d, p.U)) <= p.HalfU && Mathf.Abs(Vector3.Dot(d, p.V)) <= p.HalfV)
                    s_Poly.Add(new PolyHit { Plane = p, T = t, Point = x });
            }
            s_Poly.Sort((a, b) => a.T.CompareTo(b.T));
            return s_Poly;
        }

        // ---------- AcquireSurface before 2926801 (allowVerticalSurfaces off, Allowed = HorizontalUp) ----------

        static Pick Before(List<P> scene, Ray ray, bool allowExtension)
        {
            foreach (var h in PolygonHits(scene, ray))
            {
                if (h.Plane.Align != Align.Up) continue;
                return new Pick { Plane = h.Plane, Point = h.Point, Normal = h.Plane.Normal };
            }
            var pick = new Pick();
            if (!allowExtension) return pick;
            float bestT = float.MaxValue;
            foreach (var p in scene)
            {
                if (!p.Tracking || p.Subsumed || p.Align != Align.Up) continue;
                Plane infinite = p.Infinite;
                if (Mathf.Abs(Vector3.Dot(ray.direction, infinite.normal)) < CornerPickSession.MinAimCos) continue;
                if (!infinite.Raycast(ray, out float t) || t <= 0f || t > CornerPickSession.MaxAimDistance || t >= bestT) continue;
                Vector3 point = ray.GetPoint(t);
                float reach = p.MaxExtent + TableMargin;
                if ((point - p.Center).sqrMagnitude > reach * reach) continue;
                bestT = t;
                pick = new Pick { Plane = p, Point = point, Normal = p.Normal };
            }
            return pick;
        }

        // ---------- AcquireSurface at 2926801 (the estimated-wall fallback is left out: nothing found = not found) ----------

        static bool Allowed(P p, bool allowVertical) => p.Align == Align.Up || (allowVertical && p.Align == Align.Vertical);

        static Pick At2926801(List<P> scene, Ray ray, bool allowExtension, bool allowVertical = true)
        {
            foreach (var h in PolygonHits(scene, ray))
            {
                if (!Allowed(h.Plane, allowVertical)) continue;
                return new Pick { Plane = h.Plane, Point = h.Point, Normal = h.Plane.Normal };
            }
            var pick = new Pick();
            float bestT = float.MaxValue;
            foreach (var p in scene)
            {
                if (!p.Tracking || p.Subsumed || !Allowed(p, allowVertical)) continue;
                if (!allowExtension && p.Align != Align.Vertical) continue;
                Plane infinite = p.Infinite;
                if (Mathf.Abs(Vector3.Dot(ray.direction, infinite.normal)) < CornerPickSession.MinAimCos) continue;
                if (!infinite.Raycast(ray, out float t) || t <= 0f || t > CornerPickSession.MaxAimDistance || t >= bestT) continue;
                Vector3 point = ray.GetPoint(t);
                float reach = p.MaxExtent + (p.Align == Align.Vertical ? WallMargin : TableMargin);
                if ((point - p.Center).sqrMagnitude > reach * reach) continue;
                bestT = t;
                pick = new Pick { Plane = p, Point = point, Normal = p.Normal };
            }
            return pick;
        }

        // ---------- AcquireSurface now (fix/corner-placement-table-lock), written out as in ARBoardSpace ----------

        static P NearestExtension(List<P> scene, Ray ray, bool vertical, bool allowVertical, out SurfaceHit found)
        {
            found = default;
            P best = null;
            foreach (var p in scene)
            {
                if (!p.Tracking || p.Subsumed || !Allowed(p, allowVertical)) continue;
                if ((p.Align == Align.Vertical) != vertical) continue;
                float reach = p.MaxExtent + (vertical ? WallMargin : TableMargin);
                if (!SurfaceChoice.TryExtensionHit(ray, p.Infinite, p.Center, reach, out float t, out Vector3 point)) continue;
                if (best != null && t >= found.Distance) continue;
                found = SurfaceHit.On(SurfaceSource.Extension, ray, point, p.Normal);
                best = p;
            }
            return best;
        }

        static Pick Now(List<P> scene, Ray ray, bool allowExtension, bool allowVertical = true) =>
            Now(scene, ray, allowExtension, allowVertical, out _, out _);

        static Pick Now(List<P> scene, Ray ray, bool allowExtension, bool allowVertical, out SurfaceHit tableHit, out SurfaceHit wallHit)
        {
            tableHit = wallHit = default;
            P tablePlane = null, wallPlane = null;
            foreach (var h in PolygonHits(scene, ray))
            {
                var p = h.Plane;
                if (!Allowed(p, allowVertical)) continue;
                bool vertical = p.Align == Align.Vertical;
                if (vertical ? wallPlane != null : tablePlane != null) continue;
                var found = SurfaceHit.On(SurfaceSource.Polygon, ray, h.Point, p.Normal);
                if (vertical) { wallHit = found; wallPlane = p; }
                else { tableHit = found; tablePlane = p; }
                if (tablePlane != null && (wallPlane != null || !allowVertical)) break;
            }
            if (tablePlane == null && allowExtension) tablePlane = NearestExtension(scene, ray, false, allowVertical, out tableHit);
            if (wallPlane == null && allowVertical) wallPlane = NearestExtension(scene, ray, true, allowVertical, out wallHit);

            if (SurfaceChoice.PreferWall(tableHit, wallHit))
                return new Pick { Plane = wallPlane, Point = wallHit.Point, Normal = wallHit.Normal };
            if (tableHit.Found)
                return new Pick { Plane = tablePlane, Point = tableHit.Point, Normal = tableHit.Normal };
            return default;
        }

        static bool Same(Pick a, Pick b) =>
            ReferenceEquals(a.Plane, b.Plane) && (!a.Found || Vector3.Distance(a.Point, b.Point) < 1e-4f);

        static string Show(Pick p) => p.Found ? $"{p.Plane.Name} at {p.Point:F3}" : "none";

        static Ray RayTo(Vector3 cam, Vector3 target) => new Ray(cam, target - cam);

        // ---------- random scenes ----------

        static float R(System.Random rng, float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);

        static List<P> RandomScene(System.Random rng, int tables, int walls, bool ceiling)
        {
            var scene = new List<P> { P.Table("floor", new Vector3(R(rng, -1f, 1f), 0f, R(rng, 0f, 2f)), R(rng, 0.5f, 2f), R(rng, 0.5f, 2f)) };
            for (int i = 0; i < tables; i++)
                scene.Add(P.Table("table" + i, new Vector3(R(rng, -1.5f, 1.5f), R(rng, 0.3f, 1.3f), R(rng, -0.5f, 2f)),
                                  R(rng, 0.05f, 0.8f), R(rng, 0.05f, 0.6f), R(rng, 0f, 360f)));
            for (int i = 0; i < walls; i++)
            {
                float yaw = R(rng, 0f, 360f) * Mathf.Deg2Rad;
                var facing = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
                float bottom = R(rng, -0.05f, 1.0f);
                scene.Add(P.Wall("wall" + i, new Vector3(R(rng, -1.5f, 1.5f), 0f, R(rng, -0.5f, 2.5f)), facing,
                                 R(rng, 0.1f, 1.2f), bottom, bottom + R(rng, 0.1f, 1.5f)));
            }
            if (ceiling)
                scene.Add(new P { Name = "ceiling", Align = Align.Down, Center = new Vector3(0f, 2.4f, 1f), Normal = Vector3.down,
                                  U = Vector3.right, V = Vector3.forward, HalfU = 2f, HalfV = 2f });
            foreach (var p in scene)
            {
                if (rng.NextDouble() < 0.08) p.Tracking = false;
                if (rng.NextDouble() < 0.05) p.Subsumed = true;
            }
            return scene;
        }

        static Ray RandomRay(System.Random rng)
        {
            var cam = new Vector3(R(rng, -1f, 1f), R(rng, 0.6f, 1.8f), R(rng, -1f, 0.8f));
            float pitch = R(rng, -85f, 35f), yaw = R(rng, -100f, 100f);
            return new Ray(cam, Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward);
        }

        /// <summary>A desk against a wall, jittered: the case the fix is for.</summary>
        static List<P> RandomDeskAgainstWall(System.Random rng, out Vector3 deskCenter)
        {
            float deskY = R(rng, 0.6f, 0.9f), wallZ = R(rng, 0.5f, 0.9f);
            deskCenter = new Vector3(R(rng, -0.2f, 0.2f), deskY, R(rng, 0.1f, wallZ - 0.2f));
            return new List<P>
            {
                P.Table("floor", new Vector3(0f, 0f, -0.35f), R(rng, 0.3f, 1f), 0.3f),            // floor in front of the desk only
                P.Table("desk", deskCenter, R(rng, 0.1f, 0.4f), R(rng, 0.05f, 0.2f)),             // small polygon: paper is textureless
                P.Wall("wall", new Vector3(0f, 0f, wallZ), Vector3.back, R(rng, 0.6f, 1.5f), R(rng, 0.2f, deskY - 0.05f), R(rng, 1.2f, 1.8f)),
            };
        }

        // ---------- oracles over many random rays ----------

        [Test]
        public void TablesOnly_ManyRandomRays_SameAsBefore2926801()
        {
            var rng = new System.Random(4111);
            int found = 0, extension = 0, rays = 0;
            for (int s = 0; s < 300; s++)
            {
                var scene = RandomScene(rng, rng.Next(0, 4), 0, rng.NextDouble() < 0.5);
                for (int r = 0; r < 60; r++, rays++)
                {
                    Ray ray = RandomRay(rng);
                    foreach (bool corners in new[] { true, false })
                    {
                        Pick before = Before(scene, ray, corners), now = Now(scene, ray, corners), off = Now(scene, ray, corners, false);
                        Assert.IsTrue(Same(before, now), $"scene {s} ray {r} corners={corners}: before {Show(before)}, now {Show(now)}");
                        Assert.IsTrue(Same(before, off), $"scene {s} ray {r} corners={corners} (walls off): before {Show(before)}, now {Show(off)}");
                        if (now.Found) found++;
                        if (corners && now.Found && PolygonHits(scene, ray).TrueForAll(h => h.Plane.Align != Align.Up)) extension++;
                    }
                }
            }
            Assert.Greater(found, rays / 6, "the random rays must find tables often");
            Assert.Greater(extension, 200, "and often off every polygon (extension)");
        }

        [Test]
        public void WallsInTheSceneButSwitchedOff_SameAsBefore2926801()
        {
            var rng = new System.Random(26);
            for (int s = 0; s < 200; s++)
            {
                var scene = RandomScene(rng, rng.Next(0, 4), rng.Next(1, 4), true);
                for (int r = 0; r < 40; r++)
                {
                    Ray ray = RandomRay(rng);
                    foreach (bool corners in new[] { true, false })
                    {
                        Pick before = Before(scene, ray, corners), now = Now(scene, ray, corners, false);
                        Assert.IsTrue(Same(before, now), $"scene {s} ray {r} corners={corners}: before {Show(before)}, now {Show(now)}");
                    }
                }
            }
        }

        [Test]
        public void WallsOnly_ManyRandomRays_SameAs2926801()
        {
            var rng = new System.Random(2926801);
            int walls = 0;
            for (int s = 0; s < 300; s++)
            {
                var scene = RandomScene(rng, 0, rng.Next(1, 4), rng.NextDouble() < 0.5);
                scene.RemoveAt(0);   // no floor either
                for (int r = 0; r < 60; r++)
                {
                    Ray ray = RandomRay(rng);
                    foreach (bool corners in new[] { true, false })
                    {
                        Pick then = At2926801(scene, ray, corners), now = Now(scene, ray, corners);
                        Assert.IsTrue(Same(then, now), $"scene {s} ray {r} corners={corners}: 2926801 {Show(then)}, now {Show(now)}");
                        if (now.Found) walls++;
                    }
                }
            }
            Assert.Greater(walls, 1000);
        }

        /// <summary>
        /// Mixed scenes: the only change from 2926801 is a table extension faced from above, in front of a wall polygon on
        /// the ray, in Corners mode; there the table is taken, as before 2926801. Quick place never changes.
        /// </summary>
        [Test]
        public void Mixed_ManyRandomRays_DifferFrom2926801OnlyWhereATableExtensionHidesAWallPolygon()
        {
            var rng = new System.Random(48);
            int changed = 0;
            for (int s = 0; s < 600; s++)
            {
                List<P> scene = s % 2 == 0 ? RandomScene(rng, rng.Next(1, 4), rng.Next(1, 4), rng.NextDouble() < 0.3)
                                           : RandomDeskAgainstWall(rng, out _);
                for (int r = 0; r < 60; r++)
                {
                    Ray ray = s % 2 == 0 ? RandomRay(rng)
                                         : RayTo(new Vector3(R(rng, -0.5f, 0.5f), R(rng, 1.0f, 1.6f), R(rng, -0.6f, 0.1f)),
                                                 new Vector3(R(rng, -0.6f, 0.6f), R(rng, 0.2f, 1.6f), R(rng, 0f, 1.0f)));

                    Pick quickThen = At2926801(scene, ray, false), quickNow = Now(scene, ray, false);
                    Assert.IsTrue(Same(quickThen, quickNow), $"Quick place, scene {s} ray {r}: {Show(quickThen)} -> {Show(quickNow)}");

                    Pick then = At2926801(scene, ray, true);
                    Pick now = Now(scene, ray, true, true, out SurfaceHit table, out SurfaceHit wall);
                    if (Same(then, now)) continue;
                    changed++;
                    string why = $"scene {s} ray {r}: 2926801 {Show(then)}, now {Show(now)}";
                    Assert.AreEqual(Align.Vertical, then.Plane.Align, why);
                    Assert.AreEqual(SurfaceSource.Polygon, wall.Source, why + ": only a wall polygon loses");
                    Assert.AreEqual(Align.Up, now.Plane.Align, why);
                    Assert.AreEqual(SurfaceSource.Extension, table.Source, why + ": only to a table extension");
                    Assert.Less(table.Distance, wall.Distance, why + ": in front of the wall");
                    Assert.Greater(table.Facing, 0f, why + ": seen from above");
                    Assert.Less(wall.Point.y, now.Point.y + 1e-4f, why + ": the wall point is below the table plane");
                    Assert.IsTrue(Same(Before(scene, ray, true), now), why + ": the table is what before-2926801 took");
                }
            }
            Assert.Greater(changed, 50, "the scenes must reach the changed case");
        }

        /// <summary>The rule alone, against 2926801's rule (nearest polygon first, else the nearest extension).</summary>
        [Test]
        public void PreferWall_EveryCombination_DiffersFrom2926801OnlyForATableExtensionFromAboveInFrontOfAWallPolygon()
        {
            var sources = new[] { SurfaceSource.None, SurfaceSource.Polygon, SurfaceSource.Extension };
            foreach (var ts in sources)
            foreach (var ws in sources)
            foreach (float td in new[] { 0.4f, 0.9f })
            foreach (float facing in new[] { 0.8f, 0.3f, -0.3f, -0.8f })
            {
                var table = new SurfaceHit { Source = ts, Distance = td, Facing = facing };
                var wall = new SurfaceHit { Source = ws, Distance = 0.65f, Facing = 0.9f };
                bool then;
                if (ws == SurfaceSource.None) then = false;
                else if (ts == SurfaceSource.None) then = true;
                else if ((ts == SurfaceSource.Polygon) == (ws == SurfaceSource.Polygon)) then = wall.Distance < table.Distance;
                else then = ws == SurfaceSource.Polygon;

                bool delta = ts == SurfaceSource.Extension && ws == SurfaceSource.Polygon && td < wall.Distance && facing > 0f;
                Assert.AreEqual(delta ? !then : then, SurfaceChoice.PreferWall(table, wall), $"table {ts} {td} facing {facing}, wall {ws}");
            }
        }

        // ---------- scenes ----------

        const float DeskY = 0.75f, WallZ = 0.6f;

        static List<P> DeskAgainstWall(out P desk, out P wall)
        {
            desk = P.Table("desk", new Vector3(0f, DeskY, 0.2f), 0.25f, 0.12f);          // polygon z 0.08..0.32 only
            wall = P.Wall("wall", new Vector3(0f, 0f, WallZ), Vector3.back, 1.0f, 0.3f, 1.6f);
            return new List<P> { desk, wall };
        }

        /// <summary>The reported bug: the far corners of a sheet off the desk polygon; the ray goes on into the wall below the desk top.</summary>
        [Test]
        public void SheetCornerOffDeskPolygon_WallPolygonUnderTheDeskTop_TakesTheDesk_2926801TookTheWall()
        {
            var scene = DeskAgainstWall(out P desk, out P wall);
            var cam = new Vector3(0.05f, 1.15f, -0.15f);
            var corner = new Vector3(0.12f, DeskY, 0.48f);
            Ray ray = RayTo(cam, corner);

            Assert.AreSame(wall, At2926801(scene, ray, true).Plane, "reproduces the bug at 2926801");
            Pick now = Now(scene, ray, true);
            Assert.AreSame(desk, now.Plane);
            Assert.That(Vector3.Distance(now.Point, corner), Is.LessThan(1e-4f));
            Assert.AreSame(desk, Before(scene, ray, true).Plane);
        }

        [Test]
        public void SheetOnTheDesk_ManyCamerasAndSheets_Corner1LocksTheDeskAndEveryEdgeLiesFlat()
        {
            var rng = new System.Random(7310);
            int bugAt2926801 = 0, sheets = 0;
            for (int k = 0; k < 400; k++)
            {
                var scene = RandomDeskAgainstWall(rng, out Vector3 deskCenter);
                P desk = scene[1];
                float y = deskCenter.y;
                // An A4 sheet somewhere on the desk front-to-back, rotated a little; corners counter-clockwise.
                float wallZ = scene[2].Center.z;
                var c = new Vector3(R(rng, -0.25f, 0.25f), y, R(rng, 0.2f, wallZ - 0.2f));   // the sheet stays in front of the wall
                var rot = Quaternion.Euler(0f, R(rng, -25f, 25f), 0f);
                Vector3 hx = rot * new Vector3(0.105f, 0f, 0f), hz = rot * new Vector3(0f, 0f, 0.1485f);
                Vector3[] sheet = { c - hx - hz, c + hx - hz, c + hx + hz, c - hx + hz };
                var cam = new Vector3(c.x + R(rng, -0.25f, 0.25f), y + R(rng, 0.25f, 0.6f), c.z - R(rng, 0.25f, 0.6f));

                int first = rng.Next(4);
                Ray ray = RayTo(cam, sheet[first]);
                if (!Before(scene, ray, true).Found) continue;   // past the desk's reach: before 2926801 nothing was found either
                Pick pick = Now(scene, ray, true);
                sheets++;
                Pick then = At2926801(scene, ray, true);
                if (then.Found && then.Plane.Align == Align.Vertical) bugAt2926801++;

                Assert.AreSame(desk, pick.Plane, $"sheet {k} corner {first}: took {Show(pick)}");
                var s = new CornerPickSession();
                for (int i = 0; i < CornerPickSession.SteadyFrames; i++)
                {
                    s.SetPlane(pick.Point, pick.Normal);   // UpdateAcquire
                    s.UpdateAim(ray);
                }
                Assert.IsTrue(s.TryAddCorner(), $"sheet {k}: {s.LastActionIssue}");
                for (int j = 1; j < 4; j++)
                {
                    s.SetPlane(desk.Center, desk.Normal);   // UpdatePicking: the locked plane
                    s.UpdateAim(RayTo(cam, sheet[(first + j) % 4]));
                    if (!s.AimValid) continue;   // too flat or too far for this camera: not an edge question
                    Vector3 edge = s.AimPoint - s.GetCorner(0);
                    Assert.That(Mathf.Abs(edge.y), Is.LessThan(1e-4f), $"sheet {k}: edge to corner {(first + j) % 4} rises");
                    Assert.That(Vector3.Distance(s.AimPoint, sheet[(first + j) % 4]), Is.LessThan(1e-3f));
                }
            }
            Assert.Greater(sheets, 300);
            Assert.Greater(bugAt2926801, 20, "the same sheets locked the wall at 2926801");
        }

        [Test]
        public void PosterOnTheWallJustAboveTheDesk_AimedDownward_TakesTheWall()
        {
            var scene = DeskAgainstWall(out P desk, out P wall);
            var cam = new Vector3(0f, 1.45f, -0.3f);
            foreach (float h in new[] { 0.78f, 0.85f, 0.95f })
            {
                Ray ray = RayTo(cam, new Vector3(0.2f, h, WallZ));
                Pick now = Now(scene, ray, true, true, out SurfaceHit table, out _);
                Assert.IsTrue(table.Found, $"{h}: the desk extension is on the ray too, behind the wall");
                Assert.AreSame(wall, now.Plane, $"poster at {h} m");
                Assert.AreSame(wall, Now(scene, ray, false).Plane, $"poster at {h} m, Quick place");
            }
        }

        [Test]
        public void WallStraightAhead_TableBelowTheView_TakesTheWall()
        {
            var desk = P.Table("desk", new Vector3(0f, 0.75f, 0.6f), 0.6f, 0.3f);
            var wall = P.Wall("wall", new Vector3(0f, 0f, 1.6f), Vector3.back, 1.5f, 0.8f, 1.8f);
            var scene = new List<P> { desk, wall };
            var cam = new Vector3(0f, 1.4f, -0.2f);
            foreach (var target in new[] { new Vector3(0f, 1.2f, 1.6f), new Vector3(0.4f, 0.95f, 1.6f), new Vector3(-0.5f, 0.82f, 1.6f) })
            {
                Ray ray = RayTo(cam, target);
                Assert.AreSame(wall, Now(scene, ray, true).Plane, target.ToString("F2"));
                Assert.AreSame(wall, Now(scene, ray, false).Plane, target.ToString("F2") + " Quick place");
            }
        }

        /// <summary>
        /// The intentional change: a wall below a coffee table's height, aimed at past the table in Corners mode, is
        /// hidden by the table's extension (it was the wall at 2926801). Quick place still takes the wall.
        /// </summary>
        [Test]
        public void LowWallPastACoffeeTable_CornersTakesTheTableExtension_QuickPlaceTakesTheWall()
        {
            var coffee = P.Table("coffee", new Vector3(0f, 0.45f, 0.5f), 0.4f, 0.3f);   // far edge z = 0.8
            var wall = P.Wall("wall", new Vector3(0f, 0f, 1.2f), Vector3.back, 1.5f, 0.1f, 1.5f);
            var scene = new List<P> { coffee, wall };
            Ray ray = RayTo(new Vector3(0f, 1.5f, -0.5f), new Vector3(0f, 0.3f, 1.2f));

            Assert.AreSame(wall, At2926801(scene, ray, true).Plane);
            Pick now = Now(scene, ray, true);
            Assert.AreSame(coffee, now.Plane, "hidden by the coffee table's plane (as before 2926801)");
            Assert.Greater(now.Point.z, 0.8f, "note: that point is in the air past the coffee table's edge");
            Assert.AreSame(wall, Now(scene, ray, false).Plane, "Quick place is unchanged");

            // Above the table top, the wall wins in Corners too.
            Assert.AreSame(wall, Now(scene, RayTo(new Vector3(0f, 1.5f, -0.5f), new Vector3(0f, 0.6f, 1.2f)), true).Plane);
        }

        [Test]
        public void ShelfTopAboveThePhone_WallAboveIt_TakesTheWall_ShelfPolygonFromBelowStaysNearest()
        {
            var shelf = P.Table("shelf", new Vector3(0f, 1.6f, 0.75f), 0.5f, 0.12f);   // polygon z 0.63..0.87, seen earlier from above
            var wall = P.Wall("wall", new Vector3(0f, 0f, 0.9f), Vector3.back, 1.2f, 1.0f, 2.2f);
            var scene = new List<P> { shelf, wall };
            var cam = new Vector3(0f, 1.3f, -0.4f);

            // Ray crosses the shelf's plane off its polygon (z < 0.63), from below, then the wall above the shelf.
            Ray ray = RayTo(cam, new Vector3(0f, 1.9f, 0.9f));
            Pick now = Now(scene, ray, true, true, out SurfaceHit table, out SurfaceHit wallHit);
            Assert.AreEqual(SurfaceSource.Extension, table.Source);
            Assert.Less(table.Facing, 0f);
            Assert.Less(table.Distance, wallHit.Distance);
            Assert.AreSame(wall, now.Plane);
            Assert.IsTrue(Same(At2926801(scene, ray, true), now));

            // Through the shelf polygon from below: the shelf polygon is nearer, as at 2926801.
            Ray through = RayTo(cam, new Vector3(0f, 1.6f, 0.8f));
            Assert.AreSame(shelf, Now(scene, through, true).Plane);
            Assert.IsTrue(Same(At2926801(scene, through, true), Now(scene, through, true)));
        }

        [Test]
        public void RayParallelOrGrazing_NoExtensionHit_NoThrow()
        {
            var desk = P.Table("desk", new Vector3(0f, 0.75f, 0.5f), 0.5f, 0.3f);
            var wall = P.Wall("wall", new Vector3(0f, 0f, 1.2f), Vector3.back, 1f, 0.3f, 1.6f);
            var scene = new List<P> { desk, wall };

            // Exactly parallel to the desk plane, at its height: the polygon raycast and the extension both miss it.
            Ray flat = new Ray(new Vector3(0f, 0.75f, -0.5f), Vector3.forward);
            Pick now = Now(scene, flat, true, true, out SurfaceHit t1, out _);
            Assert.IsFalse(t1.Found);
            Assert.AreSame(wall, now.Plane);

            // Parallel to the wall: no wall extension.
            Ray along = new Ray(new Vector3(0f, 1.2f, 1.0f), Vector3.right);
            Assert.IsFalse(Now(scene, along, true).Found);

            // 14 degrees below the horizon (inside the 15 degree limit): no table extension; 16 degrees: the extension.
            foreach (float deg in new[] { 14f, 16f })
            {
                var dir = Quaternion.Euler(deg, 0f, 0f) * Vector3.forward;
                var cam = new Vector3(0.9f, 0.75f + Mathf.Tan(deg * Mathf.Deg2Rad) * 0.7f, 0.0f);   // off the desk polygon in x
                Ray grazing = new Ray(cam, dir);
                bool ok = SurfaceChoice.TryExtensionHit(grazing, desk.Infinite, desk.Center, desk.MaxExtent + TableMargin, out _, out _);
                Assert.AreEqual(deg > 15f, ok, $"{deg} degrees");
            }

            // Pointing away from both.
            Assert.IsFalse(Now(scene, new Ray(new Vector3(0f, 1.2f, 0f), Vector3.back + Vector3.up), true).Found);

            // SurfaceHit.On with a non-unit normal and a ray along the plane: finite, facing 0.
            var h = SurfaceHit.On(SurfaceSource.Polygon, flat, new Vector3(0f, 0.75f, 0.3f), Vector3.up * 3f);
            Assert.That(h.Facing, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(h.Distance, Is.EqualTo(0.8f).Within(1e-5f));
        }

        /// <summary>
        /// Case B, unchanged since 2926801: a vertical plane whose extension crosses the ray in front of the table (here the
        /// desk's front panel, detected as a wall) still takes a sheet corner that is off the desk polygon. Documented, not fixed.
        /// </summary>
        [Test]
        public void CaseB_WallExtensionInFrontOfTheTableExtension_StillTakesTheWall()
        {
            var desk = P.Table("desk", new Vector3(0f, DeskY, 0.3f), 0.2f, 0.1f);                  // polygon z 0.2..0.4
            var front = P.Wall("desk front", new Vector3(0f, 0f, 0f), Vector3.back, 0.6f, 0.4f, 0.72f);
            var scene = new List<P> { desk, front };
            var corner = new Vector3(0.1f, DeskY, 0.5f);
            Ray ray = RayTo(new Vector3(0f, 1.2f, -0.3f), corner);

            Pick now = Now(scene, ray, true, true, out SurfaceHit table, out SurfaceHit wall);
            Assert.AreEqual(SurfaceSource.Extension, table.Source);
            Assert.AreEqual(SurfaceSource.Extension, wall.Source);
            Assert.Less(wall.Distance, table.Distance);
            Assert.AreSame(front, now.Plane, "case B: the wall extension in front wins, as at 2926801");
            Assert.IsTrue(Same(At2926801(scene, ray, true), now));
            Assert.AreSame(desk, Before(scene, ray, true).Plane, "before 2926801 it was the desk");
        }

        [Test]
        public void SeveralTablesAtDifferentHeights_NearestTableFirst_AsBefore()
        {
            var floor = P.Table("floor", new Vector3(0f, 0f, 1f), 1.5f, 1.5f);
            var coffee = P.Table("coffee", new Vector3(0f, 0.45f, 0.9f), 0.4f, 0.3f);
            var desk = P.Table("desk", new Vector3(-0.6f, 0.75f, 0.4f), 0.3f, 0.2f);
            var wall = P.Wall("wall", new Vector3(0f, 0f, 1.6f), Vector3.back, 1.5f, 0.05f, 2f);
            var scene = new List<P> { floor, coffee, desk, wall };
            var cam = new Vector3(0f, 1.4f, -0.2f);

            // On the coffee table polygon: that polygon, even though the desk's extension is crossed first.
            Ray onCoffee = RayTo(cam, new Vector3(0.1f, 0.45f, 0.9f));
            Assert.AreSame(coffee, Now(scene, onCoffee, true).Plane);
            // Off every table polygon: the nearest table extension, as before 2926801.
            Ray offAll = RayTo(cam, new Vector3(0.55f, 0.45f, 0.35f));
            Assert.IsTrue(Same(Before(scene, offAll, true), Now(scene, offAll, true)), Show(Now(scene, offAll, true)));
            // At the floor in front of the wall: the floor polygon.
            Ray toFloor = RayTo(cam, new Vector3(0.8f, 0f, 1.4f));
            Assert.AreSame(floor, Now(scene, toFloor, true).Plane);
            // At the wall above every table: the wall.
            Assert.AreSame(wall, Now(scene, RayTo(cam, new Vector3(0.9f, 1.0f, 1.6f)), true).Plane);

            var rng = new System.Random(3);
            for (int i = 0; i < 2000; i++)
            {
                Ray ray = RayTo(cam, new Vector3(R(rng, -1.2f, 1.2f), R(rng, 0f, 1.2f), R(rng, 0f, 1.6f)));
                Pick now = Now(scene, ray, true);
                if (now.Found && now.Plane.Align == Align.Up)
                    Assert.IsTrue(Same(Before(scene, ray, true), now), $"ray {i}: {Show(Before(scene, ray, true))} vs {Show(now)}");
            }
        }

        [Test]
        public void SubsumedOrNotTrackingTables_NeverGiveAnExtension_TheWallPolygonStays()
        {
            var scene = DeskAgainstWall(out P desk, out P wall);
            Ray ray = RayTo(new Vector3(0.05f, 1.15f, -0.15f), new Vector3(0.12f, DeskY, 0.48f));
            desk.Subsumed = true;
            Assert.AreSame(wall, Now(scene, ray, true).Plane, "a subsumed desk plane gives no extension, as at 2926801");
            desk.Subsumed = false;
            desk.Tracking = false;
            Assert.AreSame(wall, Now(scene, ray, true).Plane, "nor does a desk plane that is not tracking");
            desk.Tracking = true;
            Assert.AreSame(desk, Now(scene, ray, true).Plane);
        }
    }
}
