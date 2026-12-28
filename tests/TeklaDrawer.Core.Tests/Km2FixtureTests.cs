using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace TeklaDrawer.Core.Tests
{
    public sealed class Km2FixtureTests
    {
        [Theory]
        [InlineData("n3.json", "[н.3]", "I40H2_57837_2017", 19, 9, "A2")]
        [InlineData("p4.json", "[п.4]", "I30H1_57837_2017", 15, 7, "A2")]
        [InlineData("g9.json", "[г.9]", "U20P_8240_97", 6, 4, "A3")]
        public void Loader_MapsRealExportIntoBeamAssembly(
            string file,
            string mark,
            string profile,
            int secondaryCount,
            int boltCount,
            string sheet)
        {
            var beam = Load(file);

            Assert.Equal(mark, beam.Mark);
            Assert.Equal(profile, beam.Profile);
            Assert.Equal(sheet, beam.SheetFormat);
            Assert.Equal(secondaryCount, beam.Parts.Count(p => !p.IsMain));
            Assert.Equal(boltCount, beam.Bolts.Count);
            Assert.All(beam.Bolts, b => Assert.Equal(14, b.HoleDiameter));
            Assert.All(beam.Bolts, b => Assert.Equal(12, b.BoltSize));
            Assert.NotNull(beam.Front);
            Assert.True(beam.Front.Bounds.Valid);
            Assert.NotNull(beam.Longitudinal);
            Assert.Contains(beam.MainPartPositionsOrIds(), id => id > 0);
        }

        [Fact]
        public void Loader_N3_UsesMainPartLengthAndHeight()
        {
            var beam = Load("n3.json");
            Assert.Equal(9569.5, beam.MainPartLength, 1);
            Assert.Equal(9569.5, beam.Length, 1);
            Assert.Equal(390, beam.Height, 1);
            Assert.Equal(300, beam.FlangeWidth, 1);
            Assert.Contains(beam.Parts, p => p.IsRib && (p.Name ?? string.Empty).IndexOf("Ребро", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(beam.Bolts, b => b.Count == 3);
        }

        [Fact]
        public void Loader_G9_UsesAssemblyEnvelopeLongerThanChannel()
        {
            var beam = Load("g9.json");
            Assert.Equal(2952, beam.MainPartLength, 1);
            Assert.Equal(2992, beam.Length, 1);
            Assert.Equal(200, beam.Height, 1);
            Assert.Equal(76, beam.FlangeWidth, 1);
            Assert.True(beam.Front.Bounds.Width >= 2991);
        }

        [Fact]
        public void DimensionGeometry_OrdersUnorderedTeklaPointsAndUsesProjectedSteps()
        {
            var raw = new[]
            {
                new XY(-20, 65),
                new XY(0, 100),
                new XY(1310.8, 65),
                new XY(1521.2, 65),
                new XY(2952, 75),
                new XY(2972, 65)
            };

            var ordered = DimensionGeometry.OrderAlongAxis(raw, Axis.X);
            Assert.Equal(-20, ordered[0].X, 3);
            Assert.Equal(2972, ordered[ordered.Count - 1].X, 3);

            var projected = DimensionGeometry.ProjectedSteps(raw, Axis.X);
            Assert.Equal(20.0, projected[0], 1);
            Assert.Equal(20.0, projected[projected.Count - 1], 1);
            Assert.True(DimensionGeometry.EuclideanDistance(raw[0], raw[1]) > projected[0] + 1);
        }

        [Theory]
        [InlineData("n3.json")]
        [InlineData("p4.json")]
        [InlineData("g9.json")]
        public void Planner_RealBeams_FollowV1Rules(string file)
        {
            var beam = Load(file);
            var rules = RulesFor(beam);
            var plan = DrawingPlanner.PlanBeam(beam, rules);

            Assert.NotNull(plan.Scale);
            Assert.True(GostScale.IsStandardDenominator(plan.Scale.Denominator));
            Assert.StartsWith("1:", plan.Scale.Label);
            Assert.Equal("1:10", plan.Scale.Label);
            Assert.Equal(beam.SheetFormat, plan.SheetFormat);

            Assert.NotEmpty(plan.Dimensions);
            Assert.All(plan.Dimensions, d => Assert.True(d.Points.Count >= 2));
            Assert.All(plan.Dimensions, d => Assert.Equal(DimensionStyle.Chain, d.Style));
            Assert.All(plan.Dimensions, d => Assert.Equal("standard", d.AttributeFile));
            Assert.DoesNotContain(plan.Dimensions, d => d.Style == DimensionStyle.Ordinate);
            Assert.DoesNotContain(plan.Dimensions, d => (d.Kind ?? string.Empty).IndexOf("ordinate", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.All(plan.Dimensions, d => Assert.True(IsOrdered(d)));

            Assert.NotEmpty(plan.HoleMarks);
            Assert.All(plan.HoleMarks, m => Assert.Contains("отв. Ø14", m.Text));
            Assert.DoesNotContain(plan.HoleMarks, m => (m.Text ?? string.Empty).IndexOf("шов", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.DoesNotContain(plan.Warnings, w => (w ?? string.Empty).IndexOf("свар", StringComparison.OrdinalIgnoreCase) >= 0);

            Assert.Contains(plan.Views, v => v.Role == "Front");
            Assert.Contains(plan.Views, v => v.Role == "Longitudinal");
            Assert.Contains(plan.Views, v => v.Role == "Section");
            Assert.Equal(plan.Sections.Count, plan.Views.Count(v => v.Role == "Section"));
            Assert.Equal(plan.Sections.Select(s => s.Signature).Distinct().Count(), plan.Sections.Count);

            var front = plan.Views.Single(v => v.Role == "Front");
            Assert.Contains(front.Dimensions, d => d.Tier == "A" && d.Axis == Axis.X && d.Reference == ReferenceKind.Face);
            var overall = front.Dimensions.First(d => d.Tier == "A" && d.Axis == Axis.X);
            Assert.Equal(DimensionGeometry.RoundMm(beam.Length), Math.Abs(overall.Points.Last().X - overall.Points.First().X), 1);
        }

        [Fact]
        public void Planner_N3_KeepsScale10AndShortensOnA2()
        {
            var beam = Load("n3.json");
            var plan = DrawingPlanner.PlanBeam(beam, RulesFor(beam));

            Assert.Equal("1:10", plan.Scale.Label);
            Assert.Equal("A2", plan.SheetFormat);
            Assert.True(plan.ShorteningApplied);
            Assert.True(plan.Shortening.Applied);
            Assert.True(plan.Shortening.CutParts);
            Assert.False(plan.Shortening.SkewParts);
            Assert.Equal(1.0, plan.Shortening.Offset);
            Assert.Equal("BothDirections", plan.Shortening.CutPartType);
            Assert.True(plan.Shortening.RemovedLength > 0);

            var sections = plan.Views.Where(v => v.Role == "Section").ToList();
            Assert.NotEmpty(sections);
            Assert.All(sections, v => Assert.False(v.Shortening.Applied));
        }

        [Fact]
        public void Planner_P4_KeepsScale10WithoutShorteningWhenViewFits()
        {
            var beam = Load("p4.json");
            var plan = DrawingPlanner.PlanBeam(beam, RulesFor(beam));

            Assert.Equal("1:10", plan.Scale.Label);
            Assert.Equal(beam.SheetFormat, plan.SheetFormat);
            Assert.False(plan.ShorteningApplied);
            Assert.NotNull(plan.Shortening);
            Assert.False(plan.Shortening.Applied);
            Assert.False(plan.Shortening.CutParts);
        }

        [Fact]
        public void Planner_G9_KeepsScale10AndShortensWhenTablesLeaveTooLittleWidth()
        {
            var beam = Load("g9.json");
            var plan = DrawingPlanner.PlanBeam(beam, RulesFor(beam));

            Assert.Equal("1:10", plan.Scale.Label);
            Assert.Equal("A3", plan.SheetFormat);
            Assert.True(plan.ShorteningApplied);
            Assert.True(plan.Shortening.Applied);
            Assert.True(plan.Shortening.CutParts);
        }

        [Fact]
        public void Planner_N3_StepsUpSheetWhenStartedOnA4AndHeightOrWidthCannotFit()
        {
            var beam = Load("n3.json");
            var rules = RulesFor(beam);
            rules.SheetFormat = "A4";

            var plan = DrawingPlanner.PlanBeam(beam, rules);

            Assert.Equal("1:10", plan.Scale.Label);
            Assert.Contains(plan.SheetFormat, new[] { "A4", "A3", "A2", "A1", "A0" });
            if (plan.SheetFormat == "A4")
                Assert.True(plan.ShorteningApplied);
            else
                Assert.Contains(plan.SheetFormat, new[] { "A3", "A2", "A1", "A0" });
        }

        [Fact]
        public void Planner_P4_DeduplicatesIdenticalGuardRibSections()
        {
            var beam = Load("p4.json");
            var guardStations = beam.Parts
                .Where(p => p.Position == "1561")
                .Select(p => p.Bounds.CenterX)
                .OrderBy(x => x)
                .ToList();
            Assert.Equal(4, guardStations.Count);

            var plan = DrawingPlanner.PlanBeam(beam, RulesFor(beam));
            var guardSections = plan.Sections
                .Where(s => (s.Signature ?? string.Empty).IndexOf("1561:PL4", StringComparison.Ordinal) >= 0
                    && (s.Signature ?? string.Empty).IndexOf("H:2x14", StringComparison.Ordinal) >= 0)
                .ToList();

            Assert.Single(guardSections);
            Assert.Contains(plan.Views, v =>
                v.Role == "Section" &&
                v.Sections.Any(s => s.Signature == guardSections[0].Signature) &&
                v.HoleMarks.Any(m => m.Text == "2 отв. Ø14"));
            Assert.True(plan.Sections.Count < guardStations.Count + beam.Parts.Count(p => !p.IsMain));
        }

        [Fact]
        public void Planner_G9_DimensionsOverallAssemblyLengthIncludingOverhangs()
        {
            var beam = Load("g9.json");
            var plan = DrawingPlanner.PlanBeam(beam, RulesFor(beam));
            var front = plan.Views.Single(v => v.Role == "Front");
            var overall = front.Dimensions.First(d => d.Tier == "A" && d.Axis == Axis.X);

            Assert.Equal(2992, Math.Abs(overall.Points.Last().X - overall.Points.First().X), 1);
            Assert.NotEqual(2952, Math.Abs(overall.Points.Last().X - overall.Points.First().X), 1);

            var section = plan.Views.First(v => v.Role == "Section");
            Assert.Contains(section.Dimensions, d => d.Tier == "A" && d.Axis == Axis.X && Nearly(Span(d), 76));
        }

        [Fact]
        public void Planner_N3_HoleMarksUseHoleDiameterFromBoltArray()
        {
            var beam = Load("n3.json");
            var plan = DrawingPlanner.PlanBeam(beam, RulesFor(beam));

            Assert.Contains(plan.HoleMarks, m => m.Text == "3 отв. Ø14");
            Assert.Contains(plan.HoleMarks, m => m.Text == "2 отв. Ø14");
            Assert.Contains(plan.HoleMarks, m => m.Text == "1 отв. Ø14");
            Assert.Equal(beam.Bolts.Count, plan.HoleMarks.Count);
            Assert.All(plan.HoleMarks, m => Assert.Contains(beam.Bolts, b => b.Id == m.BoltId));
        }

        [Fact]
        public void Planner_DoesNotEmitOrdinateDimensionsEvenThoughLegacyDrawingsUsedThem()
        {
            foreach (var file in new[] { "n3.json", "p4.json", "g9.json" })
            {
                var plan = DrawingPlanner.PlanBeam(Load(file), RulesFor(Load(file)));
                Assert.All(plan.Dimensions, d => Assert.Equal(DimensionStyle.Chain, d.Style));
                Assert.DoesNotContain(plan.Dimensions, d => d.Points.Count > 2 && IsRunningFromZero(d));
            }
        }

        private static bool IsRunningFromZero(DimensionRow row)
        {
            if (row.Points == null || row.Points.Count < 3)
                return false;
            if (row.Axis != Axis.X)
                return false;
            return Math.Abs(row.Points[0].X) < 1e-6 && row.Kind == "ABS";
        }

        private static DrawingRules RulesFor(BeamAssembly beam)
        {
            var rules = DrawingRules.DefaultBeamV1();
            rules.SheetFormat = string.IsNullOrWhiteSpace(beam.SheetFormat) ? "A3" : beam.SheetFormat;
            rules.Landscape = true;
            return rules;
        }

        private static BeamAssembly Load(string file)
        {
            var path = Path.Combine("Fixtures", "12KM2", file);
            Assert.True(File.Exists(path), "Fixture " + file + " must be copied to output.");
            return Km2ExportLoader.LoadBeam(path);
        }

        private static bool IsOrdered(DimensionRow row)
        {
            for (int i = 1; i < row.Points.Count; i++)
            {
                double prev = row.Axis == Axis.X ? row.Points[i - 1].X : row.Points[i - 1].Y;
                double cur = row.Axis == Axis.X ? row.Points[i].X : row.Points[i].Y;
                if (cur + 1e-9 < prev)
                    return false;
            }
            return true;
        }

        private static double Span(DimensionRow row)
        {
            if (row.Axis == Axis.X)
                return Math.Abs(row.Points.Last().X - row.Points.First().X);
            return Math.Abs(row.Points.Last().Y - row.Points.First().Y);
        }

        private static bool Nearly(double a, double b)
        {
            return Math.Abs(a - b) < 1.5;
        }
    }

    internal static class Km2BeamAssertExtensions
    {
        public static IEnumerable<int> MainPartPositionsOrIds(this BeamAssembly beam)
        {
            if (beam.MainParts == null)
                yield break;
            foreach (var part in beam.MainParts)
            {
                if (part != null)
                    yield return part.Id;
            }
        }
    }
}
