using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TeklaDrawer
{
    /// <summary>
    /// Maps a read-only Tekla Structures 2020 drawing export (12КМ2) into Core beam/view models.
    /// </summary>
    public static class Km2ExportLoader
    {
        public static BeamAssembly LoadBeam(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Path is required.", "path");
            if (!File.Exists(path))
                throw new FileNotFoundException("12KM2 export was not found.", path);
            return ParseBeam(File.ReadAllText(path));
        }

        public static ViewGeometry LoadFrontView(string path)
        {
            var beam = LoadBeam(path);
            if (beam.Front == null)
                throw new InvalidOperationException("Export does not contain a front view.");
            return beam.Front;
        }

        public static BeamAssembly ParseBeam(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("JSON is empty.", "json");

            using (var document = JsonDocument.Parse(json))
            {
                var root = document.RootElement;
                if (!root.TryGetProperty("assembly", out var assembly))
                    throw new InvalidOperationException("Export JSON is missing assembly.");

                var beam = new BeamAssembly();
                beam.Name = ReadString(assembly, "name");
                beam.Mark = ReadString(root.GetProperty("drawing"), "mark");
                if (root.TryGetProperty("drawing", out var drawing) &&
                    drawing.TryGetProperty("sheet", out var sheet))
                {
                    double width = ReadDouble(sheet, "width");
                    double height = ReadDouble(sheet, "height");
                    beam.SheetFormat = InferSheetFormat(width, height);
                }

                var main = assembly.GetProperty("mainPart");
                beam.Profile = ReadString(main, "profile");
                beam.MainPartLength = ReadDouble(main, "length");
                beam.Height = ReadDouble(main, "height");
                beam.FlangeWidth = ReadDouble(main, "width");

                var parts3d = new List<ExportPart>();
                parts3d.Add(ReadPart(main, true));
                if (assembly.TryGetProperty("secondaryParts", out var secondary) && secondary.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in secondary.EnumerateArray())
                        parts3d.Add(ReadPart(item, false));
                }

                var bolts3d = new List<ExportBolt>();
                if (assembly.TryGetProperty("boltGroups", out var bolts) && bolts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in bolts.EnumerateArray())
                        bolts3d.Add(ReadBolt(item));
                }

                JsonElement frontView = default;
                JsonElement longView = default;
                bool hasFront = false;
                bool hasLong = false;
                if (root.TryGetProperty("views", out var views) && views.ValueKind == JsonValueKind.Array)
                {
                    foreach (var view in views.EnumerateArray())
                    {
                        string type = ReadString(view, "viewType");
                        if (!hasFront && string.Equals(type, "FrontView", StringComparison.OrdinalIgnoreCase))
                        {
                            frontView = view;
                            hasFront = true;
                        }
                    }

                    foreach (var view in views.EnumerateArray())
                    {
                        if (IsLongitudinalView(view, beam.MainPartLength))
                        {
                            longView = view;
                            hasLong = true;
                            break;
                        }
                    }
                }

                if (!hasFront && root.TryGetProperty("views", out views) && views.GetArrayLength() > 0)
                {
                    frontView = views[0];
                    hasFront = true;
                }

                beam.Front = BuildView(parts3d, bolts3d, hasFront ? frontView : default, hasFront, "Front", true);
                beam.Longitudinal = hasLong
                    ? BuildView(parts3d, bolts3d, longView, true, "Longitudinal", false)
                    : beam.Front;

                beam.Parts = beam.Front.Parts;
                beam.Bolts = beam.Front.Bolts;
                beam.MainParts = new List<PartInfo>();
                foreach (var part in beam.Parts)
                {
                    if (part != null && part.IsMain)
                        beam.MainParts.Add(part);
                }

                double envelope = AssemblyEnvelopeLength(parts3d);
                beam.Length = envelope > 0 ? envelope : beam.MainPartLength;
                if (beam.Front != null && beam.Front.Bounds.Valid)
                    beam.Length = Math.Max(beam.Length, beam.Front.Bounds.Width);

                if (beam.Height <= 0 && beam.Front != null && beam.Front.Bounds.Valid)
                    beam.Height = beam.Front.Bounds.Height;
                if (beam.FlangeWidth <= 0 && beam.Longitudinal != null && beam.Longitudinal.Bounds.Valid)
                    beam.FlangeWidth = beam.Longitudinal.Bounds.Height;

                InferSidesFromLongitudinal(beam);
                return beam;
            }
        }

        private static ViewGeometry BuildView(
            List<ExportPart> parts3d,
            List<ExportBolt> bolts3d,
            JsonElement view,
            bool hasView,
            string role,
            bool heightIsVertical)
        {
            var geometry = new ViewGeometry();
            geometry.ViewRole = role;

            double[] origin;
            double[] axisX;
            double[] axisY;
            if (hasView && view.ValueKind == JsonValueKind.Object && view.TryGetProperty("displayCoordinateSystem", out var cs))
            {
                origin = ReadPoint(cs, "origin");
                axisX = ReadPoint(cs, "axisX");
                axisY = ReadPoint(cs, "axisY");
            }
            else
            {
                origin = new[] { 0.0, 0.0, 0.0 };
                axisX = new[] { 1.0, 0.0, 0.0 };
                axisY = heightIsVertical ? new[] { 0.0, 0.0, 1.0 } : new[] { 0.0, 1.0, 0.0 };
            }

            bool any = false;
            double minX = 0, minY = 0, maxX = 0, maxY = 0;

            foreach (var src in parts3d)
            {
                var info = new PartInfo();
                info.Id = src.Id;
                info.Position = src.Position;
                info.Name = src.Name;
                info.Profile = src.Profile;
                info.Material = src.Material;
                info.IsMain = src.IsMain;
                info.IsRib = src.IsRib;
                info.IsPlate = src.IsPlate;
                info.Role = src.IsMain ? "Main" : (src.IsRib ? "Rib" : (src.IsPlate ? "Plate" : "Part"));
                info.Thickness = src.Thickness;

                var corners = ProjectBox(src.Min, src.Max, origin, axisX, axisY);
                info.Points.AddRange(corners);
                info.Bounds = BoundsOf(corners);
                geometry.Parts.Add(info);

                if (info.IsMain)
                {
                    geometry.MainPartId = info.Id;
                    if (!geometry.MainPartIds.Contains(info.Id))
                        geometry.MainPartIds.Add(info.Id);
                }

                Expand(info.Bounds, ref minX, ref minY, ref maxX, ref maxY, ref any);
            }

            foreach (var src in bolts3d)
            {
                var bolt = new BoltInfo();
                bolt.Id = src.Id;
                bolt.BoltSize = src.BoltSize;
                bolt.HoleDiameter = src.HoleDiameter > 0 ? src.HoleDiameter : src.BoltSize;
                bolt.Diameter = bolt.HoleDiameter;
                bolt.HoleType = src.HoleType;
                bolt.Position = src.Standard;
                bolt.Count = src.Positions.Count;
                foreach (var pos in src.Positions)
                    bolt.Centers.Add(Project(pos, origin, axisX, axisY));
                bolt.Centers = DimensionGeometry.OrderAlongAxis(bolt.Centers, Axis.Y);
                geometry.Bolts.Add(bolt);

                foreach (var center in bolt.Centers)
                    Expand(new Bounds2(center.X, center.Y, center.X, center.Y), ref minX, ref minY, ref maxX, ref maxY, ref any);
            }

            if (any)
                geometry.Bounds = new Bounds2(minX, minY, maxX, maxY);

            NormalizeView(geometry);
            return geometry;
        }

        private static void NormalizeView(ViewGeometry geometry)
        {
            if (geometry == null || !geometry.Bounds.Valid)
                return;

            double dx = geometry.Bounds.Left;
            double dy = geometry.Bounds.Bottom;
            geometry.Bounds = Shift(geometry.Bounds, dx, dy);

            foreach (var part in geometry.Parts)
            {
                if (part == null) continue;
                part.Bounds = Shift(part.Bounds, dx, dy);
                for (int i = 0; i < part.Points.Count; i++)
                    part.Points[i] = new XY(part.Points[i].X - dx, part.Points[i].Y - dy);
            }

            foreach (var bolt in geometry.Bolts)
            {
                if (bolt == null || bolt.Centers == null) continue;
                for (int i = 0; i < bolt.Centers.Count; i++)
                    bolt.Centers[i] = new XY(bolt.Centers[i].X - dx, bolt.Centers[i].Y - dy);
            }
        }

        private static void InferSidesFromLongitudinal(BeamAssembly beam)
        {
            var source = beam.Longitudinal ?? beam.Front;
            if (source == null)
                return;

            double axisY = 0;
            foreach (var part in source.Parts)
            {
                if (part != null && part.IsMain && part.Bounds.Valid)
                {
                    axisY = part.Bounds.CenterY;
                    break;
                }
            }
            if (axisY == 0 && source.Bounds.Valid)
                axisY = source.Bounds.CenterY;

            var sideById = new Dictionary<int, WebSide>();
            foreach (var part in source.Parts)
            {
                if (part == null) continue;
                WebSide side;
                if (part.IsMain)
                    side = WebSide.Center;
                else if (!part.Bounds.Valid)
                    side = WebSide.Unknown;
                else if (Math.Abs(part.Bounds.CenterY - axisY) <= 1.0)
                    side = WebSide.Both;
                else
                    side = part.Bounds.CenterY >= axisY ? WebSide.Near : WebSide.Far;
                part.Side = side;
                sideById[part.Id] = side;
            }

            foreach (var bolt in source.Bolts)
            {
                if (bolt == null) continue;
                if (bolt.Centers == null || bolt.Centers.Count == 0)
                {
                    bolt.Side = WebSide.Center;
                    continue;
                }
                double avg = 0;
                foreach (var c in bolt.Centers) avg += c.Y;
                avg /= bolt.Centers.Count;
                if (Math.Abs(avg - axisY) <= 1.0)
                    bolt.Side = WebSide.Both;
                else
                    bolt.Side = avg >= axisY ? WebSide.Near : WebSide.Far;
            }

            if (beam.Front != null && beam.Front != source)
            {
                foreach (var part in beam.Front.Parts)
                {
                    if (part != null && sideById.ContainsKey(part.Id))
                        part.Side = sideById[part.Id];
                }

                var boltSide = new Dictionary<int, WebSide>();
                foreach (var bolt in source.Bolts)
                {
                    if (bolt != null)
                        boltSide[bolt.Id] = bolt.Side;
                }
                foreach (var bolt in beam.Front.Bolts)
                {
                    if (bolt != null && boltSide.ContainsKey(bolt.Id))
                        bolt.Side = boltSide[bolt.Id];
                }
            }
        }

        private static bool IsLongitudinalView(JsonElement view, double mainLength)
        {
            string type = ReadString(view, "viewType");
            if (string.Equals(type, "TopView", StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.Equals(type, "SectionView", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!view.TryGetProperty("restrictionBox", out var box))
                return false;
            var min = ReadPoint(box, "min");
            var max = ReadPoint(box, "max");
            double spanX = Math.Abs(max[0] - min[0]);
            return mainLength > 0 && spanX >= mainLength * 0.5;
        }

        private static ExportPart ReadPart(JsonElement element, bool isMain)
        {
            var part = new ExportPart();
            part.Id = ReadInt(element, "id");
            part.Name = ReadString(element, "name");
            part.Profile = ReadString(element, "profile");
            part.Material = ReadString(element, "material");
            part.Position = ReadString(element, "partPosition");
            part.IsMain = isMain || ReadBool(element, "isMainPart");
            part.Length = ReadDouble(element, "length");
            string type = ReadString(element, "type");
            part.IsPlate = string.Equals(type, "ContourPlate", StringComparison.OrdinalIgnoreCase)
                || StartsWithProfile(part.Profile, "PL");
            part.IsRib = !part.IsMain && IsRibName(part.Name);

            if (element.TryGetProperty("boundingBox", out var box))
            {
                part.Min = ReadPoint(box, "min");
                part.Max = ReadPoint(box, "max");
            }
            else
            {
                part.Min = new[] { 0.0, 0.0, 0.0 };
                part.Max = new[] { 0.0, 0.0, 0.0 };
            }

            part.Thickness = Math.Min(
                Math.Abs(part.Max[0] - part.Min[0]),
                Math.Min(Math.Abs(part.Max[1] - part.Min[1]), Math.Abs(part.Max[2] - part.Min[2])));
            return part;
        }

        private static ExportBolt ReadBolt(JsonElement element)
        {
            var bolt = new ExportBolt();
            bolt.Id = ReadInt(element, "id");
            bolt.BoltSize = ReadDouble(element, "boltSize");
            bolt.HoleDiameter = ReadDouble(element, "holeDiameter");
            bolt.HoleType = ReadString(element, "holeType");
            bolt.Standard = ReadString(element, "boltStandard");
            bolt.Positions = new List<double[]>();
            if (element.TryGetProperty("positions", out var positions) && positions.ValueKind == JsonValueKind.Array)
            {
                foreach (var pos in positions.EnumerateArray())
                    bolt.Positions.Add(ReadRawPoint(pos));
            }
            return bolt;
        }

        private static double AssemblyEnvelopeLength(List<ExportPart> parts)
        {
            bool any = false;
            double minX = 0, maxX = 0;
            foreach (var part in parts)
            {
                if (!any)
                {
                    minX = Math.Min(part.Min[0], part.Max[0]);
                    maxX = Math.Max(part.Min[0], part.Max[0]);
                    any = true;
                }
                else
                {
                    minX = Math.Min(minX, Math.Min(part.Min[0], part.Max[0]));
                    maxX = Math.Max(maxX, Math.Max(part.Min[0], part.Max[0]));
                }
            }
            return any ? maxX - minX : 0;
        }

        private static List<XY> ProjectBox(double[] min, double[] max, double[] origin, double[] axisX, double[] axisY)
        {
            var points = new List<XY>(8);
            for (int ix = 0; ix < 2; ix++)
            {
                for (int iy = 0; iy < 2; iy++)
                {
                    for (int iz = 0; iz < 2; iz++)
                    {
                        var world = new[]
                        {
                            ix == 0 ? min[0] : max[0],
                            iy == 0 ? min[1] : max[1],
                            iz == 0 ? min[2] : max[2]
                        };
                        points.Add(Project(world, origin, axisX, axisY));
                    }
                }
            }
            return points;
        }

        private static XY Project(double[] world, double[] origin, double[] axisX, double[] axisY)
        {
            double dx = world[0] - origin[0];
            double dy = world[1] - origin[1];
            double dz = world[2] - origin[2];
            return new XY(
                dx * axisX[0] + dy * axisX[1] + dz * axisX[2],
                dx * axisY[0] + dy * axisY[1] + dz * axisY[2]);
        }

        private static Bounds2 BoundsOf(List<XY> points)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var p in points)
            {
                minX = Math.Min(minX, p.X);
                minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X);
                maxY = Math.Max(maxY, p.Y);
            }
            return new Bounds2(minX, minY, maxX, maxY);
        }

        private static void Expand(Bounds2 bounds, ref double minX, ref double minY, ref double maxX, ref double maxY, ref bool any)
        {
            if (!any)
            {
                minX = bounds.Left;
                minY = bounds.Bottom;
                maxX = bounds.Right;
                maxY = bounds.Top;
                any = true;
                return;
            }

            minX = Math.Min(minX, bounds.Left);
            minY = Math.Min(minY, bounds.Bottom);
            maxX = Math.Max(maxX, bounds.Right);
            maxY = Math.Max(maxY, bounds.Top);
        }

        private static Bounds2 Shift(Bounds2 bounds, double dx, double dy)
        {
            return new Bounds2(bounds.Left - dx, bounds.Bottom - dy, bounds.Right - dx, bounds.Top - dy);
        }

        private static string InferSheetFormat(double width, double height)
        {
            double longSide = Math.Max(width, height);
            double shortSide = Math.Min(width, height);
            if (Near(longSide, 594) && Near(shortSide, 420)) return "A2";
            if (Near(longSide, 420) && Near(shortSide, 297)) return "A3";
            if (Near(longSide, 841) && Near(shortSide, 594)) return "A1";
            if (Near(longSide, 297) && Near(shortSide, 210)) return "A4";
            return "A3";
        }

        private static bool Near(double a, double b)
        {
            return Math.Abs(a - b) < 1.0;
        }

        private static bool IsRibName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            return name.IndexOf("ребро", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("rib", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("stiff", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Stiffener", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool StartsWithProfile(string profile, string prefix)
        {
            return !string.IsNullOrEmpty(profile) && profile.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string ReadString(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
                return string.Empty;
            if (value.ValueKind == JsonValueKind.String)
                return value.GetString() ?? string.Empty;
            if (value.ValueKind == JsonValueKind.Number)
                return value.ToString();
            return string.Empty;
        }

        private static double ReadDouble(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
                return 0;
            if (value.ValueKind == JsonValueKind.Number)
                return value.GetDouble();
            double parsed;
            if (value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), out parsed))
                return parsed;
            return 0;
        }

        private static int ReadInt(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
                return 0;
            if (value.ValueKind == JsonValueKind.Number)
                return value.GetInt32();
            return 0;
        }

        private static bool ReadBool(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
                return false;
            return value.ValueKind == JsonValueKind.True;
        }

        private static double[] ReadPoint(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
                return new[] { 0.0, 0.0, 0.0 };
            return ReadRawPoint(value);
        }

        private static double[] ReadRawPoint(JsonElement value)
        {
            var point = new[] { 0.0, 0.0, 0.0 };
            if (value.ValueKind != JsonValueKind.Array)
                return point;
            int i = 0;
            foreach (var item in value.EnumerateArray())
            {
                if (i >= 3) break;
                if (item.ValueKind == JsonValueKind.Number)
                    point[i] = item.GetDouble();
                i++;
            }
            return point;
        }

        private sealed class ExportPart
        {
            public int Id;
            public string Name;
            public string Profile;
            public string Material;
            public string Position;
            public bool IsMain;
            public bool IsRib;
            public bool IsPlate;
            public double Length;
            public double Thickness;
            public double[] Min;
            public double[] Max;
        }

        private sealed class ExportBolt
        {
            public int Id;
            public double BoltSize;
            public double HoleDiameter;
            public string HoleType;
            public string Standard;
            public List<double[]> Positions;
        }
    }
}
