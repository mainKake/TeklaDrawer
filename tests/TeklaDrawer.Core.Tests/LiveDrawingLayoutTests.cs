using System;
using System.IO;
using System.Linq;
using Xunit;

namespace TeklaDrawer.Core.Tests
{
    public sealed class LiveDrawingLayoutTests
    {
        [Fact]
        public void ViewTransform_ProjectsG9FrontPointIntoDisplayCoordinates()
        {
            var origin = new[] { 3076.0, 608.0, 6460.0 };
            var axisX = new[] { -1.0, 0.0, 0.0 };
            var axisY = new[] { 0.0, 0.0, 1.0 };

            var bolt = ViewCoordinateTransform.ToView(110, 620.2, 6460, origin, axisX, axisY);
            Assert.Equal(2966.0, bolt.X, 3);
            Assert.Equal(0.0, bolt.Y, 3);
            Assert.False(ViewCoordinateTransform.LooksLikeUntransformedModelXy(bolt, 110, 620.2, 1.0));

            var untransformed = new XY(110, 620.2);
            Assert.True(ViewCoordinateTransform.LooksLikeUntransformedModelXy(untransformed, 110, 620.2, 1.0));
        }

        [Fact]
        public void ViewTransform_DoesNotTreatModelXyAsFrontViewCoordinates()
        {
            var origin = new[] { 3076.0, 608.0, 6460.0 };
            var axisX = new[] { -1.0, 0.0, 0.0 };
            var axisY = new[] { 0.0, 0.0, 1.0 };
            var min = ViewCoordinateTransform.ToView(124, 570, 6360, origin, axisX, axisY);
            var max = ViewCoordinateTransform.ToView(3076, 646, 6560, origin, axisX, axisY);

            Assert.InRange(min.Y, -120, 120);
            Assert.InRange(max.Y, -120, 120);
            Assert.True(Math.Abs(min.X - 124) > 100);
            Assert.True(Math.Abs(max.Y - 646) > 100);
        }

        [Fact]
        public void HoleMarks_StayInsideViewNeighbourhood()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            var front = plan.Views.Single(v => v.Role == "Front");

            Assert.NotEmpty(front.HoleMarks);
            Assert.All(front.HoleMarks, mark =>
            {
                Assert.True(HoleMarkPlacement.IsInsideNeighbourhood(mark.LeaderStart, front.ModelBounds, HoleMarkPlacement.NeighbourhoodMm));
                Assert.True(HoleMarkPlacement.IsInsideNeighbourhood(mark.Insertion, front.ModelBounds, HoleMarkPlacement.NeighbourhoodMm));
                Assert.True(mark.Insertion.Y >= front.ModelBounds.Top + 1);
                Assert.True(Math.Abs(mark.Insertion.Y - mark.LeaderStart.Y) > 1);
                Assert.Contains("отв. Ø", mark.Text);
                Assert.DoesNotContain(" отв. O", mark.Text);
            });
        }

        [Fact]
        public void HoleMarks_OnShiftedViewBounds_DoNotJumpToModelOrigin()
        {
            var beam = TestBeams.SampleKmdBeam();
            ShiftBeam(beam, 2545, 570);
            var plan = new DrawingPlanner().PlanBeam(beam);
            var front = plan.Views.Single(v => v.Role == "Front");

            Assert.All(front.HoleMarks, mark =>
            {
                Assert.True(mark.Insertion.X >= front.ModelBounds.Left - 80);
                Assert.True(mark.Insertion.X <= front.ModelBounds.Right + 80);
                Assert.True(mark.Insertion.Y >= front.ModelBounds.Top);
                Assert.True(mark.Insertion.Y <= front.ModelBounds.Top + HoleMarkPlacement.NeighbourhoodMm);
                Assert.False(Math.Abs(mark.Insertion.X) < 1 && Math.Abs(mark.Insertion.Y) < 1);
            });
        }

