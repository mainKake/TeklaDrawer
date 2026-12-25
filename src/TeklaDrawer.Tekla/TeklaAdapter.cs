using System;
using System.Collections.Generic;
using Tekla.Structures.Drawing;
using Tekla.Structures.Geometry3d;
using Tekla.Structures.Model;
using TSD = Tekla.Structures.Drawing;
using TSM = Tekla.Structures.Model;
using Point = Tekla.Structures.Geometry3d.Point;

namespace TeklaDrawer.Tekla
{
    /// <summary>
    /// Thin Tekla Structures 2020 adapter. Core planning stays free of Open API types.
    /// </summary>
    public sealed class TeklaAdapter : IGeometryRepository, IDrawingWriter
    {
        private readonly TSM.Model _model;
        private readonly DrawingHandler _drawingHandler;

        public TeklaAdapter()
        {
            _model = new TSM.Model();
            _drawingHandler = new DrawingHandler();
        }

        public bool IsModelConnected
        {
            get { return _model.GetConnectionStatus(); }
        }

        public bool IsDrawingConnected
        {
            get { return _drawingHandler.GetConnectionStatus(); }
        }

        public TSD.Drawing GetActiveDrawing()
        {
            return _drawingHandler.GetActiveDrawing();
        }

        public ViewGeometry ReadView(object teklaView, HashSet<int> memberIds)
        {
            var view = teklaView as TSD.View;
            if (view == null)
                throw new ArgumentException("teklaView must be a Tekla.Structures.Drawing.View.", "teklaView");

            var geometry = new ViewGeometry();
            geometry.ViewRole = view.Name;

            var min = new Point(double.MaxValue, double.MaxValue, 0);
            var max = new Point(double.MinValue, double.MinValue, 0);
            bool any = false;

            var objects = view.GetAllObjects();
            while (objects.MoveNext())
            {
                var drawingPart = objects.Current as TSD.Part;
                if (drawingPart != null)
                {
                    var modelObject = _model.SelectModelObject(drawingPart.ModelIdentifier) as TSM.Part;
                    if (modelObject == null)
                        continue;
                    if (memberIds != null && memberIds.Count > 0 && !memberIds.Contains(modelObject.Identifier.ID))
                        continue;

                    var info = ReadPart(view, modelObject);
                    geometry.Parts.Add(info);
                    if (info.IsMain)
                    {
                        geometry.MainPartId = info.Id;
                        if (!geometry.MainPartIds.Contains(info.Id))
                            geometry.MainPartIds.Add(info.Id);
                    }

                    Expand(ref min, ref max, info.Bounds, ref any);
                    continue;
                }

                var drawingBolt = objects.Current as TSD.Bolt;
                if (drawingBolt != null)
                {
                    var boltGroup = _model.SelectModelObject(drawingBolt.ModelIdentifier) as BoltGroup;
                    if (boltGroup == null)
                        continue;

                    var bolt = ReadBolt(view, boltGroup);
                    geometry.Bolts.Add(bolt);
                    foreach (var center in bolt.Centers)
                    {
                        Expand(ref min, ref max, new Bounds2(center.X, center.Y, center.X, center.Y), ref any);
                    }
                }
            }

            if (any)
                geometry.Bounds = new Bounds2(min.X, min.Y, max.X, max.Y);

            return geometry;
        }

        public void CreateDimension(object view, DimensionRow row)
        {
            var drawingView = view as TSD.View;
            if (drawingView == null)
                throw new ArgumentException("view must be a Tekla.Structures.Drawing.View.", "view");
            if (row == null)
                throw new ArgumentNullException("row");
            if (row.Points == null || row.Points.Count < 2)
                return;

            var points = new PointList();
            foreach (var p in row.Points)
                points.Add(new Point(p.X, p.Y, 0));

            var direction = row.Axis == Axis.X
                ? new Vector(0, row.Offset >= 0 ? 1 : -1, 0)
                : new Vector(row.Offset >= 0 ? 1 : -1, 0, 0);

            var handler = new StraightDimensionSetHandler();
            handler.CreateDimensionSet(drawingView, points, direction, Math.Abs(row.Offset));
        }

        public void CreateSection(object drawing, object sourceView, SectionRequest section, double depth)
        {
            var teklaDrawing = drawing as TSD.Drawing;
            var view = sourceView as TSD.View;
            if (teklaDrawing == null)
                throw new ArgumentException("drawing must be a Tekla.Structures.Drawing.Drawing.", "drawing");
            if (view == null)
                throw new ArgumentException("sourceView must be a Tekla.Structures.Drawing.View.", "sourceView");
            if (section == null)
                throw new ArgumentNullException("section");

            var restriction = view.RestrictionBox;
            double minY = restriction != null ? restriction.MinPoint.Y : -depth;
            double maxY = restriction != null ? restriction.MaxPoint.Y : depth;
            double x = section.Position;

            var start = new Point(x, minY, 0);
            var end = new Point(x, maxY, 0);
            var insertion = new Point(x, minY - 80, 0);

            var attributes = new SectionMark.SectionMarkAttributes();
            view.CreateSectionView(start, end, insertion, depth, depth, new View.ViewAttributes(), attributes);
        }

