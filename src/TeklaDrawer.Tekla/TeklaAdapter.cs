using System;
using System.Collections;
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
    /// Aligned with 12КМ2 exports: View.Shortening, StraightDimensionSet "standard"/Relative,
    /// BoltArray hole marks, SectionMark, EndView.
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

        /// <summary>
        /// Selected assemblies from the active model. Parts resolve to their parent assembly;
        /// duplicate assembly ids are collapsed so one beam is processed once.
        /// </summary>
        public List<TSM.Assembly> GetSelectedAssemblies()
        {
            var items = new List<ModelSelectionItem>();
            var byId = new Dictionary<int, TSM.Assembly>();

            var selector = new TSM.UI.ModelObjectSelector();
            var selected = selector.GetSelectedObjects();
            while (selected.MoveNext())
            {
                var assembly = selected.Current as TSM.Assembly;
                if (assembly != null)
                {
                    TrySelect(assembly);
                    int id = assembly.Identifier != null ? assembly.Identifier.ID : 0;
                    items.Add(new ModelSelectionItem
                    {
                        Kind = ModelSelectionKind.Assembly,
                        ObjectId = id,
                        AssemblyId = id
                    });
                    if (id != 0)
                        byId[id] = assembly;
                    continue;
                }

                var part = selected.Current as TSM.Part;
                if (part != null)
                {
                    TrySelect(part);
                    var parent = part.GetAssembly();
                    if (parent != null)
                        TrySelect(parent);
                    int partId = part.Identifier != null ? part.Identifier.ID : 0;
                    int assemblyId = parent != null && parent.Identifier != null ? parent.Identifier.ID : 0;
                    items.Add(new ModelSelectionItem
                    {
                        Kind = ModelSelectionKind.Part,
                        ObjectId = partId,
                        AssemblyId = assemblyId
                    });
                    if (parent != null && assemblyId != 0)
                        byId[assemblyId] = parent;
                    continue;
                }

                items.Add(new ModelSelectionItem { Kind = ModelSelectionKind.Other });
            }

            var result = new List<TSM.Assembly>();
            foreach (var id in AssemblySelection.UniqueAssemblyIds(items))
            {
                TSM.Assembly assembly;
                if (byId.TryGetValue(id, out assembly) && assembly != null)
                    result.Add(assembly);
            }

            return result;
        }

        public SelectedDrawingBatch CreateAndDimensionSelected(DrawingRules rules)
        {
            var batch = new SelectedDrawingBatch();
            rules = rules ?? DrawingRules.DefaultBeamV1();

            if (!IsModelConnected)
            {
                batch.Message = AssemblySelection.ModelDisconnectedMessage;
                return batch;
            }

            if (!IsDrawingConnected)
            {
                batch.Message = AssemblySelection.DrawingDisconnectedMessage;
                return batch;
            }

            var assemblies = GetSelectedAssemblies();
            if (assemblies.Count == 0)
            {
                batch.EmptySelection = true;
                batch.Message = AssemblySelection.EmptySelectionMessage;
                return batch;
            }

            foreach (var assembly in assemblies)
                batch.Assemblies.Add(CreateAndDimensionAssembly(assembly, rules));

            return batch;
        }

        public ViewGeometry ReadView(object teklaView, HashSet<int> memberIds)
        {
            var view = teklaView as TSD.View;
            if (view == null)
                throw new ArgumentException("teklaView must be a Tekla.Structures.Drawing.View.", "teklaView");

            var geometry = new ViewGeometry();
            geometry.ViewRole = ClassifyViewRole(view);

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

        public ViewGeometry ReadView(object teklaView, TSM.Assembly assembly)
        {
            var view = teklaView as TSD.View;
            if (view == null)
                throw new ArgumentException("teklaView must be a Tekla.Structures.Drawing.View.", "teklaView");

            var memberIds = CollectAssemblyMemberIds(assembly);
            var geometry = ReadView(view, memberIds.Count > 0 ? memberIds : null);
            EnrichFromAssembly(geometry, view, assembly, memberIds);
            return geometry;
        }

        public void ApplyViewPlan(object teklaView, ViewPlan plan, ScaleChoice scale)
        {
            var view = teklaView as TSD.View;
            if (view == null)
                throw new ArgumentException("teklaView must be a Tekla.Structures.Drawing.View.", "teklaView");

            if (scale != null && scale.Denominator > 0)
                view.Attributes.Scale = scale.Denominator;

            var shortening = plan != null ? plan.Shortening : null;
            bool cut = shortening != null && shortening.Applied;
            view.Attributes.Shortening.CutParts = cut;
            view.Attributes.Shortening.CutSkewParts = false;
            view.Attributes.Shortening.Offset = 1.0;
            view.Attributes.Shortening.CutPartType = cut
                ? View.ShorteningCutPartType.BothDirections
                : view.Attributes.Shortening.CutPartType;
            if (cut && shortening.MinimumLength > 0)
                view.Attributes.Shortening.MinimumLength = shortening.MinimumLength;

            view.Modify();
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
            if (row.Style == DimensionStyle.Ordinate)
                return;

            var ordered = DimensionGeometry.OrderAlongAxis(row.Points, row.Axis);
            var points = new PointList();
            foreach (var p in ordered)
                points.Add(new Point(p.X, p.Y, 0));

            var direction = row.Axis == Axis.X
                ? new Vector(0, row.Offset >= 0 ? 1 : -1, 0)
                : new Vector(row.Offset >= 0 ? 1 : -1, 0, 0);

            var attributes = LoadDimensionAttributes(drawingView, row.AttributeFile);
            attributes.DimensionType = DimensionSetBaseAttributes.DimensionTypes.Relative;

            var handler = new StraightDimensionSetHandler();
            handler.CreateDimensionSet(drawingView, points, direction, Math.Abs(row.Offset), attributes);
        }

        public void CreateHoleMark(object teklaView, HoleMark mark)
        {
            var view = teklaView as TSD.View;
            if (view == null)
                throw new ArgumentException("teklaView must be a Tekla.Structures.Drawing.View.", "teklaView");
            if (mark == null)
                throw new ArgumentNullException("mark");

            TSD.Bolt drawingBolt = FindDrawingBolt(view, mark.BoltId);
            if (drawingBolt == null)
                return;

            var drawingMark = new Mark(drawingBolt);
            drawingMark.Attributes.Content.Clear();
            drawingMark.Attributes.Content.Add(new TextElement(mark.Text ?? string.Empty));
            drawingMark.InsertionPoint = new Point(mark.Location.X, mark.Location.Y, 0);
            drawingMark.Insert();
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
            attributes.LoadAttributes("standard");
            var viewAttributes = new View.ViewAttributes();
            viewAttributes.Scale = view.Attributes.Scale;

            TSD.View sectionView;
            TSD.SectionMark sectionMark;
            if (!TSD.View.CreateSectionView(
                    view,
                    start,
                    end,
                    insertion,
                    depth,
                    depth,
                    viewAttributes,
                    attributes,
                    out sectionView,
                    out sectionMark))
            {
                throw new InvalidOperationException("Tekla Structures 2020 failed to create the section view.");
            }
        }

        public void Commit()
        {
            var drawing = _drawingHandler.GetActiveDrawing();
            if (drawing != null)
                drawing.CommitChanges();
            _model.CommitChanges();
        }

        public TSD.View FindFrontView(TSD.Drawing drawing)
        {
            if (drawing == null)
                return null;

            TSD.View first = null;
            var views = drawing.GetSheet().GetAllViews();
            while (views.MoveNext())
            {
                var view = views.Current as TSD.View;
                if (view == null)
                    continue;
                if (first == null)
                    first = view;
                if (view.ViewType == TSD.View.ViewTypes.FrontView)
                    return view;
            }

            return first;
        }

        public void ApplyPlan(TSD.Drawing drawing, TSD.View view, DrawingPlan plan, DrawingRules rules)
        {
            if (drawing == null)
                throw new ArgumentNullException("drawing");
            if (view == null)
                throw new ArgumentNullException("view");
            if (plan == null)
                throw new ArgumentNullException("plan");
            rules = rules ?? DrawingRules.DefaultBeamV1();

            using (var uow = new UnitOfWork(this, this))
            {
                var frontPlan = plan.Views.Find(v => v.Role == "Front") ?? (plan.Views.Count > 0 ? plan.Views[0] : null);
                uow.Writer.ApplyViewPlan(view, frontPlan, plan.Scale);
                foreach (var row in plan.Dimensions)
                    uow.Writer.CreateDimension(view, row);
                foreach (var mark in plan.HoleMarks)
                    uow.Writer.CreateHoleMark(view, mark);
                foreach (var section in plan.Sections)
                    uow.Writer.CreateSection(drawing, view, section, rules.SectionDepthMm);
                uow.Commit();
            }

            try
            {
                _drawingHandler.SaveActiveDrawing();
            }
            catch (Exception)
            {
                // CommitChanges already persisted the drawing database edits.
            }
        }

        private AssemblyDrawingOutcome CreateAndDimensionAssembly(TSM.Assembly assembly, DrawingRules rules)
        {
            var outcome = new AssemblyDrawingOutcome();
            FillAssemblyIdentity(assembly, outcome);

            try
            {
                if (!IsModelConnected)
                {
                    outcome.Error = AssemblySelection.ModelDisconnectedMessage;
                    return outcome;
                }

                if (!IsDrawingConnected)
                {
                    outcome.Error = AssemblySelection.DrawingDisconnectedMessage;
                    return outcome;
                }

                bool created;
                string error;
                TSD.AssemblyDrawing drawing;
                if (!TryCreateOrOpenAssemblyDrawing(assembly, out drawing, out created, out error))
                {
                    outcome.Error = error;
                    return outcome;
                }

                outcome.DrawingCreated = created;
                outcome.DrawingOpenedExisting = !created;

                if (!_drawingHandler.SetActiveDrawing(drawing, true))
                {
                    outcome.Error = "Не удалось открыть сборочный чертёж в Tekla.";
                    return outcome;
                }

                var frontView = FindFrontView(drawing);
                if (frontView == null)
                {
                    outcome.Error = AssemblySelection.NoFrontViewMessage;
                    return outcome;
                }

                var geometry = ReadView(frontView, assembly);
                outcome.Geometry = geometry;
                if (geometry.Parts == null || geometry.Parts.Count == 0)
                {
                    outcome.Error = "Не удалось прочитать геометрию главного вида.";
                    return outcome;
                }

                var planner = new DrawingPlanner(rules);
                var plan = planner.Plan(geometry);
                outcome.Plan = plan;
                outcome.SheetFormat = plan.SheetFormat;
                outcome.ScaleLabel = plan.Scale != null ? plan.Scale.Label : null;
                outcome.ShorteningApplied = plan.ShorteningApplied;
                outcome.DimensionCount = plan.Dimensions != null ? plan.Dimensions.Count : 0;
                outcome.SectionCount = plan.Sections != null ? plan.Sections.Count : 0;
                outcome.HoleMarkCount = plan.HoleMarks != null ? plan.HoleMarks.Count : 0;

                ApplyPlan(drawing, frontView, plan, rules);
                outcome.Success = true;
                return outcome;
            }
            catch (Exception ex)
            {
                outcome.Success = false;
                outcome.Error = ex.Message;
                return outcome;
            }
        }

        private bool TryCreateOrOpenAssemblyDrawing(
            TSM.Assembly assembly,
            out TSD.AssemblyDrawing drawing,
            out bool created,
            out string error)
        {
            drawing = null;
            created = false;
            error = null;

            CloseActiveDrawingIfNeeded();

            var candidate = new TSD.AssemblyDrawing(assembly.Identifier);
            bool inserted = false;
            try
            {
                inserted = candidate.Insert();
            }
            catch (Exception)
            {
                inserted = false;
            }

            if (inserted)
            {
                drawing = candidate;
                created = true;
                return true;
            }

            var existing = FindExistingAssemblyDrawing(assembly.Identifier.ID);
            if (existing != null)
            {
                drawing = existing;
                created = false;
                return true;
            }

            error = AssemblySelection.CreateFailedMessage;
            return false;
        }

        private TSD.AssemblyDrawing FindExistingAssemblyDrawing(int assemblyId)
        {
            if (assemblyId == 0)
                return null;

            var drawings = _drawingHandler.GetDrawings();
            while (drawings.MoveNext())
            {
                var assemblyDrawing = drawings.Current as TSD.AssemblyDrawing;
                if (assemblyDrawing == null)
                    continue;

                try
                {
                    assemblyDrawing.Select();
                }
                catch (Exception)
                {
                }

                if (assemblyDrawing.AssemblyIdentifier != null &&
                    assemblyDrawing.AssemblyIdentifier.ID == assemblyId)
                    return assemblyDrawing;
            }

            return null;
        }

        private void CloseActiveDrawingIfNeeded()
        {
            var active = _drawingHandler.GetActiveDrawing();
            if (active == null)
                return;
            _drawingHandler.CloseActiveDrawing(true);
        }

        private static void FillAssemblyIdentity(TSM.Assembly assembly, AssemblyDrawingOutcome outcome)
        {
            if (assembly == null || outcome == null)
                return;

            outcome.AssemblyId = assembly.Identifier != null ? assembly.Identifier.ID : 0;
            outcome.Name = assembly.Name;

            string mark = string.Empty;
            assembly.GetReportProperty("ASSEMBLY_POS", ref mark);
            outcome.Mark = mark;

            var main = assembly.GetMainPart() as TSM.Part;
            if (main != null)
            {
                TrySelect(main);
                if (main.Profile != null)
                    outcome.Profile = main.Profile.ProfileString;
                if (string.IsNullOrWhiteSpace(outcome.Name))
                    outcome.Name = main.Name;
            }
        }

        private HashSet<int> CollectAssemblyMemberIds(TSM.Assembly assembly)
        {
            var ids = new HashSet<int>();
            foreach (var part in CollectAssemblyParts(assembly))
            {
                if (part != null && part.Identifier != null)
                    ids.Add(part.Identifier.ID);
            }
            return ids;
        }

        private List<TSM.Part> CollectAssemblyParts(TSM.Assembly assembly)
        {
            var parts = new List<TSM.Part>();
            if (assembly == null)
                return parts;

            TrySelect(assembly);
            AddPart(parts, assembly.GetMainPart() as TSM.Part);

            var secondaries = assembly.GetSecondaries();
            if (secondaries != null)
            {
                foreach (var item in secondaries)
                    AddPart(parts, item as TSM.Part);
            }

            var subAssemblies = assembly.GetSubAssemblies();
            if (subAssemblies != null)
            {
                foreach (var item in subAssemblies)
                {
                    var sub = item as TSM.Assembly;
                    if (sub == null)
                        continue;
                    foreach (var part in CollectAssemblyParts(sub))
                        AddPart(parts, part);
                }
            }

            return parts;
        }

        private static void AddPart(List<TSM.Part> parts, TSM.Part part)
        {
            if (part == null || part.Identifier == null)
                return;
            TrySelect(part);
            foreach (var existing in parts)
            {
                if (existing.Identifier.ID == part.Identifier.ID)
                    return;
            }
            parts.Add(part);
        }

        private void EnrichFromAssembly(ViewGeometry geometry, TSD.View view, TSM.Assembly assembly, HashSet<int> memberIds)
        {
            if (geometry == null || view == null || assembly == null)
                return;

            var seenParts = new HashSet<int>();
            foreach (var part in geometry.Parts)
            {
                if (part != null)
                    seenParts.Add(part.Id);
            }

            var seenBolts = new HashSet<int>();
            foreach (var bolt in geometry.Bolts)
            {
                if (bolt != null)
                    seenBolts.Add(bolt.Id);
            }

            bool any = geometry.Bounds.Valid;
            var min = new Point(geometry.Bounds.Left, geometry.Bounds.Bottom, 0);
            var max = new Point(geometry.Bounds.Right, geometry.Bounds.Top, 0);

            foreach (var modelPart in CollectAssemblyParts(assembly))
            {
                if (modelPart == null || modelPart.Identifier == null)
                    continue;
                if (memberIds != null && memberIds.Count > 0 && !memberIds.Contains(modelPart.Identifier.ID))
                    continue;

                if (!seenParts.Contains(modelPart.Identifier.ID))
                {
                    var info = ReadPart(view, modelPart);
                    geometry.Parts.Add(info);
                    seenParts.Add(info.Id);
                    if (info.IsMain)
                    {
                        geometry.MainPartId = info.Id;
                        if (!geometry.MainPartIds.Contains(info.Id))
                            geometry.MainPartIds.Add(info.Id);
                    }
                    Expand(ref min, ref max, info.Bounds, ref any);
                }

                var bolts = modelPart.GetBolts();
                if (bolts == null)
                    continue;
                while (bolts.MoveNext())
                {
                    var group = bolts.Current as BoltGroup;
                    if (group == null || group.Identifier == null)
                        continue;
                    if (!seenBolts.Add(group.Identifier.ID))
                        continue;

                    var bolt = ReadBolt(view, group);
                    geometry.Bolts.Add(bolt);
                    foreach (var center in bolt.Centers)
                        Expand(ref min, ref max, new Bounds2(center.X, center.Y, center.X, center.Y), ref any);
                }
            }

            if (any)
                geometry.Bounds = new Bounds2(min.X, min.Y, max.X, max.Y);
        }

        private static void TrySelect(TSM.ModelObject modelObject)
        {
            if (modelObject == null)
                return;
            try
            {
                modelObject.Select();
            }
            catch (Exception)
            {
            }
        }

        private PartInfo ReadPart(TSD.View view, TSM.Part part)
        {
            var info = new PartInfo();
            info.Id = part.Identifier.ID;
            info.Position = ReadPosition(part);
            info.Name = part.Name;
            info.Profile = part.Profile != null ? part.Profile.ProfileString : string.Empty;
            info.Material = part.Material != null ? part.Material.MaterialString : string.Empty;
            info.IsMain = IsMainPart(part);
            info.IsRib = IsRib(part);
            info.IsPlate = part is ContourPlate || part is TSM.PolyBeam || StartsWithPlate(info.Profile);
            info.Role = info.IsMain ? "Main" : (info.IsRib ? "Rib" : (info.IsPlate ? "Plate" : "Part"));

            var solid = part.GetSolid();
            var min = solid.MinimumPoint;
            var max = solid.MaximumPoint;
            AddProjectedBox(view, min, max, info.Points);
            var beam = part as TSM.Beam;
            if (beam != null)
            {
                info.Points.Add(ToView(view, beam.StartPoint));
                info.Points.Add(ToView(view, beam.EndPoint));
            }

            info.Points = DimensionGeometry.OrderAlongAxis(info.Points, Axis.X);
            info.Bounds = BoundsOf(info.Points);
            info.Side = InferSide(info.Bounds);
            info.Thickness = Math.Abs(max.Z - min.Z);
            return info;
        }

        private BoltInfo ReadBolt(TSD.View view, BoltGroup group)
        {
            var info = new BoltInfo();
            info.Id = group.Identifier.ID;
            info.BoltSize = group.BoltSize;
            info.HoleDiameter = ReadHoleDiameter(group);
            info.Diameter = info.HoleDiameter > 0 ? info.HoleDiameter : group.BoltSize;
            info.HoleType = group.HoleType.ToString();
            info.Position = group.BoltStandard;

            var positions = group.BoltPositions;
            if (positions != null)
            {
                foreach (var item in positions)
                {
                    var point = item as Point;
                    if (point == null)
                        continue;
                    info.Centers.Add(ToView(view, point));
                }
            }

            info.Centers = DimensionGeometry.OrderAlongAxis(info.Centers, Axis.X);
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

        private static double ReadHoleDiameter(BoltGroup group)
        {
            double hole = 0;
            group.GetReportProperty("HOLE.DIAMETER", ref hole);
            if (hole > 0)
                return hole;
            return group.BoltSize + group.Tolerance;
        }

        private static StraightDimensionSet.StraightDimensionSetAttributes LoadDimensionAttributes(TSD.View view, string attributeFile)
        {
            string name = string.IsNullOrWhiteSpace(attributeFile) ? "standard" : attributeFile;
            TSD.ModelObject modelObject = FindDimensionModelObject(view);
            if (modelObject != null)
            {
                try
                {
                    return new StraightDimensionSet.StraightDimensionSetAttributes(modelObject, name);
                }
                catch (Exception)
                {
                    return new StraightDimensionSet.StraightDimensionSetAttributes(modelObject);
                }
            }

            // Views without a drawing ModelObject still need attributes; keep the legacy constructors as a last resort.
#pragma warning disable CS0618
            try
            {
                var attributes = new StraightDimensionSet.StraightDimensionSetAttributes();
                attributes.LoadAttributes(name);
                return attributes;
            }
            catch (Exception)
            {
                return new StraightDimensionSet.StraightDimensionSetAttributes();
            }
#pragma warning restore CS0618
        }

        private static TSD.ModelObject FindDimensionModelObject(TSD.View view)
        {
            if (view == null)
                return null;

            var objects = view.GetAllObjects();
            TSD.ModelObject fallback = null;
            while (objects.MoveNext())
            {
                var part = objects.Current as TSD.Part;
                if (part != null)
                    return part;
                if (fallback == null)
                    fallback = objects.Current as TSD.ModelObject;
            }

            return fallback;
        }

        private static TSD.Bolt FindDrawingBolt(TSD.View view, int modelId)
        {
            if (modelId == 0)
                return null;
            var objects = view.GetAllObjects(typeof(TSD.Bolt));
            while (objects.MoveNext())
            {
                var bolt = objects.Current as TSD.Bolt;
                if (bolt != null && bolt.ModelIdentifier.ID == modelId)
                    return bolt;
            }
            return null;
        }

        private static string ClassifyViewRole(TSD.View view)
        {
            if (view == null)
                return string.Empty;
            string type = view.ViewType.ToString();
            if (type.IndexOf("Front", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Front";
            if (type.IndexOf("Top", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Longitudinal";
            if (type.IndexOf("End", StringComparison.OrdinalIgnoreCase) >= 0)
                return "End";
            if (type.IndexOf("Section", StringComparison.OrdinalIgnoreCase) >= 0)
                return string.IsNullOrEmpty(view.Name) ? "Section" : view.Name;
            return view.Name ?? type;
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

        private static bool StartsWithPlate(string profile)
        {
            return !string.IsNullOrEmpty(profile) && profile.StartsWith("PL", StringComparison.OrdinalIgnoreCase);
        }

        private static XY ToView(TSD.View view, Point modelPoint)
        {
            var display = view.DisplayCoordinateSystem;
            var viewCs = view.ViewCoordinateSystem;
            var matrix = MatrixFactory.ByCoordinateSystems(display, viewCs);
            var transformed = matrix.Transform(modelPoint);
            return new XY(transformed.X, transformed.Y);
        }

        private static void AddProjectedBox(TSD.View view, Point min, Point max, List<XY> points)
        {
            points.Add(ToView(view, new Point(min.X, min.Y, min.Z)));
            points.Add(ToView(view, new Point(min.X, min.Y, max.Z)));
            points.Add(ToView(view, new Point(min.X, max.Y, min.Z)));
            points.Add(ToView(view, new Point(min.X, max.Y, max.Z)));
            points.Add(ToView(view, new Point(max.X, min.Y, min.Z)));
            points.Add(ToView(view, new Point(max.X, min.Y, max.Z)));
            points.Add(ToView(view, new Point(max.X, max.Y, min.Z)));
            points.Add(ToView(view, new Point(max.X, max.Y, max.Z)));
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
