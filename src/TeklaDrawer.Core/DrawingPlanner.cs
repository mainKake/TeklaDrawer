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
            if (string.IsNullOrWhiteSpace(rules.SheetFormat) && !string.IsNullOrWhiteSpace(beam.SheetFormat))
                rules.SheetFormat = beam.SheetFormat;
            plan.SheetFormat = string.IsNullOrWhiteSpace(rules.SheetFormat)
                ? (string.IsNullOrWhiteSpace(beam.SheetFormat) ? "A3" : beam.SheetFormat)
                : rules.SheetFormat;

            NormalizeBeam(beam);
            CollectMainPartPositions(beam, plan);

            var layout = MeasureLayout(beam, rules);
            SelectLayout(beam, layout, plan, rules);

            var front = PlanFrontView(beam, rules);
            var longitudinal = PlanLongitudinalView(beam, rules);
            var sections = PlanCrossSections(beam, rules);

            front.Shortening = ShorteningForView(front, plan, rules);
            longitudinal.Shortening = ShorteningForView(longitudinal, plan, rules);
            plan.Views.Add(front);
            plan.Views.Add(longitudinal);
            foreach (var section in sections)
            {
                section.Shortening = ShorteningForView(section, plan, rules);
                plan.Views.Add(section);
            }

            Flatten(plan);
            ApplyUniformScale(plan);
            SanitizeDimensions(plan);
            PlaceHoleMarks(plan);
            SheetLayout.Apply(plan, rules);
            if (!plan.ViewsInsideFreeArea)
                FitOnLargerSheet(beam, plan, rules);

            if (!rules.IncludeHoleMarks)
                plan.HoleMarks.Clear();

            if (plan.Scale == null)
                plan.Warnings.Add("Не удалось выбрать масштаб ГОСТ 2.302.");

            if (!plan.ViewsInsideFreeArea)
                plan.Warnings.Add("Компоновка видов не поместилась в свободную область листа.");

            return plan;
        }

        private static void FitOnLargerSheet(BeamAssembly beam, DrawingPlan plan, DrawingRules rules)
        {
            var formats = SheetFormat.FormatsFrom(plan.SheetFormat);
            var layout = MeasureLayout(beam, rules);
            for (int i = 1; i < formats.Count; i++)
            {
                var nextRules = rules.Clone();
                nextRules.SheetFormat = formats[i];
                plan.SheetFormat = formats[i];
                plan.Warnings.RemoveAll(w =>
                    (w ?? string.Empty).IndexOf("Формат листа", StringComparison.OrdinalIgnoreCase) >= 0
                    || (w ?? string.Empty).IndexOf("не поместилась", StringComparison.OrdinalIgnoreCase) >= 0
                    || (w ?? string.Empty).IndexOf("Масштаб уменьшен", StringComparison.OrdinalIgnoreCase) >= 0);
                SelectLayout(beam, layout, plan, nextRules);
                foreach (var view in plan.Views)
                {
                    if (view != null)
                        view.Shortening = ShorteningForView(view, plan, nextRules);
                }
                SheetLayout.Apply(plan, nextRules);
                if (plan.ViewsInsideFreeArea)
                    return;
            }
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

            if (beam.Front != null && beam.Front.Bounds.Valid)
                beam.Length = Math.Max(beam.Length, beam.Front.Bounds.Width);

            if (beam.Length <= 0)
            {
                if (beam.Front != null && beam.Front.Bounds.Valid)
                    beam.Length = beam.Front.Bounds.Width;
                else
                    beam.Length = InferLength(beam);
            }

            if (beam.MainPartLength <= 0)
                beam.MainPartLength = InferMainPartLength(beam);

            EnsureMainParts(beam);

            double mainHeight = MainPartHeight(beam);
            if (mainHeight > 0)
                beam.Height = mainHeight;
            else if (beam.Height <= 0)
            {
                if (beam.Front != null && beam.Front.Bounds.Valid)
                    beam.Height = beam.Front.Bounds.Height;
                else
                    beam.Height = InferHeight(beam);
            }

            double assemblyLength = AssemblySolidLength(beam);
            if (assemblyLength > 0)
                beam.Length = DimensionGeometry.RoundMm(assemblyLength);

            if (beam.FlangeWidth <= 0)
            {
                if (HasDistinctLongitudinal(beam) && beam.Longitudinal.Bounds.Valid)
                    beam.FlangeWidth = beam.Longitudinal.Bounds.Height;
                else
                    beam.FlangeWidth = InferFlangeWidth(beam);
            }

            CopyLongitudinalSides(beam);
            InferMissingSides(beam);
        }

        private static double InferFlangeWidth(BeamAssembly beam)
        {
            string profile = beam.Profile;
            if (string.IsNullOrEmpty(profile) && beam.MainParts != null)
            {
                foreach (var part in beam.MainParts)
                {
                    if (part != null && !string.IsNullOrEmpty(part.Profile))
                    {
                        profile = part.Profile;
                        break;
                    }
                }
            }

            double parsed = ProfileWidth(profile);
            if (parsed > 0)
                return parsed;
            if (beam.Height > 0)
                return beam.Height;
            return 0;
        }

        private static double ProfileWidth(string profile)
        {
            if (string.IsNullOrEmpty(profile))
                return 0;
            if (profile.StartsWith("L", StringComparison.OrdinalIgnoreCase))
            {
                int i = 1;
                while (i < profile.Length && (char.IsDigit(profile[i]) || profile[i] == '.'))
                    i++;
                double width;
                if (i > 1 && double.TryParse(profile.Substring(1, i - 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out width))
                    return width;
            }
            return 0;
        }

        private static void CopyLongitudinalSides(BeamAssembly beam)
        {
            if (!HasDistinctLongitudinal(beam) || beam.Longitudinal.Parts == null)
                return;

            var byId = new Dictionary<int, PartInfo>();
            foreach (var part in beam.Longitudinal.Parts)
            {
                if (part != null)
                    byId[part.Id] = part;
            }

            foreach (var part in beam.Parts)
            {
                PartInfo source;
                if (part == null || !byId.TryGetValue(part.Id, out source) || source == null)
                    continue;
                if (source.Bounds.Valid)
                {
                    part.MinZ = source.Bounds.Bottom;
                    part.MaxZ = source.Bounds.Top;
                    part.HasZBounds = true;
                }
                if (source.Side != WebSide.Unknown)
                    part.Side = source.Side;
                if (source.HasHeel)
                {
                    part.HeelX = source.HeelX;
                    part.HasHeel = true;
                }
            }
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

            double axisZ = LongitudinalWebAxis(beam);

            foreach (var part in beam.Parts)
            {
                if (part == null || part.Side != WebSide.Unknown)
                    continue;
                if (part.IsMain)
                {
                    part.Side = WebSide.Center;
                    continue;
                }

                if (part.HasZBounds)
                {
                    double cz = (part.MinZ + part.MaxZ) * 0.5;
                    if (Math.Abs(cz - axisZ) <= 1.0)
                        part.Side = WebSide.Both;
                    else
                        part.Side = cz >= axisZ ? WebSide.Near : WebSide.Far;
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

        private static double InferMainPartLength(BeamAssembly beam)
        {
            double max = 0;
            foreach (var part in beam.MainParts)
            {
                if (part != null && part.Bounds.Valid)
                    max = Math.Max(max, part.Bounds.Width);
            }
            return max > 0 ? max : beam.Length;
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
            double longH = Math.Max(beam.FlangeWidth, 1);
            double sectionH = Math.Max(beam.Height, beam.FlangeWidth);
            double gap = 40;

            var size = new LayoutSize();
            size.Width = beam.Length + reserve;
            size.Height = frontH + longH + sectionH + gap * 2 + reserve;
            return size;
        }

        private static void SelectLayout(
            BeamAssembly beam,
            LayoutSize layout,
            DrawingPlan plan,
            DrawingRules rules)
        {
            double targetDenominator = ResolveTargetScaleDenominator(rules);
            var scaleCandidates = ScaleCandidates(targetDenominator, rules);
            var sheetCandidates = SheetFormat.FormatsFrom(plan.SheetFormat);
            var stations = CollectAllStations(beam, rules.StationToleranceMm);

            ScaleChoice lastScale = GostScale.FromDenominator(scaleCandidates[scaleCandidates.Count - 1]);
            SheetFormat lastSheet = SheetFormat.Parse(sheetCandidates[sheetCandidates.Count - 1], rules.Landscape);

            for (int s = 0; s < scaleCandidates.Count; s++)
            {
                var scale = GostScale.FromDenominator(scaleCandidates[s]);
                for (int f = 0; f < sheetCandidates.Count; f++)
                {
                    var sheet = SheetFormat.Parse(sheetCandidates[f], rules.Landscape);
                    lastScale = scale;
                    lastSheet = sheet;

                    if (SheetFit.Fits(layout.Width, layout.Height, scale, sheet))
                    {
                        ApplyLayoutChoice(plan, scale, sheet, CreateShorteningState(
                            false,
                            beam.Length,
                            beam.Length,
                            "Вид помещается на лист при выбранном масштабе."));
                        if (s > 0)
                            plan.Warnings.Add("Масштаб уменьшен только после усечения и увеличения формата листа.");
                        else if (f > 0)
                            plan.Warnings.Add("Формат листа увеличен, чтобы сохранить масштаб " + scale.Label + ".");
                        return;
                    }

                    if (!rules.ShortenOnlyWhenViewDoesNotFit)
                        continue;

                    var shortening = SheetFit.ComputeShortening(
                        beam.Length,
                        layout.Height,
                        scale,
                        sheet,
                        stations,
                        rules.DimensionReserveMm);
                    ApplyTeklaShorteningFlags(shortening);
                    if (!shortening.Applied)
                        continue;

                    double shortenedWidth = shortening.RemainingLength + rules.DimensionReserveMm;
                    if (!SheetFit.Fits(shortenedWidth, layout.Height, scale, sheet))
                        continue;

                    ApplyLayoutChoice(plan, scale, sheet, shortening);
                    if (s > 0)
                        plan.Warnings.Add("Масштаб уменьшен только после усечения и увеличения формата листа.");
                    else if (f > 0)
                        plan.Warnings.Add("Формат листа увеличен, чтобы сохранить масштаб " + scale.Label + ".");
                    return;
                }
            }

            plan.Scale = lastScale;
            plan.SheetFormat = lastSheet.Name;
            plan.ShorteningApplied = false;
            plan.Shortening = CreateShorteningState(
                false,
                beam.Length,
                beam.Length,
                "Компоновка не помещается даже на наибольший формат с усечением.");
            plan.Warnings.Add(plan.Shortening.Reason);
        }

        private static void ApplyLayoutChoice(DrawingPlan plan, ScaleChoice scale, SheetFormat sheet, ViewShortening shortening)
        {
            plan.Scale = scale;
            plan.SheetFormat = sheet.Name;
            plan.Shortening = shortening;
            plan.ShorteningApplied = shortening != null && shortening.Applied;
        }

        private static double ResolveTargetScaleDenominator(DrawingRules rules)
        {
            if (rules.ForcedScaleDenominator.HasValue)
            {
                double forced = rules.ForcedScaleDenominator.Value;
                if (!GostScale.IsStandardDenominator(forced))
                    throw new InvalidOperationException("Forced scale is not in the GOST 2.302 series.");
                return forced;
            }

            if (rules.PreferredScaleDenominator > 0 && GostScale.IsStandardDenominator(rules.PreferredScaleDenominator))
                return rules.PreferredScaleDenominator;

            return 10;
        }

        private static List<double> ScaleCandidates(double targetDenominator, DrawingRules rules)
        {
            var series = new List<double>();
            series.Add(targetDenominator);

            if (rules.AllowedScaleDenominators != null)
            {
                var smaller = new List<double>();
                foreach (var denominator in rules.AllowedScaleDenominators)
                {
                    if (!GostScale.IsStandardDenominator(denominator))
                        continue;
                    if (denominator > targetDenominator + 1e-9)
                        smaller.Add(denominator);
                }
                smaller.Sort();
                foreach (var denominator in smaller)
                {
                    if (!series.Contains(denominator))
                        series.Add(denominator);
                }
            }

            return series;
        }

        private static ViewShortening ShorteningForView(ViewPlan view, DrawingPlan plan, DrawingRules rules)
        {
            if (view == null)
                return CreateShorteningState(false, 0, 0, "Вид помещается на лист при выбранном масштабе.");

            if (string.Equals(view.Role, "Section", StringComparison.OrdinalIgnoreCase))
            {
                double length = view.ModelBounds.Valid ? Math.Max(view.ModelBounds.Width, view.ModelBounds.Height) : 0;
                return CreateShorteningState(false, length, length, "Поперечное сечение помещается на лист.");
            }

            if (plan.Shortening != null && plan.Shortening.Applied && plan.Scale != null)
            {
                var sheet = SheetFormat.Parse(plan.SheetFormat, rules.Landscape);
                double width = (view.ModelBounds.Valid ? view.ModelBounds.Width : 0) + rules.DimensionReserveMm;
                double height = (view.ModelBounds.Valid ? view.ModelBounds.Height : 0) + rules.DimensionReserveMm;
                if (SheetFit.Fits(width, height, plan.Scale, sheet))
                {
                    double length = view.ModelBounds.Valid ? view.ModelBounds.Width : 0;
                    return CreateShorteningState(false, length, length, "Вид помещается на лист при выбранном масштабе.");
                }
            }

            return plan.Shortening ?? CreateShorteningState(false, 0, 0, "Вид помещается на лист при выбранном масштабе.");
        }

        private static ViewShortening CreateShorteningState(bool applied, double original, double remaining, string reason)
        {
            var shortening = new ViewShortening
            {
                Applied = applied,
                OriginalLength = original,
                RemainingLength = remaining,
                Reason = reason
            };
            ApplyTeklaShorteningFlags(shortening);
            return shortening;
        }

        private static void ApplyTeklaShorteningFlags(ViewShortening shortening)
        {
            if (shortening == null)
                return;

            shortening.CutParts = shortening.Applied;
            shortening.SkewParts = false;
            shortening.Offset = 1.0;
            shortening.CutPartType = shortening.Applied ? "BothDirections" : "None";
            shortening.MinimumLength = shortening.Applied ? 200 : 0;
        }

        private static ViewPlan PlanFrontView(BeamAssembly beam, DrawingRules rules)
        {
            var view = new ViewPlan();
            view.Role = "Front";
            view.Title = "Главный вид";
            var assemblyBounds = AssemblySolidBounds(beam);
            var mainBounds = MainPartBounds(beam);
            view.ModelBounds = assemblyBounds.Valid
                ? new Bounds2(
                    assemblyBounds.Left,
                    mainBounds.Valid ? mainBounds.Bottom : assemblyBounds.Bottom,
                    assemblyBounds.Right,
                    mainBounds.Valid ? mainBounds.Top : assemblyBounds.Top)
                : (beam.Front != null && beam.Front.Bounds.Valid
                    ? beam.Front.Bounds
                    : new Bounds2(0, 0, beam.Length, beam.Height));
            view.Shortening = null;

            double featureTol = FeatureTolerance(rules);
            double y = mainBounds.Valid ? mainBounds.Bottom : (view.ModelBounds.Valid ? view.ModelBounds.Bottom : 0);
            double top = mainBounds.Valid ? mainBounds.Top : (view.ModelBounds.Valid ? view.ModelBounds.Top : beam.Height);
            double left = view.ModelBounds.Valid ? view.ModelBounds.Left : 0;
            double right = view.ModelBounds.Valid ? view.ModelBounds.Right : left + beam.Length;

            view.Dimensions.Add(Chain(Axis.X, new[] { left, right }, 32, "A", "Front", WebSide.Unknown, ReferenceKind.Face, y));
            view.Dimensions.Add(Chain(Axis.Y, new[] { y, top }, -18, "A", "Front", WebSide.Unknown, ReferenceKind.Face, left));

            var webHoleStations = CollectWebHoleStations(beam, featureTol);
            if (webHoleStations.Count > 0)
            {
                var tierB = new List<double> { left, right };
                if (mainBounds.Valid)
                {
                    if (mainBounds.Left > left + 0.5 && mainBounds.Left < right - 0.5)
                        tierB.Add(mainBounds.Left);
                    if (mainBounds.Right > left + 0.5 && mainBounds.Right < right - 0.5)
                        tierB.Add(mainBounds.Right);
                }
                tierB.AddRange(webHoleStations);
                tierB = DimensionGeometry.RoundStations(tierB);
                if (tierB.Count >= 2)
                {
                    view.Dimensions.Add(Chain(
                        Axis.X,
                        tierB,
                        22,
                        "B",
                        "Front",
                        WebSide.Unknown,
                        ReferenceKind.Axis,
                        top));
                }
            }

            AddMainViewVerticalHoleChain(view, beam, left, right, y, top, featureTol);
            AddHoleMarks(view, beam, rules);
            AddFrontSectionCallouts(view, beam, rules);
            return view;
        }

        private static ViewPlan PlanLongitudinalView(BeamAssembly beam, DrawingRules rules)
        {
            var view = new ViewPlan();
            view.Role = "Longitudinal";
            view.Title = "1-1";
            var assemblyBounds = AssemblySolidBounds(beam);
            var mainBounds = MainPartBounds(beam);
            double left = assemblyBounds.Valid ? assemblyBounds.Left : 0;
            double right = assemblyBounds.Valid ? assemblyBounds.Right : left + beam.Length;
            double flange = Math.Max(beam.FlangeWidth, 1);
            bool channel = IsChannel(beam) || IsAngleProfile(beam.Profile);
            double bottom = channel ? 0 : -flange * 0.5;
            double top = channel ? flange : flange * 0.5;
            view.ModelBounds = new Bounds2(left, bottom, right, top);

            var overall = new List<double> { left, right };
            if (mainBounds.Valid)
            {
                if (mainBounds.Left > left + 0.5 && mainBounds.Left < right - 0.5)
                    overall.Add(mainBounds.Left);
                if (mainBounds.Right > left + 0.5 && mainBounds.Right < right - 0.5)
                    overall.Add(mainBounds.Right);
            }
            view.Dimensions.Add(Chain(Axis.X, overall, 32, "A", "Longitudinal", WebSide.Unknown, ReferenceKind.Face, bottom));
            view.Dimensions.Add(Chain(Axis.Y, new[] { bottom, top }, -18, "A", "Longitudinal", WebSide.Unknown, ReferenceKind.Face, left));

            var near = CollectLongitudinalSideStations(beam, WebSide.Near, left, right, mainBounds);
            var far = CollectLongitudinalSideStations(beam, WebSide.Far, left, right, mainBounds);

            if (near.Count >= 2)
                view.Dimensions.Add(Chain(Axis.X, near, 12, "C", "Longitudinal", WebSide.Near, ReferenceKind.Face, top));
            if (far.Count >= 2)
                view.Dimensions.Add(Chain(Axis.X, far, -12, "C", "Longitudinal", WebSide.Far, ReferenceKind.Face, bottom));

            AddHoleMarks(view, beam, rules);
            return view;
        }

        private static List<double> CollectLongitudinalSideStations(
            BeamAssembly beam,
            WebSide side,
            double left,
            double right,
            Bounds2 mainBounds)
        {
            var stations = new List<double> { left, right };
            if (mainBounds.Valid)
            {
                if (mainBounds.Left > left + 0.5 && mainBounds.Left < right - 0.5)
                    stations.Add(mainBounds.Left);
                if (mainBounds.Right > left + 0.5 && mainBounds.Right < right - 0.5)
                    stations.Add(mainBounds.Right);
            }

            foreach (var part in beam.Parts)
            {
                if (part == null || part.IsMain || !part.Bounds.Valid)
                    continue;
                if (part.Side != side && part.Side != WebSide.Both)
                    continue;
                if (part.Bounds.Left <= left + 0.5 && part.Bounds.Right >= right - 0.5)
                    continue;
                if (IsAnglePart(part))
                    stations.Add(AngleHeelX(beam, part));
                else if (part.Bounds.Left <= left + 0.5 && part.Bounds.Right < right - 0.5)
                    stations.Add(part.Bounds.Right);
                else if (part.Bounds.Right >= right - 0.5 && part.Bounds.Left > left + 0.5)
                    stations.Add(part.Bounds.Left);
                else
                    stations.Add(part.Bounds.Left);
            }

            return DimensionGeometry.RoundStations(stations);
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
            bool heelProfile = IsChannel(beam) || IsAngleProfile(beam.Profile);
            double zMin = heelProfile ? 0 : -halfFlange;
            double zMax = heelProfile ? Math.Max(beam.FlangeWidth, 1) : halfFlange;
            view.Sections.Add(request);

            double zReference = 0;
            var horizontal = new List<double>();
            var vertical = new List<double> { 0, height };
            double nearTol = AssociationTolerance(rules);
            bool anyHole = false;

            foreach (var bolt in BoltsNear(beam, request.Position, nearTol))
            {
                anyHole = true;
                foreach (var station in SectionHoleZStations(beam, bolt, heelProfile))
                {
                    horizontal.Add(station);
                    if (station < zMin) zMin = station;
                    if (station > zMax) zMax = station;
                }
                foreach (var station in SectionVerticalStations(beam, bolt, height))
                    vertical.Add(station);

                if (rules.IncludeHoleMarks)
                    view.HoleMarks.Add(MakeHoleMark(bolt));
            }

            view.ModelBounds = new Bounds2(zMin, 0, zMax, height);
            vertical = DimensionGeometry.RoundStations(vertical);
            view.Dimensions.Add(Chain(
                Axis.Y,
                new[] { 0, height },
                -18,
                "A",
                "Section",
                WebSide.Unknown,
                ReferenceKind.Face,
                view.ModelBounds.Left));

            if (anyHole && vertical.Count >= 2)
            {
                view.Dimensions.Add(Chain(
                    Axis.Y,
                    vertical,
                    12,
                    "C",
                    "Section",
                    request.Side,
                    ReferenceKind.Axis,
                    view.ModelBounds.Right));
            }

            if (heelProfile)
            {
                view.Dimensions.Add(Chain(
                    Axis.X,
                    new[] { 0, Math.Max(beam.FlangeWidth, 1) },
                    22,
                    "A",
                    "Section",
                    WebSide.Unknown,
                    ReferenceKind.Face,
                    height));
            }
            else
            {
                view.Dimensions.Add(Chain(
                    Axis.X,
                    new[] { -halfFlange, halfFlange },
                    22,
                    "A",
                    "Section",
                    WebSide.Unknown,
                    ReferenceKind.Face,
                    height));
            }

            var zTies = new List<double> { zReference };
            foreach (var station in horizontal)
            {
                if (Math.Abs(station - zReference) > 0.5)
                    zTies.Add(station);
            }
            zTies = DimensionGeometry.RoundStations(zTies);
            if (zTies.Count >= 2)
            {
                view.Dimensions.Add(Chain(
                    Axis.X,
                    zTies,
                    -12,
                    "C",
                    "Section",
                    request.Side,
                    ReferenceKind.Axis,
                    0));
            }

            return view;
        }

        private static IEnumerable<double> SectionHoleZStations(BeamAssembly beam, BoltInfo bolt, bool heelProfile)
        {
            if (HasDistinctLongitudinal(beam))
            {
                var match = FindBolt(beam.Longitudinal, bolt.Id);
                if (match != null && match.Centers != null && match.Centers.Count > 0)
                {
                    double axis = LongitudinalWebAxis(beam);
                    foreach (var c in match.Centers)
                    {
                        if (Math.Abs(c.Y - axis) <= 10.0)
                            continue;
                        yield return c.Y - axis;
                    }
                    yield break;
                }
            }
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

                double face = view.ModelBounds.Valid ? view.ModelBounds.Top : y;
                view.Dimensions.Add(Chain(
                    Axis.X,
                    new[] { a, b },
                    22,
                    "B",
                    view.Role,
                    WebSide.Unknown,
                    ReferenceKind.Face,
                    face));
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
                    22,
                    "B",
                    "Front",
                    part.Side,
                    ReferenceKind.Face,
                    top));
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
                    double faceX = atLeft(minX, left, right) ? left : right;
                    view.Dimensions.Add(Chain(Axis.Y, ys, atLeft(minX, left, right) ? -12 : 12, "C", "Front", bolt.Side, ReferenceKind.Axis, faceX));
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

            var mainBounds = MainPartBounds(beam);
            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null) continue;
                if (string.Equals(view.Role, "Front", StringComparison.OrdinalIgnoreCase) && !IsFrontWebHole(bolt, mainBounds))
                    continue;
                if (string.Equals(view.Role, "Longitudinal", StringComparison.OrdinalIgnoreCase) && !IsLongitudinalFlangeHole(beam, bolt))
                    continue;
                var mark = MakeHoleMark(bolt);
                view.HoleMarks.Add(mark);
            }
        }

        private static HoleMark MakeHoleMark(BoltInfo bolt)
        {
            int count = bolt.Count > 0 ? bolt.Count : (bolt.Centers != null ? bolt.Centers.Count : 0);
            double diameter = HoleDiameterOf(bolt);
            var mark = new HoleMark();
            mark.Count = count;
            mark.Diameter = diameter;
            mark.BoltId = bolt.Id;
            mark.Text = DrawingFonts.FormatHoleMark(count, diameter);
            if (bolt.Centers != null && bolt.Centers.Count > 0)
            {
                mark.Location = bolt.Centers[0];
                mark.LeaderStart = mark.Location;
                mark.Insertion = mark.Location;
            }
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
            var assemblyBounds = AssemblySolidBounds(beam);
            var mainBounds = MainPartBounds(beam);
            bool protrudingEnds = assemblyBounds.Valid && mainBounds.Valid
                && (mainBounds.Left > assemblyBounds.Left + 0.5 || mainBounds.Right < assemblyBounds.Right - 0.5);
            bool endConnectionHoles = HasEndConnectionWebHoles(beam, assemblyBounds, mainBounds);
            if (!(protrudingEnds && endConnectionHoles))
                candidates.Add(MakeSection(FirstStation(beam), "Торец", 100, SignatureAt(beam, FirstStation(beam), rules), WebSide.Unknown));

            foreach (var part in beam.Parts)
            {
                if (part == null || part.IsMain || !part.Bounds.Valid)
                    continue;
                double x = SectionStationForPart(beam, part, rules);
                string reason = part.IsRib ? "Ребро" : (part.IsPlate ? "Пластина" : "Узел");
                int score = part.IsRib ? 70 : 60;
                candidates.Add(MakeSection(x, reason, score, SignatureAt(beam, x, rules), part.Side));
            }

            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Centers == null || bolt.Centers.Count == 0)
                    continue;
                double holeX = bolt.Centers.Average(c => c.X);
                double x = SectionStationForHole(beam, bolt, holeX, rules);
                if (double.IsNaN(x))
                    continue;
                candidates.Add(MakeSection(x, "Отверстия", 80, SignatureAt(beam, x, rules), bolt.Side));
            }

            bool hasDetailSection = candidates.Exists(c => c != null && c.Score >= 60);
            if (beam.Length > 0 && !hasDetailSection)
            {
                double mid = (beam.Front != null && beam.Front.Bounds.Valid)
                    ? beam.Front.Bounds.CenterX
                    : beam.Length * 0.5;
                candidates.Add(MakeSection(mid, "Профиль", 40, SignatureAt(beam, mid, rules), WebSide.Center));
            }

            var unique = new List<SectionRequest>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            double positionTol = Math.Max(rules.StationToleranceMm * 8, 20);
            foreach (var candidate in candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Position))
            {
                if (string.IsNullOrEmpty(candidate.Signature))
                    continue;
                if (!seen.Add(SectionDedupKey(candidate.Signature)))
                    continue;
                if (HasNearbySection(unique, candidate.Position, positionTol))
                    continue;
                if (candidate.Score < 80 && (CoveredByHoleSection(beam, unique, candidate.Position, rules) || RepeatedPartAlreadySectioned(beam, unique, candidate)))
                    continue;
                unique.Add(candidate);
            }

            unique.Sort((a, b) => a.Position.CompareTo(b.Position));
            if (assemblyBounds.Valid)
            {
                unique.RemoveAll(s => s == null || s.Position < assemblyBounds.Left - 1.0 || s.Position > assemblyBounds.Right + 1.0);
            }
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
            var assemblyBounds = AssemblySolidBounds(beam);
            if (assemblyBounds.Valid)
                return assemblyBounds.Left;
            if (beam.Front != null && beam.Front.Bounds.Valid)
                return beam.Front.Bounds.Left;
            return 0;
        }

        private static string SignatureAt(BeamAssembly beam, double x, DrawingRules rules)
        {
            var tokens = new List<string>();
            double tol = AssociationTolerance(rules);

            foreach (var part in PartsNear(beam, x, tol).OrderBy(p => p.Position ?? string.Empty).ThenBy(p => p.Role ?? string.Empty).ThenBy(p => p.Side))
            {
                tokens.Add((part.Position ?? string.Empty)
                    + ":" + (part.Profile ?? string.Empty)
                    + ":" + (part.Role ?? string.Empty)
                    + ":" + part.Side
                    + ":" + (part.IsRib ? "R" : "P")
                    + ":" + (part.IsMain ? "M" : "S")
                    + ":" + DimensionGeometry.RoundMm(part.Bounds.Height).ToString(CultureInfo.InvariantCulture)
                    + ":" + DimensionGeometry.RoundMm(part.Bounds.Width).ToString(CultureInfo.InvariantCulture));
            }

            foreach (var bolt in BoltsNear(beam, x, tol).OrderBy(b => HoleDiameterOf(b)).ThenBy(b => b.Count).ThenBy(b => b.Side))
            {
                int count = bolt.Count > 0 ? bolt.Count : (bolt.Centers != null ? bolt.Centers.Count : 0);
                tokens.Add("H:" + count + "x" + FormatDiameter(HoleDiameterOf(bolt)) + ":" + bolt.Side + ":" + (bolt.HoleType ?? string.Empty));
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
                else if (Math.Abs(part.Bounds.CenterX - x) <= tol)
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
                if (part == null) continue;
                if (part.IsMain) continue;
                if (part.Points != null && part.Points.Count > 0)
                {
                    foreach (var station in DimensionGeometry.ProjectedStations(part.Points, Axis.X, tol))
                        stations.Add(station);
                }
                else if (part.Bounds.Valid)
                {
                    stations.Add(part.Bounds.CenterX);
                    stations.Add(part.Bounds.Left);
                    stations.Add(part.Bounds.Right);
                }
            }

            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Centers == null) continue;
                foreach (var station in DimensionGeometry.ProjectedStations(bolt.Centers, Axis.X, tol))
                    stations.Add(station);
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
            return DimensionGeometry.UniqueSorted(values, tol);
        }

        private static double FeatureTolerance(DrawingRules rules)
        {
            double tol = rules != null ? rules.StationToleranceMm : 1.0;
            if (tol <= 0 || tol > 0.5)
                return 0.5;
            return tol;
        }

        private static Bounds2 MainPartBounds(BeamAssembly beam)
        {
            bool any = false;
            double minX = 0, minY = 0, maxX = 0, maxY = 0;
            foreach (var part in beam.Parts)
            {
                if (part == null || !part.IsMain || !part.Bounds.Valid)
                    continue;
                if (!any)
                {
                    minX = part.Bounds.Left;
                    minY = part.Bounds.Bottom;
                    maxX = part.Bounds.Right;
                    maxY = part.Bounds.Top;
                    any = true;
                }
                else
                {
                    minX = Math.Min(minX, part.Bounds.Left);
                    minY = Math.Min(minY, part.Bounds.Bottom);
                    maxX = Math.Max(maxX, part.Bounds.Right);
                    maxY = Math.Max(maxY, part.Bounds.Top);
                }
            }
            return any ? new Bounds2(minX, minY, maxX, maxY) : new Bounds2();
        }

        private static Bounds2 AssemblySolidBounds(BeamAssembly beam)
        {
            bool any = false;
            double minX = 0, minY = 0, maxX = 0, maxY = 0;
            foreach (var part in beam.Parts)
            {
                if (part == null || !part.Bounds.Valid)
                    continue;
                if (!any)
                {
                    minX = part.Bounds.Left;
                    minY = part.Bounds.Bottom;
                    maxX = part.Bounds.Right;
                    maxY = part.Bounds.Top;
                    any = true;
                }
                else
                {
                    minX = Math.Min(minX, part.Bounds.Left);
                    minY = Math.Min(minY, part.Bounds.Bottom);
                    maxX = Math.Max(maxX, part.Bounds.Right);
                    maxY = Math.Max(maxY, part.Bounds.Top);
                }
            }
            return any ? new Bounds2(minX, minY, maxX, maxY) : new Bounds2();
        }

        private static double MainPartHeight(BeamAssembly beam)
        {
            var bounds = MainPartBounds(beam);
            return bounds.Valid ? bounds.Height : 0;
        }

        private static double AssemblySolidLength(BeamAssembly beam)
        {
            var bounds = AssemblySolidBounds(beam);
            return bounds.Valid ? bounds.Width : 0;
        }

        private static bool IsFrontWebHole(BoltInfo bolt)
        {
            return IsFrontWebHole(bolt, new Bounds2());
        }

        private static bool IsFrontWebHole(BoltInfo bolt, Bounds2 main)
        {
            if (bolt == null)
                return false;
            if (bolt.FrontNormalKnown)
            {
                if (!bolt.IsMainPartBolt)
                    return false;
                if (bolt.FrontNormal < 0.9)
                    return false;
            }
            else if (bolt.NormalKnown)
            {
                if (!bolt.IsMainPartBolt)
                    return false;
                if (Math.Abs(bolt.NormalZ) < 0.9)
                    return false;
            }

            if (main.Valid && bolt.Centers != null && bolt.Centers.Count > 0)
            {
                bool anyInside = false;
                foreach (var center in bolt.Centers)
                {
                    if (center.Y >= main.Bottom - 0.5 && center.Y <= main.Top + 0.5)
                        anyInside = true;
                }
                if (!anyInside)
                    return false;
            }

            return true;
        }

        private static List<double> CollectWebHoleStations(BeamAssembly beam, double tol)
        {
            var stations = new List<double>();
            var mainBounds = MainPartBounds(beam);
            foreach (var bolt in beam.Bolts)
            {
                if (!IsFrontWebHole(bolt, mainBounds) || bolt.Centers == null)
                    continue;
                foreach (var center in bolt.Centers)
                    stations.Add(center.X);
            }
            return DimensionGeometry.UniqueSorted(stations, tol);
        }

        private static void AddMainViewVerticalHoleChain(
            ViewPlan view,
            BeamAssembly beam,
            double left,
            double right,
            double bottom,
            double top,
            double tol)
        {
            var clusters = new List<HoleCluster>();
            var mainBounds = MainPartBounds(beam);
            foreach (var bolt in beam.Bolts)
            {
                if (!IsFrontWebHole(bolt, mainBounds) || bolt.Centers == null || bolt.Centers.Count == 0)
                    continue;

                double x = bolt.Centers.Average(c => c.X);
                var ys = new List<double>();
                foreach (var center in bolt.Centers)
                {
                    if (center.Y < bottom - tol || center.Y > top + tol)
                        continue;
                    ys.Add(center.Y);
                }
                ys = DimensionGeometry.UniqueSorted(ys, tol);
                if (ys.Count == 0)
                    continue;

                HoleCluster cluster = null;
                foreach (var existing in clusters)
                {
                    if (Math.Abs(existing.X - x) <= Math.Max(tol, 20))
                    {
                        cluster = existing;
                        break;
                    }
                }
                if (cluster == null)
                {
                    cluster = new HoleCluster { X = x };
                    clusters.Add(cluster);
                }
                foreach (var y in ys)
                    cluster.Ys.Add(y);
                cluster.Ys = DimensionGeometry.UniqueSorted(cluster.Ys, tol);
            }

            if (clusters.Count == 0)
                return;

            bool samePattern = true;
            for (int i = 1; i < clusters.Count; i++)
            {
                if (!SameStations(clusters[0].Ys, clusters[i].Ys, tol))
                {
                    samePattern = false;
                    break;
                }
            }

            if (samePattern)
            {
                AddVerticalChain(view, clusters[0].Ys, bottom, top, left, -12, tol);
                return;
            }

            var emitted = new List<List<double>>();
            int leftCount = 0;
            int rightCount = 0;
            foreach (var cluster in clusters.OrderBy(c => c.X))
            {
                bool already = false;
                foreach (var pattern in emitted)
                {
                    if (SameStations(pattern, cluster.Ys, tol))
                    {
                        already = true;
                        break;
                    }
                }
                if (already)
                    continue;

                bool atLeft = Math.Abs(cluster.X - left) <= Math.Abs(cluster.X - right);
                double offset = atLeft ? -12 - 10 * leftCount++ : 12 + 10 * rightCount++;
                AddVerticalChain(view, cluster.Ys, bottom, top, atLeft ? left : right, offset, tol);
                emitted.Add(cluster.Ys);
            }
        }

        private static void AddVerticalChain(
            ViewPlan view,
            List<double> ys,
            double bottom,
            double top,
            double face,
            double offset,
            double tol)
        {
            var stations = new List<double> { bottom, top };
            stations.AddRange(ys);
            stations = DimensionGeometry.RoundStations(stations);
            if (stations.Count < 2)
                return;

            view.Dimensions.Add(Chain(
                Axis.Y,
                stations,
                offset,
                "C",
                "Front",
                WebSide.Unknown,
                ReferenceKind.Axis,
                face));
        }

        private static bool SameStations(List<double> a, List<double> b, double tol)
        {
            if (a == null || b == null || a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (Math.Abs(a[i] - b[i]) > tol)
                    return false;
            }
            return true;
        }

        private sealed class HoleCluster
        {
            public double X;
            public List<double> Ys = new List<double>();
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
            return Chain(axis, stations, offset, tier, viewRole, side, reference, 0);
        }

        private static DimensionRow Chain(
            Axis axis,
            IEnumerable<double> stations,
            double offset,
            string tier,
            string viewRole,
            WebSide side,
            ReferenceKind reference,
            double face)
        {
            var row = new DimensionRow();
            row.Axis = axis;
            row.Offset = offset;
            row.Kind = tier;
            row.Tier = tier;
            row.ViewRole = viewRole;
            row.Side = side;
            row.Reference = reference;
            row.Style = DimensionStyle.Chain;
            row.AttributeFile = "standard";
            row.Points.AddRange(DimensionGeometry.ChainPoints(axis, DimensionGeometry.RoundStations(stations), DimensionGeometry.RoundMm(face)));
            return row;
        }

        private static bool HasNearbySection(List<SectionRequest> sections, double position, double tolerance)
        {
            foreach (var section in sections)
            {
                if (section != null && Math.Abs(section.Position - position) <= tolerance)
                    return true;
            }
            return false;
        }

        private static void ApplyUniformScale(DrawingPlan plan)
        {
            if (plan == null || plan.Views == null)
                return;

            double denominator = plan.Scale != null ? plan.Scale.Denominator : 0;
            foreach (var view in plan.Views)
            {
                if (view != null)
                    view.ScaleDenominator = denominator;
            }
        }

        private static void PlaceHoleMarks(DrawingPlan plan)
        {
            if (plan == null || plan.Views == null)
                return;

            double scale = plan.Scale != null ? plan.Scale.Denominator : 10;
            double offset = HoleMarkPlacement.OffsetForScale(scale);
            foreach (var view in plan.Views)
            {
                if (view == null || view.HoleMarks == null)
                    continue;
                int stagger = 0;
                foreach (var mark in view.HoleMarks)
                {
                    HoleMarkPlacement.Place(mark, view.ModelBounds, offset, stagger);
                    stagger++;
                }
            }
        }

        private static List<double> ClampStations(List<double> stations, double left, double right, double tolerance)
        {
            return DimensionGeometry.ClampStations(stations, left, right, tolerance);
        }

        private static void SanitizeDimensions(DrawingPlan plan)
        {
            if (plan == null || plan.Views == null)
                return;

            foreach (var view in plan.Views)
            {
                if (view == null || view.Dimensions == null || !view.ModelBounds.Valid)
                    continue;

                double maxSpan = view.ModelBounds.Width;
                if (view.ModelBounds.Height > maxSpan)
                    maxSpan = view.ModelBounds.Height;
                maxSpan += 2.0;

                for (int i = view.Dimensions.Count - 1; i >= 0; i--)
                {
                    var row = view.Dimensions[i];
                    if (row == null || !DimensionGeometry.PointsNearBounds(row, view.ModelBounds, 2.0)
                        || !DimensionGeometry.SpanWithin(row, maxSpan, 2.0))
                    {
                        view.Dimensions.RemoveAt(i);
                    }
                }
            }

            plan.Dimensions.Clear();
            foreach (var view in plan.Views)
            {
                if (view != null && view.Dimensions != null)
                    plan.Dimensions.AddRange(view.Dimensions);
            }
        }

        private static double AssociationTolerance(DrawingRules rules)
        {
            return Math.Max(rules.StationToleranceMm * 8, 20);
        }

        private static double HoleDiameterOf(BoltInfo bolt)
        {
            if (bolt == null) return 0;
            if (bolt.HoleDiameter > 0) return bolt.HoleDiameter;
            return bolt.Diameter;
        }

        private static bool CoveredByHoleSection(BeamAssembly beam, List<SectionRequest> unique, double position, DrawingRules rules)
        {
            double tol = AssociationTolerance(rules);
            foreach (var section in unique)
            {
                if (section == null || section.Score < 80)
                    continue;
                foreach (var part in beam.Parts)
                {
                    if (part == null || part.IsMain || !part.Bounds.Valid)
                        continue;
                    if (position < part.Bounds.Left - tol || position > part.Bounds.Right + tol)
                        continue;
                    if (section.Position >= part.Bounds.Left - tol && section.Position <= part.Bounds.Right + tol)
                        return true;
                }
            }
            return false;
        }

        private static double SectionStationForHole(BeamAssembly beam, BoltInfo bolt, double holeX, DrawingRules rules)
        {
            double tol = AssociationTolerance(rules);
            foreach (var part in beam.Parts)
            {
                if (part == null || part.IsMain || !part.Bounds.Valid || !IsAnglePart(part))
                    continue;
                if (holeX < part.Bounds.Left - tol || holeX > part.Bounds.Right + tol)
                    continue;
                return SectionStationForPart(beam, part, rules);
            }

            if (IsFrontWebHole(bolt, MainPartBounds(beam)))
                return holeX;

            foreach (var part in beam.Parts)
            {
                if (part == null || part.IsMain || !part.Bounds.Valid || !part.IsRib)
                    continue;
                if (holeX >= part.Bounds.Left - tol && holeX <= part.Bounds.Right + tol)
                    return part.Bounds.CenterX;
            }
            return double.NaN;
        }

        private static bool RepeatedPartAlreadySectioned(BeamAssembly beam, List<SectionRequest> unique, SectionRequest candidate)
        {
            PartInfo part = null;
            foreach (var item in beam.Parts)
            {
                if (item == null || item.IsMain || !item.Bounds.Valid)
                    continue;
                if (Math.Abs(SectionStationForPart(beam, item, null) - candidate.Position) <= 1.0
                    || Math.Abs(item.Bounds.CenterX - candidate.Position) <= 1.0)
                {
                    part = item;
                    break;
                }
            }
            if (part == null || string.IsNullOrEmpty(part.Profile))
                return false;

            string token = (part.Position ?? string.Empty)
                + ":" + (part.Profile ?? string.Empty)
                + ":" + (part.Role ?? string.Empty)
                + ":" + part.Side
                + ":" + (part.IsRib ? "R" : "P")
                + ":" + (part.IsMain ? "M" : "S")
                + ":" + DimensionGeometry.RoundMm(part.Bounds.Height).ToString(CultureInfo.InvariantCulture)
                + ":" + DimensionGeometry.RoundMm(part.Bounds.Width).ToString(CultureInfo.InvariantCulture);
            foreach (var section in unique)
            {
                if (section != null && SectionDedupKey(section.Signature).IndexOf(SectionDedupKey(token), StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        private static string SectionDedupKey(string signature)
        {
            if (string.IsNullOrEmpty(signature))
                return string.Empty;
            var tokens = signature.Split('|');
            for (int i = 0; i < tokens.Length; i++)
            {
                if (tokens[i].StartsWith("H:", StringComparison.Ordinal))
                    continue;
                int split = tokens[i].IndexOf(':');
                if (split > 0)
                    tokens[i] = tokens[i].Substring(split + 1);
            }
            return string.Join("|", tokens);
        }

        private static bool IsLongitudinalFlangeHole(BeamAssembly beam, BoltInfo bolt)
        {
            if (bolt == null || !bolt.IsMainPartBolt)
                return false;
            var longitudinal = FindBolt(beam != null ? beam.Longitudinal : null, bolt.Id);
            if (longitudinal != null && longitudinal.FrontNormalKnown)
                return longitudinal.FrontNormal >= 0.9;
            if (bolt.NormalKnown)
                return Math.Abs(bolt.NormalY) >= 0.9;
            return false;
        }

        private static double AngleLegThickness(PartInfo part)
        {
            double parsed = ParseAngleThickness(part != null ? part.Profile : null);
            double leg = ParseAngleLegWidth(part != null ? part.Profile : null);
            double thickness = part != null ? part.Thickness : 0;
            if (parsed > 0 && (thickness <= 0 || (leg > 0 && thickness >= leg - 0.5) || Math.Abs(thickness - leg) <= 1.0))
                return parsed;
            if (thickness > 0 && (leg <= 0 || thickness < leg - 0.5))
                return thickness;
            return parsed > 0 ? parsed : 9;
        }

        private static double ParseAngleThickness(string profile)
        {
            if (string.IsNullOrEmpty(profile))
                return 0;
            int mark = IndexOfThicknessMark(profile);
            if (mark < 0 || mark + 1 >= profile.Length)
                return 0;
            int start = mark + 1;
            int end = start;
            while (end < profile.Length && (char.IsDigit(profile[end]) || profile[end] == '.'))
                end++;
            double thickness;
            if (end > start && double.TryParse(profile.Substring(start, end - start), NumberStyles.Float, CultureInfo.InvariantCulture, out thickness))
                return thickness;
            return 0;
        }

        private static double ParseAngleLegWidth(string profile)
        {
            if (string.IsNullOrEmpty(profile) || profile.Length < 2)
                return 0;
            int start = 0;
            if (profile[0] == 'L' || profile[0] == 'l' || profile[0] == 'У' || profile[0] == 'у')
                start = 1;
            int end = start;
            while (end < profile.Length && (char.IsDigit(profile[end]) || profile[end] == '.'))
                end++;
            double width;
            if (end > start && double.TryParse(profile.Substring(start, end - start), NumberStyles.Float, CultureInfo.InvariantCulture, out width))
                return width;
            return 0;
        }

        private static int IndexOfThicknessMark(string profile)
        {
            for (int i = 0; i < profile.Length; i++)
            {
                char c = profile[i];
                if (c == 'X' || c == 'x' || c == '×' || c == 'Х' || c == 'х')
                    return i;
            }
            return -1;
        }

        private static bool HasEndConnectionWebHoles(BeamAssembly beam, Bounds2 assembly, Bounds2 main)
        {
            if (!assembly.Valid)
                return false;
            double leftLimit = main.Valid ? main.Left + 150 : assembly.Left + 150;
            double rightLimit = main.Valid ? main.Right - 150 : assembly.Right - 150;
            foreach (var bolt in beam.Bolts)
            {
                if (!IsFrontWebHole(bolt, main) || bolt.Centers == null || bolt.Centers.Count == 0)
                    continue;
                double x = bolt.Centers.Average(c => c.X);
                if (x <= leftLimit || x >= rightLimit)
                    return true;
            }
            return false;
        }

        private static double SectionStationForPart(BeamAssembly beam, PartInfo part, DrawingRules rules)
        {
            if (!IsAnglePart(part))
                return part.Bounds.CenterX;

            double heel = AngleHeelX(beam, part);
            double thickness = AngleLegThickness(part);
            if (Math.Abs(heel - part.Bounds.Right) <= 1.0)
                return part.Bounds.Right - thickness * 0.5;
            if (Math.Abs(heel - part.Bounds.Left) <= 1.0)
                return part.Bounds.Left + thickness * 0.5;

            double holeX = NearestAngleHoleX(beam, part, rules);
            if (!double.IsNaN(holeX))
                return holeX;
            return part.Bounds.CenterX;
        }

        private static double AngleHeelX(BeamAssembly beam, PartInfo part)
        {
            if (part.HasHeel)
                return part.HeelX;

            double holeX = NearestAngleHoleX(beam, part, null);
            if (!double.IsNaN(holeX))
            {
                if (Math.Abs(holeX - part.Bounds.Right) <= Math.Abs(holeX - part.Bounds.Left))
                    return part.Bounds.Right;
                return part.Bounds.Left;
            }
            return part.Bounds.Left;
        }

        private static double NearestAngleHoleX(BeamAssembly beam, PartInfo part, DrawingRules rules)
        {
            double tol = rules != null ? AssociationTolerance(rules) : 20;
            double best = double.NaN;
            double bestDist = double.MaxValue;
            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Centers == null || bolt.Centers.Count == 0)
                    continue;
                double x = bolt.Centers.Average(c => c.X);
                if (x < part.Bounds.Left - tol || x > part.Bounds.Right + tol)
                    continue;
                double dist = 0;
                if (x < part.Bounds.Left)
                    dist = part.Bounds.Left - x;
                else if (x > part.Bounds.Right)
                    dist = x - part.Bounds.Right;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = x;
                }
            }
            return best;
        }

        private static bool IsAnglePart(PartInfo part)
        {
            if (part == null)
                return false;
            return IsAngleProfile(part.Profile)
                || (!string.IsNullOrEmpty(part.Name) && (
                    part.Name.IndexOf("уголок", StringComparison.OrdinalIgnoreCase) >= 0
                    || part.Name.IndexOf("angle", StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private static bool IsAngleProfile(string profile)
        {
            return !string.IsNullOrEmpty(profile)
                && (profile.StartsWith("L", StringComparison.OrdinalIgnoreCase)
                    || profile.StartsWith("У", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsChannel(BeamAssembly beam)
        {
            string profile = beam != null ? beam.Profile : null;
            if (string.IsNullOrEmpty(profile) && beam != null && beam.MainParts != null)
            {
                foreach (var part in beam.MainParts)
                {
                    if (part != null && !string.IsNullOrEmpty(part.Profile))
                    {
                        profile = part.Profile;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(profile))
                return false;
            return profile.StartsWith("U", StringComparison.OrdinalIgnoreCase)
                || profile.StartsWith("[", StringComparison.OrdinalIgnoreCase)
                || profile.StartsWith("Ш", StringComparison.OrdinalIgnoreCase)
                || profile.IndexOf("U20", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool HasDistinctLongitudinal(BeamAssembly beam)
        {
            return beam != null
                && beam.Longitudinal != null
                && beam.Front != null
                && beam.Longitudinal != beam.Front
                && !string.Equals(beam.Longitudinal.ViewRole, beam.Front.ViewRole, StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<double> SectionVerticalStations(BeamAssembly beam, BoltInfo bolt, double height)
        {
            var source = bolt;
            if (beam.Front != null)
            {
                var match = FindBolt(beam.Front, bolt.Id);
                if (match != null)
                    source = match;
            }
            if (source.Centers == null)
                yield break;
            var mainBounds = MainPartBounds(beam);
            double originY = mainBounds.Valid ? mainBounds.Bottom : (beam.Front != null && beam.Front.Bounds.Valid ? beam.Front.Bounds.Bottom : 0);
            foreach (var c in source.Centers)
                yield return Clamp(c.Y - originY, 0, height);
        }

        private static double LongitudinalWebAxis(BeamAssembly beam)
        {
            if (beam.Longitudinal != null)
            {
                foreach (var part in beam.Longitudinal.Parts)
                {
                    if (part != null && part.IsMain && part.Bounds.Valid)
                        return IsChannel(beam) || IsAngleProfile(beam.Profile) ? part.Bounds.Bottom : part.Bounds.CenterY;
                }
                if (beam.Longitudinal.Bounds.Valid)
                    return IsChannel(beam) || IsAngleProfile(beam.Profile) ? beam.Longitudinal.Bounds.Bottom : beam.Longitudinal.Bounds.CenterY;
            }
            return 0;
        }

        private static BoltInfo FindBolt(ViewGeometry view, int id)
        {
            if (view == null || view.Bolts == null) return null;
            foreach (var bolt in view.Bolts)
            {
                if (bolt != null && bolt.Id == id)
                    return bolt;
            }
            return null;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static void Flatten(DrawingPlan plan)
        {
            var seenMarks = new HashSet<int>();
            foreach (var view in plan.Views)
            {
                if (view.Dimensions != null)
                    plan.Dimensions.AddRange(view.Dimensions);
                if (view.HoleMarks == null)
                    continue;
                foreach (var mark in view.HoleMarks)
                {
                    if (mark == null)
                        continue;
                    if (mark.BoltId != 0 && !seenMarks.Add(mark.BoltId))
                        continue;
                    plan.HoleMarks.Add(mark);
                }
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