        public void Commit()
        {
            var drawing = _drawingHandler.GetActiveDrawing();
            if (drawing != null)
                drawing.CommitChanges();
            _model.CommitChanges();
        }

        private PartInfo ReadPart(TSD.View view, TSM.Part part)
        {
            var info = new PartInfo();
            info.Id = part.Identifier.ID;
            info.Position = ReadPosition(part);
            info.IsMain = IsMainPart(part);
            info.IsRib = IsRib(part);
            info.IsPlate = part is ContourPlate || part is TSM.PolyBeam;
            info.Role = info.IsMain ? "Main" : (info.IsRib ? "Rib" : (info.IsPlate ? "Plate" : "Part"));

            var solid = part.GetSolid();
            var min = solid.MinimumPoint;
            var max = solid.MaximumPoint;
            var a = ToView(view, min);
            var b = ToView(view, max);
            info.Bounds = new Bounds2(
                Math.Min(a.X, b.X),
                Math.Min(a.Y, b.Y),
                Math.Max(a.X, b.X),
                Math.Max(a.Y, b.Y));
            info.Points.Add(new XY(info.Bounds.Left, info.Bounds.Bottom));
            info.Points.Add(new XY(info.Bounds.Right, info.Bounds.Top));
            info.Side = InferSide(info.Bounds);
            info.Thickness = Math.Abs(max.Z - min.Z);
            return info;
        }

        private BoltInfo ReadBolt(TSD.View view, BoltGroup group)
        {
            var info = new BoltInfo();
            info.Id = group.Identifier.ID;
            info.Diameter = group.BoltSize;
            info.Position = group.BoltStandard;

            var positions = group.BoltPositions;
            if (positions != null)
            {
                foreach (var item in positions)
                {
                    var point = item as Point;
                    if (point == null)
                        continue;
                    var viewPoint = ToView(view, point);
                    info.Centers.Add(new XY(viewPoint.X, viewPoint.Y));
                }
            }

            info.Count = info.Centers.Count;
            if (info.Centers.Count > 0)
            {
                double avgY = 0;
                foreach (var c in info.Centers) avgY += c.Y;
                avgY /= info.Centers.Count;
                info.Side = avgY >= 0 ? WebSide.Near : WebSide.Far;
            }

            return info;
        }

        private static string ReadPosition(TSM.Part part)
        {
            string position = string.Empty;
            part.GetReportProperty("PART_POS", ref position);
            if (string.IsNullOrEmpty(position))
                part.GetReportProperty("ASSEMBLY_POS", ref position);
            return position ?? string.Empty;
        }

        private static bool IsMainPart(TSM.Part part)
        {
            string main = string.Empty;
            part.GetReportProperty("MAIN_PART", ref main);
            if (string.Equals(main, "1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(main, "YES", StringComparison.OrdinalIgnoreCase))
                return true;

            var assembly = part.GetAssembly();
            if (assembly == null)
                return false;
            var mainPart = assembly.GetMainPart() as TSM.Part;
            return mainPart != null && mainPart.Identifier.ID == part.Identifier.ID;
        }

        private static bool IsRib(TSM.Part part)
        {
            string name = part.Name ?? string.Empty;
            return name.IndexOf("ребро", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("rib", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("stiff", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static XY ToView(TSD.View view, Point modelPoint)
        {
            var display = view.DisplayCoordinateSystem;
            var viewCs = view.ViewCoordinateSystem;
            var matrix = MatrixFactory.ByCoordinateSystems(display, viewCs);
            var transformed = matrix.Transform(modelPoint);
            return new XY(transformed.X, transformed.Y);
        }

        private static WebSide InferSide(Bounds2 bounds)
        {
            if (!bounds.Valid)
                return WebSide.Unknown;
            if (Math.Abs(bounds.CenterY) <= 1.0)
                return WebSide.Center;
            return bounds.CenterY > 0 ? WebSide.Near : WebSide.Far;
        }

        private static void Expand(ref Point min, ref Point max, Bounds2 bounds, ref bool any)
        {
            if (!any)
            {
                min = new Point(bounds.Left, bounds.Bottom, 0);
                max = new Point(bounds.Right, bounds.Top, 0);
                any = true;
                return;
            }

            min.X = Math.Min(min.X, bounds.Left);
            min.Y = Math.Min(min.Y, bounds.Bottom);
            max.X = Math.Max(max.X, bounds.Right);
            max.Y = Math.Max(max.Y, bounds.Top);
        }
    }
}
