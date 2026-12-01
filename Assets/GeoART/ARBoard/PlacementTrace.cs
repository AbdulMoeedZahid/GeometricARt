using System;
using System.Globalization;
using System.IO;
using System.Text;
using GeoART.BoardRender;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace GeoART.ARBoard
{
    /// <summary>
    /// Dev trace of corner placement for device debugging (ARBoardSpace.writePlacementTrace): which surface each corner
    /// tap took (source, alignment, normal, distance, and the table and wall candidates it was chosen from), the picker
    /// plane, lock changes while picking, and surface switches before a tap. Events only, never per frame: lines are
    /// buffered and appended to Application.persistentDataPath/placement_trace.txt on taps, lock changes, placement and
    /// pause. The file restarts when it passes MaxFileBytes. Pull it from the iPhone with
    ///   xcrun devicectl device copy from --device 00008120-000414810C78C01E --domain-type appDataContainer
    ///     --domain-identifier edu.usf.cap4111.geometricart --source Documents/placement_trace.txt --destination .
    /// </summary>
    sealed class PlacementTrace
    {
        const string FileName = "placement_trace.txt";
        const int MaxFileBytes = 512 * 1024, MaxPendingChars = 16 * 1024;
        static readonly CultureInfo s_Invariant = CultureInfo.InvariantCulture;

        readonly StringBuilder _pending = new StringBuilder(2048);
        string _path;
        bool _started, _failed;

        public static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

        public void Line(string text)
        {
            if (_failed) return;
            if (_pending.Length > MaxPendingChars)   // many surface switches and no tap: keep the latest ones
                _pending.Clear().Append("(earlier lines dropped)\n");
            _pending.Append(Time.unscaledTime.ToString("0.000", s_Invariant)).Append(' ').Append(text).Append('\n');
        }

        public void Flush()
        {
            if (_failed || _pending.Length == 0) return;
            try
            {
                if (!_started)
                {
                    _path = FilePath;
                    if (File.Exists(_path) && new FileInfo(_path).Length > MaxFileBytes) File.Delete(_path);
                    File.AppendAllText(_path, $"--- session {DateTime.Now:yyyy-MM-dd HH:mm:ss} app {Application.version} " +
                                              $"{SystemInfo.deviceModel}\n");
                    _started = true;
                }
                File.AppendAllText(_path, _pending.ToString());
            }
            catch (Exception e)
            {
                _failed = true;   // never retry every event
                Debug.LogWarning($"PlacementTrace: {e.Message}");
            }
            _pending.Clear();
        }

        public static string V(Vector3 v) =>
            string.Format(s_Invariant, "({0:0.000},{1:0.000},{2:0.000})", v.x, v.y, v.z);

        public static string Describe(ARPlane p) =>
            p == null ? "none" : string.Format(s_Invariant, "{0} {1} n={2} c={3} ext={4:0.00}x{5:0.00}",
                                                 p.trackableId, p.alignment, V(p.normal), V(p.center), p.extents.x, p.extents.y);

        public static string Hit(string label, in SurfaceHit h, ARPlane p) =>
            !h.Found ? label + "=none"
                     : string.Format(s_Invariant, "{0}={1} d={2:0.000} at={3} plane=[{4}]", label, h.Source, h.Distance, V(h.Point), Describe(p));
    }
}