        [Fact]
        public void Dimensions_StayOnViewFacesInsteadOfZeroWhenGeometryIsShifted()
        {
            var beam = TestBeams.SampleKmdBeam();
            ShiftBeam(beam, 2545, 570);
            var plan = new DrawingPlanner().PlanBeam(beam);
            var front = plan.Views.Single(v => v.Role == "Front");

            Assert.NotEmpty(front.Dimensions);
            Assert.All(front.Dimensions, row =>
                Assert.True(DimensionGeometry.PointsNearBounds(row, front.ModelBounds, 1.5)));

            var overall = front.Dimensions.First(d => d.Tier == "A" && d.Axis == Axis.X);
            Assert.Equal(2545, overall.Points.Min(p => p.X), 1);
            Assert.Equal(2545 + 4254, overall.Points.Max(p => p.X), 1);
            Assert.All(overall.Points, p => Assert.Equal(front.ModelBounds.Bottom, p.Y, 1));
            Assert.DoesNotContain(front.Dimensions, d => d.Points.Any(p => Math.Abs(p.X) < 1 && Math.Abs(p.Y) < 1));
        }

        [Fact]
        public void Dimensions_DoNotUseUntransformedModelExtentLike4855()
        {
            var beam = LoadG9();
            ShiftBeam(beam, 2545, 0);
            var plan = DrawingPlanner.PlanBeam(beam, RulesFor(beam));
            var front = plan.Views.Single(v => v.Role == "Front");
            var overall = front.Dimensions.First(d => d.Tier == "A" && d.Axis == Axis.X);
            double span = Math.Abs(overall.Points.Last().X - overall.Points.First().X);

            Assert.Equal(beam.Length, span, 1);
            Assert.True(span < 4000);
            Assert.NotEqual(4855, span, 0);
            Assert.All(front.Dimensions, row =>
                Assert.True(DimensionGeometry.PointsNearBounds(row, front.ModelBounds, 1.5)));
        }

        [Fact]
        public void SheetLayout_PlacesEveryViewInsideFreeAreaAndAvoidsTables()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            var sheet = SheetFormat.Parse(plan.SheetFormat, true);
            var free = SheetLayout.FreeArea(sheet);

            Assert.True(plan.ViewsInsideFreeArea);
            Assert.False(SheetLayout.FramesOverlap(plan));
            Assert.True(free.Right <= sheet.WidthMm - sheet.RightReserveMm + 1e-6);
            Assert.True(free.Bottom >= sheet.BottomReserveMm - 1e-6);

