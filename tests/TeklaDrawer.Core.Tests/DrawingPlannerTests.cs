using System.Linq;
using Xunit;

namespace TeklaDrawer.Core.Tests
{
    public sealed class DrawingPlannerTests
    {
        [Fact]
        public void Plan_SelectsStandardGostScale()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());

            Assert.NotNull(plan.Scale);
            Assert.True(GostScale.IsStandardDenominator(plan.Scale.Denominator));
            Assert.StartsWith("1:", plan.Scale.Label);
            Assert.Equal("1:10", plan.Scale.Label);
        }

        [Fact]
        public void Plan_DoesNotShortenWhenViewFits()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.ShortBeamThatFitsAtScale10());
            Assert.Equal("1:10", plan.Scale.Label);
            Assert.False(plan.ShorteningApplied);
            Assert.NotNull(plan.Shortening);
            Assert.False(plan.Shortening.Applied);
            Assert.False(plan.Shortening.CutParts);
        }

        [Fact]
        public void Plan_KeepsPreferredScaleAndShortensInsteadOfDroppingTo1To20()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());

            Assert.Equal("1:10", plan.Scale.Label);
            Assert.Equal("A3", plan.SheetFormat);
            Assert.True(plan.ShorteningApplied);
            Assert.True(plan.Shortening.CutParts);
            Assert.False(plan.Shortening.SkewParts);
            Assert.Equal("BothDirections", plan.Shortening.CutPartType);
            Assert.Equal(1.0, plan.Shortening.Offset);
        }

        [Fact]
        public void Plan_ShortensOnlyWhenForcedScaleDoesNotFit()
        {
            var rules = DrawingRules.DefaultBeamV1();
            rules.SheetFormat = "A4";
            rules.Landscape = true;
            rules.ForcedScaleDenominator = 10;

            var plan = DrawingPlanner.PlanBeam(TestBeams.LongBeamThatNeedsShortening(), rules);

            Assert.Equal("1:10", plan.Scale.Label);
            Assert.True(plan.ShorteningApplied);
            Assert.True(plan.Shortening.Applied);
            Assert.True(plan.Shortening.RemovedLength > 0);
            Assert.True(plan.Shortening.RemainingLength < plan.Shortening.OriginalLength);
        }

        [Fact]
        public void Plan_StepsUpSheetFormatWhenShorteningCannotFitHeight()
        {
            var rules = DrawingRules.DefaultBeamV1();
            rules.SheetFormat = "A4";
            rules.Landscape = true;

            var plan = DrawingPlanner.PlanBeam(TestBeams.TallBeamThatNeedsLargerSheet(), rules);

            Assert.Equal("1:10", plan.Scale.Label);
            Assert.NotEqual("A4", plan.SheetFormat);
            Assert.Contains(plan.SheetFormat, new[] { "A3", "A2", "A1", "A0" });
            Assert.False(plan.ShorteningApplied);
        }

        [Fact]
        public void Plan_LeavesShortCrossSectionsUnshortened()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            var sections = plan.Views.Where(v => v.Role == "Section").ToList();

            Assert.NotEmpty(sections);
            Assert.All(sections, v =>
            {
                Assert.NotNull(v.Shortening);
                Assert.False(v.Shortening.Applied);
                Assert.False(v.Shortening.CutParts);
            });
        }

        [Fact]
        public void Plan_CreatesAbcChainDimensions()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());

            Assert.Contains(plan.Dimensions, d => d.Tier == "A" || d.Kind == "A");
            Assert.Contains(plan.Dimensions, d => d.Tier == "B" || d.Kind == "B");
            Assert.Contains(plan.Dimensions, d => d.Tier == "C" || d.Kind == "C");
            Assert.All(plan.Dimensions, d => Assert.True(d.Points.Count >= 2));
            Assert.DoesNotContain(plan.Dimensions, d => (d.Kind ?? string.Empty).ToLowerInvariant().Contains("ordinate"));
        }

        [Fact]
        public void Plan_DeduplicatesAssemblyDimensionThatEqualsOverall()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            var front = plan.Views.Single(v => v.Role == "Front");

            var overall = front.Dimensions.Where(d => d.Tier == "A" && d.Axis == Axis.X).ToList();
            Assert.Single(overall);

            var duplicateB = front.Dimensions.Where(d =>
                d.Tier == "B" &&
                d.Axis == Axis.X &&
                d.Points.Count == 2 &&
                Nearly(d.Points[0].X, 0) &&
                Nearly(d.Points[1].X, 4254)).ToList();

            Assert.Empty(duplicateB);
        }

        [Fact]
        public void Plan_SplitsLongitudinalChainsByWebSide()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            var longitudinal = plan.Views.Single(v => v.Role == "Longitudinal");

            var top = longitudinal.Dimensions.Single(d => d.Tier == "C" && d.Side == WebSide.Near);
            var bottom = longitudinal.Dimensions.Single(d => d.Tier == "C" && d.Side == WebSide.Far);

            Assert.True(top.Offset > 0);
            Assert.True(bottom.Offset < 0);
            Assert.Contains(top.Points, p => Nearly(p.X, 1131));
            Assert.Contains(bottom.Points, p => Nearly(p.X, 1674));
            Assert.DoesNotContain(top.Points, p => Nearly(p.X, 1674));
            Assert.DoesNotContain(bottom.Points, p => Nearly(p.X, 1131));
        }

        [Fact]
        public void Plan_EmitsUniqueCrossSectionsWithAxisAndFlangeChains()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            var sections = plan.Views.Where(v => v.Role == "Section").ToList();

            Assert.True(sections.Count >= 2);
            Assert.Equal(sections.Count, plan.Sections.Count);
            Assert.Equal(plan.Sections.Select(s => s.Signature).Distinct().Count(), plan.Sections.Count);

            var detailed = sections.First(v => v.Dimensions.Any(d => d.Axis == Axis.Y && d.Points.Count >= 2));
            var vertical = detailed.Dimensions.First(d => d.Axis == Axis.Y);
            Assert.True(vertical.Points.First().Y <= 0 + 1e-6 || vertical.Points.Min(p => p.Y) <= 1);
            Assert.True(vertical.Points.Max(p => p.Y) >= 199);

            var withHoles = sections.FirstOrDefault(v => v.HoleMarks.Count > 0);
            Assert.NotNull(withHoles);
            Assert.Contains(withHoles.Dimensions, d => d.Axis == Axis.X && d.Reference == ReferenceKind.Axis);
        }

        [Fact]
        public void Plan_AddsHoleMarksAndSkipsWeldMarks()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());

            Assert.Contains(plan.HoleMarks, m => m.Text == "2 отв. Ø14");
            Assert.Contains(plan.HoleMarks, m => m.Text == "1 отв. Ø14");
            Assert.DoesNotContain(plan.HoleMarks, m => (m.Text ?? string.Empty).ToLowerInvariant().Contains("шов"));
            Assert.DoesNotContain(plan.Warnings, w => w.ToLowerInvariant().Contains("свар"));
        }

        [Fact]
        public void Plan_KeepsEveryMainPartPositionOnWeldedBeam()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.WeldedMultiMainBeam());

            Assert.Contains("1124", plan.MainPartPositions);
            Assert.Contains("1283", plan.MainPartPositions);
            Assert.Contains("1441", plan.MainPartPositions);
        }

        [Fact]
        public void Plan_FromViewGeometry_UsesBoundsAndParts()
        {
            var plan = new DrawingPlanner().Plan(TestBeams.SampleView());
            Assert.NotEmpty(plan.Dimensions);
            Assert.NotEmpty(plan.Views);
        }

        [Fact]
        public void Plan_UsesAxisReferenceForHolesAndFaceReferenceForOverall()
        {
            var plan = new DrawingPlanner().PlanBeam(TestBeams.SampleKmdBeam());
            Assert.Contains(plan.Dimensions, d => d.Tier == "A" && d.Reference == ReferenceKind.Face);
            Assert.Contains(plan.Dimensions, d => d.Tier == "C" && d.Reference == ReferenceKind.Axis);
        }

        private static bool Nearly(double a, double b)
        {
            return System.Math.Abs(a - b) < 1.5;
        }
    }
}
