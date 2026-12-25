using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TeklaDrawer
{
    public sealed class DrawingPlanner
    {
        private readonly DrawingRules _rules;

        public DrawingPlanner()
            : this(DrawingRules.DefaultBeamV1())
        {
        }

        public DrawingPlanner(DrawingRules rules)
        {
            _rules = rules ?? DrawingRules.DefaultBeamV1();
        }

        public DrawingRules Rules { get { return _rules; } }

        public DrawingPlan Plan(ViewGeometry geometry)
        {
            return PlanBeam(BeamAssembly.FromView(geometry), _rules);
        }

        public DrawingPlan PlanBeam(BeamAssembly beam)
        {
            return PlanBeam(beam, _rules);
        }

        public static DrawingPlan PlanBeam(BeamAssembly beam, DrawingRules rules)
        {
            if (beam == null) throw new ArgumentNullException("beam");
            rules = rules ?? DrawingRules.DefaultBeamV1();

            var plan = new DrawingPlan();
            plan.RulesName = rules.Name;
            plan.SheetFormat = string.IsNullOrWhiteSpace(rules.SheetFormat) ? "A3" : rules.SheetFormat;

            NormalizeBeam(beam);
            CollectMainPartPositions(beam, plan);

            var sheet = rules.ResolveSheet();
            var layout = MeasureLayout(beam, rules);
            plan.Scale = ChooseScale(layout.Width, layout.Height, sheet, rules);
            ApplyShortening(beam, layout, sheet, plan, rules);

            var front = PlanFrontView(beam, rules);
            var longitudinal = PlanLongitudinalView(beam, rules);
            var sections = PlanCrossSections(beam, rules);

            plan.Views.Add(front);
            plan.Views.Add(longitudinal);
            foreach (var section in sections)
                plan.Views.Add(section);

            Flatten(plan);

            if (!rules.IncludeHoleMarks)
                plan.HoleMarks.Clear();

            if (plan.Scale == null)
                plan.Warnings.Add("Не удалось выбрать масштаб ГОСТ 2.302.");

            return plan;
        }

        private static void NormalizeBeam(BeamAssembly beam)
        {
            if (beam.Parts == null) beam.Parts = new List<PartInfo>();
            if (beam.Bolts == null) beam.Bolts = new List<BoltInfo>();
            if (beam.MainParts == null) beam.MainParts = new List<PartInfo>();

            if (beam.Front == null && beam.Longitudinal != null)
                beam.Front = beam.Longitudinal;
            if (beam.Longitudinal == null && beam.Front != null)
                beam.Longitudinal = beam.Front;

            if (beam.Front != null)
            {
                if (beam.Parts.Count == 0 && beam.Front.Parts != null)
                    beam.Parts = beam.Front.Parts;
                if (beam.Bolts.Count == 0 && beam.Front.Bolts != null)
                    beam.Bolts = beam.Front.Bolts;
                if (!beam.Front.Bounds.Valid && beam.Length > 0 && beam.Height > 0)
                    beam.Front.Bounds = new Bounds2(0, 0, beam.Length, beam.Height);
            }

            if (beam.Length <= 0)
            {
                if (beam.Front != null && beam.Front.Bounds.Valid)
                    beam.Length = beam.Front.Bounds.Width;
                else
                    beam.Length = InferLength(beam);
            }

            if (beam.Height <= 0)
            {
                if (beam.Front != null && beam.Front.Bounds.Valid)
                    beam.Height = beam.Front.Bounds.Height;
                else
                    beam.Height = InferHeight(beam);
            }

            if (beam.FlangeWidth <= 0)
                beam.FlangeWidth = beam.Height;

            InferMissingSides(beam);
            EnsureMainParts(beam);
        }

        private static void EnsureMainParts(BeamAssembly beam)
        {
            if (beam.MainParts.Count > 0)
                return;

            foreach (var part in beam.Parts)
            {
                if (part != null && part.IsMain)
                    beam.MainParts.Add(part);
            }

            if (beam.MainParts.Count == 0 && beam.Front != null)
            {
                var ids = new HashSet<int>();
                if (beam.Front.MainPartId != 0)
                    ids.Add(beam.Front.MainPartId);
                if (beam.Front.MainPartIds != null)
                {
                    foreach (var id in beam.Front.MainPartIds)
                        ids.Add(id);
                }

                foreach (var part in beam.Parts)
                {
                    if (part != null && ids.Contains(part.Id))
                    {
                        part.IsMain = true;
                        beam.MainParts.Add(part);
                    }
                }
            }
        }

        private static void InferMissingSides(BeamAssembly beam)
        {
            double axisY = 0;
            if (beam.Front != null && beam.Front.Bounds.Valid)
                axisY = beam.Front.Bounds.CenterY;
            else if (beam.Height > 0)
                axisY = beam.Height * 0.5;

            foreach (var part in beam.Parts)
            {
                if (part == null || part.Side != WebSide.Unknown)
                    continue;
                if (part.IsMain)
                {
                    part.Side = WebSide.Center;
                    continue;
                }

                double cy = part.Bounds.Valid ? part.Bounds.CenterY : axisY;
                if (Math.Abs(cy - axisY) <= 1.0)
                    part.Side = WebSide.Both;
                else
                    part.Side = cy >= axisY ? WebSide.Near : WebSide.Far;
            }

            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Side != WebSide.Unknown)
                    continue;
                if (bolt.Centers == null || bolt.Centers.Count == 0)
                {
                    bolt.Side = WebSide.Center;
                    continue;
                }

                double avg = bolt.Centers.Average(c => c.Y);
                if (Math.Abs(avg - axisY) <= 1.0)
                    bolt.Side = WebSide.Both;
                else
                    bolt.Side = avg >= axisY ? WebSide.Near : WebSide.Far;
            }
        }

        private static double InferLength(BeamAssembly beam)
        {
            double max = 0;
            foreach (var part in beam.Parts)
            {
                if (part != null && part.Bounds.Valid)
                    max = Math.Max(max, part.Bounds.Right);
            }
            return max;
        }

        private static double InferHeight(BeamAssembly beam)
        {
            double min = double.MaxValue;
            double max = double.MinValue;
            foreach (var part in beam.Parts)
            {
                if (part == null || !part.Bounds.Valid) continue;
                min = Math.Min(min, part.Bounds.Bottom);
                max = Math.Max(max, part.Bounds.Top);
            }
            if (min == double.MaxValue) return 0;
            return max - min;
        }

        private static void CollectMainPartPositions(BeamAssembly beam, DrawingPlan plan)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in beam.MainParts)
            {
                if (part == null || string.IsNullOrWhiteSpace(part.Position))
                    continue;
                if (seen.Add(part.Position))
                    plan.MainPartPositions.Add(part.Position);
            }

            foreach (var part in beam.Parts)
            {
                if (part == null || !part.IsMain || string.IsNullOrWhiteSpace(part.Position))
                    continue;
                if (seen.Add(part.Position))
                    plan.MainPartPositions.Add(part.Position);
            }
        }

        private struct LayoutSize
        {
            public double Width;
            public double Height;
        }

        private static LayoutSize MeasureLayout(BeamAssembly beam, DrawingRules rules)
        {
            double reserve = rules.DimensionReserveMm;
            double frontH = Math.Max(beam.Height, 1);
            double longH = Math.Max(beam.Height, 1);
            double sectionH = Math.Max(beam.Height, beam.FlangeWidth);
            double gap = 40;

            var size = new LayoutSize();
            size.Width = beam.Length + reserve;
            size.Height = frontH + longH + sectionH + gap * 2 + reserve;
            return size;
        }

        private static ScaleChoice ChooseScale(double width, double height, SheetFormat sheet, DrawingRules rules)
        {
            if (rules.ForcedScaleDenominator.HasValue)
            {
                double forced = rules.ForcedScaleDenominator.Value;
                if (!GostScale.IsStandardDenominator(forced))
                    throw new InvalidOperationException("Forced scale is not in the GOST 2.302 series.");
                return GostScale.FromDenominator(forced);
            }

            return GostScale.SelectLargestFitting(width, height, sheet, rules.AllowedScaleDenominators);
        }

        private static void ApplyShortening(
            BeamAssembly beam,
            LayoutSize layout,
            SheetFormat sheet,
            DrawingPlan plan,
            DrawingRules rules)
        {
            bool fits = SheetFit.Fits(layout.Width, layout.Height, plan.Scale, sheet);
            if (fits)
            {
                plan.ShorteningApplied = false;
                plan.Shortening = new ViewShortening
                {
                    Applied = false,
                    OriginalLength = beam.Length,
                    RemainingLength = beam.Length,
                    Reason = "Вид помещается на лист при выбранном масштабе."
                };
                return;
            }

            if (!rules.ShortenOnlyWhenViewDoesNotFit)
            {
                plan.Warnings.Add("Усечение отключено правилами.");
                return;
            }

            var stations = CollectAllStations(beam, rules.StationToleranceMm);
            var shortening = SheetFit.ComputeShortening(
                beam.Length,
                layout.Height,
                plan.Scale,
                sheet,
                stations,
                rules.DimensionReserveMm);

            plan.Shortening = shortening;
            plan.ShorteningApplied = shortening.Applied;
            if (!shortening.Applied)
                plan.Warnings.Add(shortening.Reason ?? "Вид не помещается на лист.");
        }

        private static ViewPlan PlanFrontView(BeamAssembly beam, DrawingRules rules)
        {
            var view = new ViewPlan();
            view.Role = "Front";
            view.Title = "Главный вид";
            view.ModelBounds = beam.Front != null && beam.Front.Bounds.Valid
                ? beam.Front.Bounds
                : new Bounds2(0, 0, beam.Length, beam.Height);
            view.Shortening = null;

            double y = view.ModelBounds.Valid ? view.ModelBounds.Bottom : 0;
            double top = view.ModelBounds.Valid ? view.ModelBounds.Top : beam.Height;
            double left = view.ModelBounds.Valid ? view.ModelBounds.Left : 0;
            double right = left + beam.Length;

            var overall = Chain(Axis.X, new[] { left, right }, 28, "A", "Front", WebSide.Unknown, ReferenceKind.Face);
            view.Dimensions.Add(overall);

            var height = Chain(Axis.Y, new[] { y, top }, -18, "A", "Front", WebSide.Unknown, ReferenceKind.Face);
            view.Dimensions.Add(height);

            var assemblyStations = CollectAssemblyStations(beam, rules.StationToleranceMm, left, right);
            AddDedupedAssemblyDimensions(view, assemblyStations, left, right, y, rules);

            var chainStations = CollectAllStations(beam, rules.StationToleranceMm);
            EnsureEnds(chainStations, left, right, rules.StationToleranceMm);
            if (chainStations.Count >= 2)
            {
                view.Dimensions.Add(Chain(
                    Axis.X,
                    chainStations,
                    12,
                    "C",
                    "Front",
                    WebSide.Unknown,
                    ReferenceKind.Axis));
            }

            AddEndDetails(view, beam, left, right, y, top, rules);
            AddHoleMarks(view, beam, rules);
            AddFrontSectionCallouts(view, beam, rules);
            return view;
        }

        private static ViewPlan PlanLongitudinalView(BeamAssembly beam, DrawingRules rules)
        {
            var view = new ViewPlan();
            view.Role = "Longitudinal";
            view.Title = "1-1";
            var source = beam.Longitudinal ?? beam.Front;
            view.ModelBounds = source != null && source.Bounds.Valid
                ? source.Bounds
                : new Bounds2(0, 0, beam.Length, beam.Height);

            double left = view.ModelBounds.Valid ? view.ModelBounds.Left : 0;
            double right = left + beam.Length;
            double bottom = view.ModelBounds.Valid ? view.ModelBounds.Bottom : 0;
            double top = view.ModelBounds.Valid ? view.ModelBounds.Top : beam.Height;

            view.Dimensions.Add(Chain(Axis.X, new[] { left, right }, 28, "A", "Longitudinal", WebSide.Unknown, ReferenceKind.Face));
            view.Dimensions.Add(Chain(Axis.Y, new[] { bottom, top }, -18, "A", "Longitudinal", WebSide.Unknown, ReferenceKind.Face));

            var near = CollectSideStations(beam, WebSide.Near, rules.StationToleranceMm);
            var far = CollectSideStations(beam, WebSide.Far, rules.StationToleranceMm);
            EnsureEnds(near, left, right, rules.StationToleranceMm);
            EnsureEnds(far, left, right, rules.StationToleranceMm);

            if (near.Count >= 2)
            {
                view.Dimensions.Add(Chain(Axis.X, near, 12, "C", "Longitudinal", WebSide.Near, ReferenceKind.Axis));
            }

            if (far.Count >= 2)
            {
                view.Dimensions.Add(Chain(Axis.X, far, -12, "C", "Longitudinal", WebSide.Far, ReferenceKind.Axis));
            }

            var assembly = CollectAssemblyStations(beam, rules.StationToleranceMm, left, right);
            AddDedupedAssemblyDimensions(view, assembly, left, right, bottom, rules);
            AddHoleMarks(view, beam, rules);
            return view;
        }

        private static List<ViewPlan> PlanCrossSections(BeamAssembly beam, DrawingRules rules)
        {
            var unique = UniqueSectionRequests(beam, rules);
            var views = new List<ViewPlan>();
            int index = 2;
            foreach (var request in unique)
            {
                request.Label = index.ToString(CultureInfo.InvariantCulture) + "-" + index.ToString(CultureInfo.InvariantCulture);
                views.Add(PlanOneCrossSection(beam, request, rules));
                index++;
            }
            return views;
        }

        private static ViewPlan PlanOneCrossSection(BeamAssembly beam, SectionRequest request, DrawingRules rules)
        {
            var view = new ViewPlan();
            view.Role = "Section";
            view.Title = request.Label ?? "Сечение";
            double halfFlange = Math.Max(beam.FlangeWidth, 1) * 0.5;
            double height = Math.Max(beam.Height, 1);
            view.ModelBounds = new Bounds2(-halfFlange, 0, halfFlange, height);
            view.Sections.Add(request);

            double webAxis = 0;
            var horizontal = new List<double> { webAxis };
            var vertical = new List<double> { 0, height };

            foreach (var bolt in BoltsNear(beam, request.Position, rules.StationToleranceMm * 5))
            {
                if (bolt.Centers == null) continue;
                foreach (var c in bolt.Centers)
                {
                    horizontal.Add(c.X);
                    vertical.Add(Clamp(c.Y, 0, height));
                }

                if (rules.IncludeHoleMarks)
                {
                    view.HoleMarks.Add(MakeHoleMark(bolt));
                }
            }

            foreach (var part in PartsNear(beam, request.Position, rules.StationToleranceMm * 5))
            {
                if (part.IsMain || !part.Bounds.Valid) continue;
                horizontal.Add(part.Bounds.Left);
                horizontal.Add(part.Bounds.Right);
            }

            horizontal = UniqueSorted(horizontal, rules.StationToleranceMm);
            vertical = UniqueSorted(vertical, rules.StationToleranceMm);

            if (horizontal.Count >= 2)
            {
                view.Dimensions.Add(Chain(
                    Axis.X,
                    horizontal,
                    -12,
                    "C",
                    "Section",
                    request.Side,
                    ReferenceKind.Axis));
            }

            if (vertical.Count >= 2)
            {
                view.Dimensions.Add(Chain(
                    Axis.Y,
                    vertical,
                    12,
                    "C",
                    "Section",
                    request.Side,
                    ReferenceKind.Face));
            }

            view.Dimensions.Add(Chain(
                Axis.X,
                new[] { -halfFlange, halfFlange },
                22,
                "A",
                "Section",
                WebSide.Unknown,
                ReferenceKind.Face));

            return view;
        }

        private static void AddDedupedAssemblyDimensions(
            ViewPlan view,
            List<double> assemblyStations,
            double left,
            double right,
            double y,
            DrawingRules rules)
        {
            if (assemblyStations.Count < 2)
                return;

            for (int i = 0; i < assemblyStations.Count - 1; i++)
            {
                double a = assemblyStations[i];
                double b = assemblyStations[i + 1];
                if (IsSameSpan(a, b, left, right, rules.StationToleranceMm))
                    continue;

                view.Dimensions.Add(Chain(
                    Axis.X,
                    new[] { a, b },
                    20,
                    "B",
                    view.Role,
                    WebSide.Unknown,
                    ReferenceKind.Face));
            }
        }

        private static void AddEndDetails(
            ViewPlan view,
            BeamAssembly beam,
            double left,
            double right,
            double bottom,
            double top,
            DrawingRules rules)
        {
            foreach (var part in beam.Parts)
            {
                if (part == null || !part.IsPlate || !part.Bounds.Valid)
                    continue;

                bool atStart = Math.Abs(part.Bounds.Left - left) <= rules.StationToleranceMm + 1;
                bool atEnd = Math.Abs(part.Bounds.Right - right) <= rules.StationToleranceMm + 1;
                if (!atStart && !atEnd)
                    continue;

                if (IsSameSpan(part.Bounds.Left, part.Bounds.Right, left, right, rules.StationToleranceMm))
                    continue;

                view.Dimensions.Add(Chain(
                    Axis.X,
                    new[] { part.Bounds.Left, part.Bounds.Right },
                    20,
                    "B",
                    "Front",
                    part.Side,
                    ReferenceKind.Face));
            }

            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Centers == null || bolt.Centers.Count == 0)
                    continue;

                double minX = bolt.Centers.Min(c => c.X);
                double maxX = bolt.Centers.Max(c => c.X);
                bool nearEnd = minX - left <= Math.Max(beam.Length * 0.15, 80) || right - maxX <= Math.Max(beam.Length * 0.15, 80);
                if (!nearEnd)
                    continue;

                var ys = UniqueSorted(bolt.Centers.Select(c => c.Y), rules.StationToleranceMm);
                if (ys.Count >= 2)
                {
                    view.Dimensions.Add(Chain(Axis.Y, ys, atLeft(minX, left, right) ? -12 : 12, "C", "Front", bolt.Side, ReferenceKind.Axis));
                }
            }
        }

        private static bool atLeft(double x, double left, double right)
        {
            return Math.Abs(x - left) <= Math.Abs(x - right);
        }

        private static void AddHoleMarks(ViewPlan view, BeamAssembly beam, DrawingRules rules)
        {
            if (!rules.IncludeHoleMarks)
                return;

            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null) continue;
                var mark = MakeHoleMark(bolt);
                view.HoleMarks.Add(mark);
            }
        }

        private static HoleMark MakeHoleMark(BoltInfo bolt)
        {
            int count = bolt.Count > 0 ? bolt.Count : (bolt.Centers != null ? bolt.Centers.Count : 0);
            double diameter = bolt.Diameter;
            var mark = new HoleMark();
            mark.Count = count;
            mark.Diameter = diameter;
            mark.BoltId = bolt.Id;
            mark.Text = count.ToString(CultureInfo.InvariantCulture) + " отв. Ø" + FormatDiameter(diameter);
            if (bolt.Centers != null && bolt.Centers.Count > 0)
                mark.Location = bolt.Centers[0];
            return mark;
        }

        private static string FormatDiameter(double diameter)
        {
            if (Math.Abs(diameter - Math.Round(diameter)) < 1e-6)
                return ((int)Math.Round(diameter)).ToString(CultureInfo.InvariantCulture);
            return diameter.ToString("0.#", CultureInfo.InvariantCulture);
        }

        private static void AddFrontSectionCallouts(ViewPlan view, BeamAssembly beam, DrawingRules rules)
        {
            foreach (var request in UniqueSectionRequests(beam, rules))
                view.Sections.Add(request);
        }

        private static List<SectionRequest> UniqueSectionRequests(BeamAssembly beam, DrawingRules rules)
        {
            var candidates = new List<SectionRequest>();

            candidates.Add(MakeSection(beam.Length * 0.0 + FirstStation(beam), "Торец", 100, SignatureAt(beam, FirstStation(beam), rules), WebSide.Unknown));

            foreach (var part in beam.Parts)
            {
                if (part == null || part.IsMain || !part.Bounds.Valid)
                    continue;
                double x = part.Bounds.CenterX;
                string reason = part.IsRib ? "Ребро" : (part.IsPlate ? "Пластина" : "Узел");
                int score = part.IsRib ? 70 : 60;
                candidates.Add(MakeSection(x, reason, score, SignatureAt(beam, x, rules), part.Side));
            }

            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Centers == null || bolt.Centers.Count == 0)
                    continue;
                double x = bolt.Centers.Average(c => c.X);
                candidates.Add(MakeSection(x, "Отверстия", 80, SignatureAt(beam, x, rules), bolt.Side));
            }

            if (beam.Length > 0)
            {
                double mid = beam.Length * 0.5;
                candidates.Add(MakeSection(mid, "Профиль", 40, SignatureAt(beam, mid, rules), WebSide.Center));
            }

            var unique = new List<SectionRequest>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Position))
            {
                if (string.IsNullOrEmpty(candidate.Signature))
                    continue;
                if (!seen.Add(candidate.Signature))
                    continue;
                unique.Add(candidate);
            }

            unique.Sort((a, b) => a.Position.CompareTo(b.Position));
            return unique;
        }

        private static SectionRequest MakeSection(double position, string reason, int score, string signature, WebSide side)
        {
            return new SectionRequest
            {
                Position = position,
                Reason = reason,
                Score = score,
                Signature = signature,
                Side = side
            };
        }

        private static double FirstStation(BeamAssembly beam)
        {
            if (beam.Front != null && beam.Front.Bounds.Valid)
                return beam.Front.Bounds.Left;
            return 0;
        }

        private static string SignatureAt(BeamAssembly beam, double x, DrawingRules rules)
        {
            var tokens = new List<string>();
            double tol = Math.Max(rules.StationToleranceMm * 8, 15);

            foreach (var part in PartsNear(beam, x, tol).OrderBy(p => p.Position ?? string.Empty).ThenBy(p => p.Id))
            {
                tokens.Add((part.Position ?? part.Id.ToString(CultureInfo.InvariantCulture))
                    + ":" + (part.Role ?? string.Empty)
                    + ":" + part.Side
                    + ":" + (part.IsRib ? "R" : "P")
                    + ":" + (part.IsMain ? "M" : "S"));
            }

            foreach (var bolt in BoltsNear(beam, x, tol).OrderBy(b => b.Id))
            {
                int count = bolt.Count > 0 ? bolt.Count : (bolt.Centers != null ? bolt.Centers.Count : 0);
                tokens.Add("H:" + count + "x" + FormatDiameter(bolt.Diameter) + ":" + bolt.Side);
            }

            if (tokens.Count == 0)
                tokens.Add("PROFILE");

            return string.Join("|", tokens);
        }

        private static IEnumerable<PartInfo> PartsNear(BeamAssembly beam, double x, double tol)
        {
            foreach (var part in beam.Parts)
            {
                if (part == null || !part.Bounds.Valid) continue;
                if (x >= part.Bounds.Left - tol && x <= part.Bounds.Right + tol)
                    yield return part;
            }
        }

        private static IEnumerable<BoltInfo> BoltsNear(BeamAssembly beam, double x, double tol)
        {
            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Centers == null || bolt.Centers.Count == 0)
                    continue;
                double cx = bolt.Centers.Average(c => c.X);
                if (Math.Abs(cx - x) <= tol)
                    yield return bolt;
            }
        }

        private static List<double> CollectAllStations(BeamAssembly beam, double tol)
        {
            var stations = new List<double>();
            foreach (var part in beam.Parts)
            {
                if (part == null || !part.Bounds.Valid) continue;
                if (part.IsMain) continue;
                stations.Add(part.Bounds.CenterX);
                stations.Add(part.Bounds.Left);
                stations.Add(part.Bounds.Right);
            }

            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Centers == null) continue;
                foreach (var c in bolt.Centers)
                    stations.Add(c.X);
            }

            return UniqueSorted(stations, tol);
        }

        private static List<double> CollectAssemblyStations(BeamAssembly beam, double tol, double left, double right)
        {
            var stations = new List<double> { left, right };
            foreach (var part in beam.Parts)
            {
                if (part == null || !part.Bounds.Valid) continue;
                if (part.IsMain) continue;
                if (part.IsPlate || part.IsRib)
                {
                    stations.Add(part.Bounds.Left);
                    stations.Add(part.Bounds.Right);
                }
            }
            return UniqueSorted(stations, tol);
        }

        private static List<double> CollectSideStations(BeamAssembly beam, WebSide side, double tol)
        {
            var stations = new List<double>();
            foreach (var part in beam.Parts)
            {
                if (part == null || part.IsMain || !part.Bounds.Valid) continue;
                if (part.Side == side || part.Side == WebSide.Both)
                    stations.Add(part.Bounds.CenterX);
            }

            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Centers == null) continue;
                if (bolt.Side == side || bolt.Side == WebSide.Both)
                {
                    foreach (var c in bolt.Centers)
                        stations.Add(c.X);
                }
            }

            return UniqueSorted(stations, tol);
        }

        private static void EnsureEnds(List<double> stations, double left, double right, double tol)
        {
            if (!ContainsNear(stations, left, tol))
                stations.Insert(0, left);
            if (!ContainsNear(stations, right, tol))
                stations.Add(right);
            stations.Sort();
        }

        private static bool ContainsNear(List<double> stations, double value, double tol)
        {
            for (int i = 0; i < stations.Count; i++)
            {
                if (Math.Abs(stations[i] - value) <= tol)
                    return true;
            }
            return false;
        }

        private static List<double> UniqueSorted(IEnumerable<double> values, double tol)
        {
            var sorted = values.OrderBy(v => v).ToList();
            var unique = new List<double>();
            foreach (var v in sorted)
            {
                if (unique.Count == 0 || Math.Abs(unique[unique.Count - 1] - v) > tol)
                    unique.Add(v);
            }
            return unique;
        }

        private static bool IsSameSpan(double a1, double a2, double b1, double b2, double tol)
        {
            return Math.Abs(a1 - b1) <= tol && Math.Abs(a2 - b2) <= tol;
        }

        private static DimensionRow Chain(
            Axis axis,
            IEnumerable<double> stations,
            double offset,
            string tier,
            string viewRole,
            WebSide side,
            ReferenceKind reference)
        {
            var row = new DimensionRow();
            row.Axis = axis;
            row.Offset = offset;
            row.Kind = tier;
            row.Tier = tier;
            row.ViewRole = viewRole;
            row.Side = side;
            row.Reference = reference;
            foreach (var s in stations)
            {
                if (axis == Axis.X)
                    row.Points.Add(new XY(s, 0));
                else
                    row.Points.Add(new XY(0, s));
            }
            return row;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static void Flatten(DrawingPlan plan)
        {
            foreach (var view in plan.Views)
            {
                if (view.Dimensions != null)
                    plan.Dimensions.AddRange(view.Dimensions);
                if (view.HoleMarks != null)
                    plan.HoleMarks.AddRange(view.HoleMarks);
            }

            var seenSections = new HashSet<string>(StringComparer.Ordinal);
            foreach (var view in plan.Views)
            {
                if (view.Role != "Section" || view.Sections == null)
                    continue;
                foreach (var section in view.Sections)
                {
                    string key = section.Signature ?? section.Position.ToString(CultureInfo.InvariantCulture);
                    if (seenSections.Add(key))
                        plan.Sections.Add(section);
                }
            }
        }
    }
}