            Assert.All(plan.Views, view =>
            {
                Assert.NotNull(view.Placement);
                Assert.Equal(plan.Scale.Denominator, view.ScaleDenominator);
                Assert.Equal(plan.Scale.Denominator, view.Placement.ScaleDenominator);
                Assert.True(free.Contains(view.Placement.Frame, 0.5));
                Assert.True(view.Placement.Frame.Right <= sheet.WidthMm - sheet.MarginRightMm - sheet.RightReserveMm + 0.5);
                Assert.True(view.Placement.Frame.Bottom >= sheet.MarginBottomMm + sheet.BottomReserveMm - 0.5);
                double scale = view.Placement.ScaleDenominator;
                double modelLeft = view.Placement.OriginX + view.ModelBounds.Left / scale;
                double modelBottom = view.Placement.OriginY + view.ModelBounds.Bottom / scale;
                Assert.True(free.Contains(modelLeft, modelBottom, 8));
                Assert.InRange(modelLeft, 0, sheet.WidthMm);
                Assert.InRange(modelBottom, 0, sheet.HeightMm);
            });
        }

        [Fact]
        public void SheetLayout_SectionInsertionsAreSheetMillimetresInsideFreeArea()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            var sheet = SheetFormat.Parse(plan.SheetFormat, true);
            var free = SheetLayout.FreeArea(sheet);

            Assert.NotEmpty(plan.Sections);
            Assert.All(plan.Sections, section =>
            {
                Assert.True(free.Contains(section.SheetX, section.SheetY, 40));
                Assert.True(section.SheetX < sheet.WidthMm);
                Assert.True(section.SheetY < sheet.HeightMm);
                Assert.True(section.Position < 10000);
            });
        }

        [Fact]
        public void Planner_UsesOneGostScaleOnEveryView()
        {
            var plan = DrawingPlanner.PlanBeam(LoadG9(), RulesFor(LoadG9()));
            Assert.Equal("1:10", plan.Scale.Label);
            Assert.All(plan.Views, view => Assert.Equal(10, view.ScaleDenominator));
        }

        [Fact]
        public void Planner_KeepsUniqueSectionsWithoutDuplicateStations()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            Assert.Equal(plan.Sections.Count, plan.Sections.Select(s => s.Signature).Distinct().Count());
            for (int i = 0; i < plan.Sections.Count; i++)
            {
                for (int j = i + 1; j < plan.Sections.Count; j++)
                    Assert.True(Math.Abs(plan.Sections[i].Position - plan.Sections[j].Position) > 20);
            }
        }

        [Fact]
        public void DrawingFonts_FallBackToGostTypeAAndKeepDiameterSign()
        {
            Assert.Equal("GOST type A", DrawingFonts.Resolve(null));
            Assert.Equal("GOST type A", DrawingFonts.Resolve("Arial"));
            Assert.Equal("GOST type B", DrawingFonts.Resolve("GOST type B"));
            Assert.True(DrawingFonts.IsGostFont("GOST 2.304-81 type A"));
            Assert.False(DrawingFonts.IsGostFont("Arial"));
            Assert.Equal("2 отв. Ø14", DrawingFonts.FormatHoleMark(2, 14));
            Assert.True(DrawingFonts.ContainsDiameterSign(DrawingFonts.FormatHoleMark(1, 14)));
        }

        [Fact]
        public void ChannelI3_DimensionsStayWithin2310AndKeepOverallLength()
        {
            var beam = TestBeams.ChannelI3();
            var plan = new DrawingPlanner().PlanBeam(beam);
            var front = plan.Views.Single(v => v.Role == "Front");

            Assert.Equal("1:10", plan.Scale.Label);
            Assert.False(plan.ShorteningApplied);
            Assert.Contains(front.Dimensions, d => d.Tier == "A" && d.Axis == Axis.X
                && Math.Abs(Math.Abs(d.Points.Last().X - d.Points.First().X) - 2310) < 1.5);

            Assert.All(front.Dimensions, row =>
            {
                Assert.True(DimensionGeometry.PointsNearBounds(row, front.ModelBounds, 2.0));
                Assert.True(DimensionGeometry.SpanWithin(row, 2312, 2.0));
                Assert.All(row.Points, p =>
                {
                    Assert.InRange(p.X, front.ModelBounds.Left - 2, front.ModelBounds.Right + 2);
                    Assert.InRange(p.Y, front.ModelBounds.Bottom - 2, front.ModelBounds.Top + 2);
                });
            });

            var spans = front.Dimensions
                .Where(d => d.Axis == Axis.X)
                .Select(d => Math.Abs(d.Points.Last().X - d.Points.First().X))
                .ToList();
            Assert.DoesNotContain(spans, span => span > 2311);
            Assert.DoesNotContain(spans, span => Math.Abs(span - 2600) < 1 || Math.Abs(span - 4695) < 1);
        }

        [Fact]
        public void ChannelI3_SectionStationsStayInsideFlangeAndViewsDoNotEnterNotes()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.ChannelI3());
            var sheet = SheetFormat.Parse("A3", true);
            var sectionArea = SheetLayout.SectionArea(sheet);
            var sections = plan.Views.Where(v => v.Role == "Section").ToList();

            Assert.NotEmpty(sections);
            Assert.All(sections, section =>
            {
                Assert.True(section.ModelBounds.Width <= 80);
                Assert.All(section.Dimensions, row =>
                {
                    Assert.True(DimensionGeometry.PointsNearBounds(row, section.ModelBounds, 2.0));
                    Assert.True(DimensionGeometry.SpanWithin(row, 210, 2.0));
                });
                Assert.NotNull(section.Placement);
                Assert.True(sectionArea.Contains(section.Placement.Frame, 0.5));
            });
        }

        [Fact]
        public void ChannelI3_FrontAndTopViewsOccupyDistinctVerticalBands()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.ChannelI3());
            var front = plan.Views.Single(v => v.Role == "Front");
            var top = plan.Views.Single(v => v.Role == "Longitudinal");

            Assert.NotNull(front.Placement);
            Assert.NotNull(top.Placement);
            Assert.True(Math.Abs(front.Placement.FrameBottom - top.Placement.FrameBottom) >= 20);
            Assert.False(front.Placement.Frame.Overlaps(top.Placement.Frame, 0.5));
            Assert.True(front.Placement.Frame.Top <= plan.FreeArea.Top + 0.5);
            Assert.True(plan.FreeArea.Top <= plan.SheetHeightMm - 10);
        }

        [Fact]
        public void ChannelI3_HoleMarksSitOutsideTheBeamAndChainsUseSeparatedPaperOffsets()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.ChannelI3());
            var front = plan.Views.Single(v => v.Role == "Front");

            Assert.All(front.HoleMarks, mark =>
            {
                Assert.True(mark.Insertion.Y >= front.ModelBounds.Top + 50);
                Assert.Contains("Ø", mark.Text);
                Assert.DoesNotContain("O14", mark.Text.Replace("Ø", string.Empty));
            });

            var offsets = front.Dimensions.Where(d => d.Axis == Axis.X).Select(d => Math.Abs(d.Offset)).Distinct().OrderBy(v => v).ToList();
            Assert.True(offsets.Count >= 2);
            for (int i = 1; i < offsets.Count; i++)
                Assert.True(offsets[i] - offsets[i - 1] >= 8);

            Assert.Equal(120, DimensionGeometry.ViewDistanceFromPaper(12, 10), 3);
            Assert.Equal(320, DimensionGeometry.ViewDistanceFromPaper(32, 10), 3);
        }

        [Fact]
        public void OutlierStationsBeyondAssemblyLengthAreDropped()
        {
            var stations = DimensionGeometry.ClampStations(new[] { -40.0, 0, 296, 2310, 2600, 4695 }, 0, 2310, 1);
            Assert.Equal(new[] { 0.0, 296.0, 2310.0 }, stations);
        }

        [Fact]
        public void G9_LayoutFitsA3FreeAreaAfterShortening()
        {
            var beam = LoadG9();
            var plan = DrawingPlanner.PlanBeam(beam, RulesFor(beam));
            var sheet = SheetFormat.Parse("A3", true);
            var free = SheetLayout.FreeArea(sheet);

            Assert.True(plan.ViewsInsideFreeArea);
            Assert.False(SheetLayout.FramesOverlap(plan));
            Assert.All(plan.Views, view => Assert.True(free.Contains(view.Placement.Frame, 0.5)));
            Assert.All(plan.HoleMarks, mark => Assert.Contains("Ø", mark.Text));
        }

        private static void ShiftBeam(BeamAssembly beam, double dx, double dy)
        {
            beam.Front.Bounds = Shift(beam.Front.Bounds, dx, dy);
            if (beam.Longitudinal != null && !ReferenceEquals(beam.Longitudinal, beam.Front))
                beam.Longitudinal.Bounds = Shift(beam.Longitudinal.Bounds, dx, dy);

            foreach (var part in beam.Parts)
            {
                if (part == null) continue;
                part.Bounds = Shift(part.Bounds, dx, dy);
                for (int i = 0; i < part.Points.Count; i++)
                    part.Points[i] = new XY(part.Points[i].X + dx, part.Points[i].Y + dy);
            }

            foreach (var bolt in beam.Bolts)
            {
                if (bolt == null || bolt.Centers == null) continue;
                for (int i = 0; i < bolt.Centers.Count; i++)
                    bolt.Centers[i] = new XY(bolt.Centers[i].X + dx, bolt.Centers[i].Y + dy);
            }

            if (beam.Front != null)
            {
                beam.Front.Parts = beam.Parts;
                beam.Front.Bolts = beam.Bolts;
            }
        }

        private static Bounds2 Shift(Bounds2 bounds, double dx, double dy)
        {
            return new Bounds2(bounds.Left + dx, bounds.Bottom + dy, bounds.Right + dx, bounds.Top + dy);
        }

        private static BeamAssembly LoadG9()
        {
            var path = Path.Combine("Fixtures", "12KM2", "g9.json");
            Assert.True(File.Exists(path), "Fixture g9.json must be copied to output.");
            return Km2ExportLoader.LoadBeam(path);
        }

        private static DrawingRules RulesFor(BeamAssembly beam)
        {
            var rules = DrawingRules.DefaultBeamV1();
            rules.SheetFormat = string.IsNullOrWhiteSpace(beam.SheetFormat) ? "A3" : beam.SheetFormat;
            rules.Landscape = true;
            return rules;
        }
    }
}
