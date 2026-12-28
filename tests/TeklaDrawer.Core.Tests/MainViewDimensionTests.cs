using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace TeklaDrawer.Core.Tests
{
    public sealed class MainViewDimensionTests
    {
        [Fact]
        public void N1_UsesSolidLengthAndProfileHeightWithoutRibChainOrWebHoles()
        {
            var plan = new DrawingPlanner().PlanBeam(N1Beam());
            var front = plan.Views.Single(v => v.Role == "Front");

            Assert.Equal(4340, Span(front, "A", Axis.X), 1);
            Assert.Equal(390, Span(front, "A", Axis.Y), 1);
            Assert.DoesNotContain(front.Dimensions, d => d.Tier == "B");
            Assert.DoesNotContain(front.Dimensions, d => d.Tier == "C" && d.Axis == Axis.X);
            Assert.Empty(front.HoleMarks);
            AssertIntegerDimensions(front);
        }

        [Fact]
        public void N4_RoundsOverallLengthAndOmitsRibChain()
        {
            var plan = new DrawingPlanner().PlanBeam(N4Beam());
            var front = plan.Views.Single(v => v.Role == "Front");

            Assert.Equal(9570, Span(front, "A", Axis.X), 1);
            Assert.Equal(390, Span(front, "A", Axis.Y), 1);
            Assert.DoesNotContain(front.Dimensions, d => d.Tier == "B");
            Assert.DoesNotContain(front.Dimensions, d => d.Tier == "C" && d.Axis == Axis.X);
            Assert.Empty(front.HoleMarks);
            AssertIntegerDimensions(front);
        }

        [Fact]
        public void N7_UsesAssemblySolidLengthWebHoleChainAndSingleVerticalPattern()
        {
            var plan = new DrawingPlanner().PlanBeam(N7Beam());
            var front = plan.Views.Single(v => v.Role == "Front");

            Assert.Equal(5990, Span(front, "A", Axis.X), 1);
            Assert.Equal(390, Span(front, "A", Axis.Y), 1);
            Assert.Equal(new[] { 20.0, 50.0, 5850.0, 50.0, 20.0 }, Steps(front, "B", Axis.X));
            Assert.Equal(2, front.HoleMarks.Count);
            Assert.All(front.HoleMarks, m => Assert.Equal("3 отв. Ø14", m.Text));
            Assert.DoesNotContain(front.Dimensions, d => d.Tier == "C" && d.Axis == Axis.X);

            var vertical = front.Dimensions.Where(d => d.Axis == Axis.Y && d.Tier == "C").ToList();
            Assert.Single(vertical);
            Assert.Equal(new[] { 110.0, 85.0, 85.0, 110.0 }, StepsOf(vertical[0]));
            Assert.Equal(5990, Steps(front, "B", Axis.X).Sum());
            AssertIntegerDimensions(front);
        }

        [Fact]
        public void FrontView_IgnoresFlangeObliqueAndOutOfProfileHoles()
        {
            var beam = N1Beam();
            beam.Bolts.Add(Bolt(11, 2000, 100, 0, 1, 0, true, 2));
            beam.Bolts.Add(Bolt(12, 2100, 100, 0.7, 0, 0.7, true, 1));
            beam.Bolts.Add(Bolt(13, 2200, 450, 0, 0, 1, true, 1));
            beam.Front.Bolts = beam.Bolts;

            var front = new DrawingPlanner().PlanBeam(beam).Views.Single(v => v.Role == "Front");
            Assert.Empty(front.HoleMarks);
            Assert.DoesNotContain(front.Dimensions, d => d.Tier == "B");
            Assert.DoesNotContain(front.Dimensions, d => d.Axis == Axis.Y && d.Tier == "C");
        }

        [Fact]
        public void UniqueSorted_KeepsFeaturesHalfMillimetreApart()
        {
            var values = DimensionGeometry.UniqueSorted(new[] { 10.0, 10.4, 10.6, 11.2 }, 0.5);
            Assert.Equal(new[] { 10.0, 10.6, 11.2 }, values);
        }

        [Fact]
        public void SlopedBeamLocalBounds_UseSolidLengthAlongLocalX()
        {
            var beam = N1Beam();
            beam.Length = 4350;
            beam.Front.Bounds = new Bounds2(0, 0, 4350, 420);

            var front = new DrawingPlanner().PlanBeam(beam).Views.Single(v => v.Role == "Front");
            Assert.Equal(4340, Span(front, "A", Axis.X), 1);
            Assert.NotEqual(4350, Span(front, "A", Axis.X), 1);
        }

        [Fact]
        public void DifferentLeftAndRightHolePatterns_GetSeparateVerticalChains()
        {
            var beam = N1Beam();
            beam.Bolts.Clear();
            beam.Bolts.Add(WebHoles(301, 80));
            var right = WebHoles(302, 4260);
            right.Centers.Clear();
            right.Centers.Add(new XY(4260, 140));
            right.Centers.Add(new XY(4260, 250));
            right.Count = 2;
            beam.Bolts.Add(right);
            beam.Front.Bolts = beam.Bolts;

            var front = new DrawingPlanner().PlanBeam(beam).Views.Single(v => v.Role == "Front");
            var vertical = front.Dimensions.Where(d => d.Axis == Axis.Y && d.Tier == "C").ToList();
            Assert.Equal(2, vertical.Count);
            Assert.Contains(vertical, d => StepsOf(d).SequenceEqual(new[] { 110.0, 85.0, 85.0, 110.0 }));
            Assert.Contains(vertical, d => StepsOf(d).SequenceEqual(new[] { 140.0, 110.0, 140.0 }));
        }

        [Fact]
        public void NonWebBolts_DoNotCreateHoleSections()
        {
            var plan = new DrawingPlanner().PlanBeam(N1Beam());
            Assert.DoesNotContain(plan.Sections, s => s.Reason == "Отверстия");
        }

        [Fact]
        public void FrontBounds_AreNotUsedWhenExternalBoltsInflateTheViewBox()
        {
            var beam = N1Beam();
            beam.Front.Bounds = new Bounds2(-200, -80, 4600, 500);
            var plan = new DrawingPlanner().PlanBeam(beam);
            var front = plan.Views.Single(v => v.Role == "Front");
            Assert.Equal(4340, Span(front, "A", Axis.X), 1);
            Assert.All(plan.Sections, s => Assert.InRange(s.Position, 0, 4340));
        }

        [Fact]
        public void RotatedAngleWebHoles_UseFrontViewNormal()
        {
            var beam = N1Beam();
            beam.Bolts.Clear();
            var web = Bolt(401, 2000, 195, 0, 1, 0, true, 1);
            web.FrontNormal = 1;
            web.FrontNormalKnown = true;
            var flange = Bolt(402, 2100, 40, 0, 0, 1, true, 1);
            flange.FrontNormal = 0;
            flange.FrontNormalKnown = true;
            beam.Bolts.Add(web);
            beam.Bolts.Add(flange);
            beam.Front.Bolts = beam.Bolts;

            var front = new DrawingPlanner().PlanBeam(beam).Views.Single(v => v.Role == "Front");
            Assert.Single(front.HoleMarks);
            Assert.Equal(401, front.HoleMarks[0].BoltId);
            Assert.Contains(front.Dimensions, d => d.Tier == "B");
        }

        [Fact]
        public void RoundedChainSteps_SumToRoundedOverallLength()
        {
            var beam = N4Beam();
            beam.Bolts.Add(WebHoles(501, 100.4));
            beam.Front.Bolts = beam.Bolts;
            var front = new DrawingPlanner().PlanBeam(beam).Views.Single(v => v.Role == "Front");
            double overall = Span(front, "A", Axis.X);
            Assert.Equal(9570, overall, 1);
            Assert.Equal(overall, Steps(front, "B", Axis.X).Sum());
            AssertIntegerDimensions(front);
        }

        [Theory]
        [InlineData(-191.5, 191.5, 383)]
        [InlineData(-37.5, 37.5, 75)]
        public void SymmetricHalfMillimetreHeight_KeepsRoundedSpan(double bottom, double top, double expected)
        {
            var beam = BaseBeam("half-mm", 1000, top - bottom, 75);
            beam.Parts[0].Bounds = new Bounds2(0, bottom, 1000, top);
            Finish(beam);

            var front = new DrawingPlanner().PlanBeam(beam).Views.Single(v => v.Role == "Front");
            Assert.Equal(expected, Span(front, "A", Axis.Y), 1);
            Assert.NotEqual(expected + 1, Span(front, "A", Axis.Y), 1);
            AssertIntegerDimensions(front);
        }

        [Fact]
        public void ShiftedFractionalLength_RoundsTheSpanNotBothEndsOutward()
        {
            var beam = BaseBeam("в-5", 3294.31, 200, 100);
            beam.Parts[0].Bounds = new Bounds2(12.4, 0, 3306.71, 200);
            Finish(beam);

            var front = new DrawingPlanner().PlanBeam(beam).Views.Single(v => v.Role == "Front");
            Assert.Equal(3294, Span(front, "A", Axis.X), 1);
            Assert.Equal(9570, Span(new DrawingPlanner().PlanBeam(N4Beam()).Views.Single(v => v.Role == "Front"), "A", Axis.X), 1);
            AssertIntegerDimensions(front);
        }

        [Fact]
        public void V16_TierB_TiesWebHolesToMainProfileEndsInsideProtrudingPlates()
        {
            var front = new DrawingPlanner().PlanBeam(V16Beam(5, 25, 5975, 5995, 75, 5925)).Views.Single(v => v.Role == "Front");
            Assert.Equal(new[] { 20.0, 50.0, 5850.0, 50.0, 20.0 }, Steps(front, "B", Axis.X));
            Assert.Equal(5990, Steps(front, "B", Axis.X).Sum());
            Assert.Equal(5990, Span(front, "A", Axis.X), 1);
        }

        [Fact]
        public void TierB_AddsOnlyTheProtrudingMainProfileEnd()
        {
            var front = new DrawingPlanner().PlanBeam(V16Beam(5, 25, 5995, 5995, 75, 5925)).Views.Single(v => v.Role == "Front");
            Assert.Equal(new[] { 20.0, 50.0, 5850.0, 70.0 }, Steps(front, "B", Axis.X));
            Assert.Equal(5990, Steps(front, "B", Axis.X).Sum());
        }

        [Fact]
        public void TierB_FlushMainProfile_DoesNotAddExtraStations()
        {
            var front = new DrawingPlanner().PlanBeam(V16Beam(5, 5, 5995, 5995, 75, 5925)).Views.Single(v => v.Role == "Front");
            Assert.Equal(new[] { 70.0, 5850.0, 70.0 }, Steps(front, "B", Axis.X));
            Assert.Equal(5990, Steps(front, "B", Axis.X).Sum());
        }

        [Fact]
        public void TierB_FractionalOverhang_RoundsToIntegerStepsWithoutDuplicates()
        {
            var front = new DrawingPlanner().PlanBeam(V16Beam(5, 24.8, 4275.2, 4295, 75, 4225)).Views.Single(v => v.Role == "Front");
            var steps = Steps(front, "B", Axis.X);
            Assert.All(steps, step => Assert.Equal(Math.Round(step, MidpointRounding.AwayFromZero), step));
            Assert.DoesNotContain(0.0, steps);
            Assert.Equal(4290, steps.Sum());
            Assert.Equal(4290, Span(front, "A", Axis.X), 1);
            Assert.Equal(6, front.Dimensions.Single(d => d.Tier == "B" && d.Axis == Axis.X).Points.Count);
        }

        [Fact]
        public void DistinctHolePatternsOnTheSameHalf_GetSteppedVerticalOffsets()
        {
            var beam = N1Beam();
            beam.Bolts.Clear();
            beam.Bolts.Add(WebHoles(601, 80));
            var second = WebHoles(602, 200);
            second.Centers.Clear();
            second.Centers.Add(new XY(200, 140));
            second.Centers.Add(new XY(200, 250));
            second.Count = 2;
            var third = WebHoles(603, 320);
            third.Centers.Clear();
            third.Centers.Add(new XY(320, 100));
            third.Centers.Add(new XY(320, 290));
            third.Count = 2;
            beam.Bolts.Add(second);
            beam.Bolts.Add(third);
            beam.Front.Bolts = beam.Bolts;

            var front = new DrawingPlanner().PlanBeam(beam).Views.Single(v => v.Role == "Front");
            var offsets = front.Dimensions
                .Where(d => d.Axis == Axis.Y && d.Tier == "C")
                .Select(d => d.Offset)
                .OrderBy(o => o)
                .ToArray();
            Assert.Equal(new[] { -32.0, -22.0, -12.0 }, offsets);
        }

        [Fact]
        public void RoundStations_CollapsesAdjacentValuesThatRoundToTheSameInteger()
        {
            var collapsed = DimensionGeometry.RoundStations(new[] { 9.6, 10.0, 18.2 });
            Assert.Equal(new[] { 10.0, 19.0 }, collapsed);
            Assert.DoesNotContain(0.0, StepsOfStations(collapsed));

            var nearby = DimensionGeometry.RoundStations(new[] { 9.6, 10.4, 18.2 });
            Assert.Equal(nearby.Distinct().Count(), nearby.Count);
            Assert.DoesNotContain(0.0, StepsOfStations(nearby));
        }

        private static BeamAssembly N1Beam()
        {
            var beam = BaseBeam("н-1", 4340, 390, 300);
            beam.Parts.Add(Plate(20, "PL10", new Bounds2(200, -10, 1800, 0)));
            beam.Parts.Add(Rib(31, 150));
            beam.Parts.Add(Rib(32, 3550));
            beam.Parts.Add(Rib(33, 4240));
            beam.Bolts.Add(Bolt(211607845, 1345, 120, 1, 0, 0, true, 2));
            return Finish(beam);
        }

        private static BeamAssembly N4Beam()
        {
            var beam = BaseBeam("н-4", 9569.5, 390, 300);
            beam.Parts[0].Bounds = new Bounds2(10, 0, 9579.5, 390);
            beam.Parts.Add(Rib(51, 200));
            beam.Parts.Add(Rib(52, 4800));
            beam.Parts.Add(Rib(53, 9400));
            return Finish(beam);
        }

        private static BeamAssembly V16Beam(
            double left,
            double mainLeft,
            double mainRight,
            double right,
            double leftHole,
            double rightHole)
        {
            var beam = BaseBeam("в-16", mainRight - mainLeft, 390, 300);
            beam.Parts[0].Bounds = new Bounds2(mainLeft, 0, mainRight, 390);
            if (mainLeft > left)
                beam.Parts.Add(Plate(40, "PL10", new Bounds2(left, 0, mainLeft, 390)));
            if (right > mainRight)
                beam.Parts.Add(Plate(41, "PL10", new Bounds2(mainRight, 0, right, 390)));
            beam.Bolts.Add(WebHoles(201, leftHole));
            beam.Bolts.Add(WebHoles(202, rightHole));
            return Finish(beam);
        }

        private static BeamAssembly N7Beam()
        {
            var beam = BaseBeam("н-7", 5950, 390, 300);
            beam.Parts[0].Bounds = new Bounds2(25, 0, 5975, 390);
            beam.Parts.Add(Plate(40, "PL20", new Bounds2(5, 0, 25, 390)));
            beam.Parts.Add(Plate(41, "PL20", new Bounds2(5975, 0, 5995, 390)));
            foreach (var x in new[] { 602.0, 1452, 2302, 2550, 2802, 3802, 4802 })
                beam.Parts.Add(Rib(100 + (int)x, x));

            beam.Bolts.Add(WebHoles(201, 75));
            beam.Bolts.Add(WebHoles(202, 5925));
            beam.Bolts.Add(Bolt(203, 40, 80, 1, 0, 0, true, 2));
            beam.Bolts.Add(Bolt(204, 1200, 60, 1, 0, 0, true, 1));
            beam.Bolts.Add(Bolt(205, 3000, 40, 1, 0, 0, true, 2));
            return Finish(beam);
        }

        private static BeamAssembly BaseBeam(string mark, double length, double height, double flange)
        {
            var beam = new BeamAssembly
            {
                Mark = mark,
                Profile = "I40H2_57837_2017",
                Length = length + 10,
                Height = height,
                FlangeWidth = flange,
                SheetFormat = "A2"
            };
            var main = new PartInfo
            {
                Id = 1,
                Position = mark,
                Profile = beam.Profile,
                IsMain = true,
                Bounds = new Bounds2(0, 0, length, height),
                Side = WebSide.Center,
                Role = "Main"
            };
            beam.MainParts.Add(main);
            beam.Parts.Add(main);
            return beam;
        }

        private static BeamAssembly Finish(BeamAssembly beam)
        {
            var view = new ViewGeometry
            {
                Bounds = AssemblyBounds(beam),
                MainPartId = 1,
                ViewRole = "Front"
            };
            view.MainPartIds.Add(1);
            view.Parts.AddRange(beam.Parts);
            view.Bolts.AddRange(beam.Bolts);
            beam.Front = view;
            beam.Longitudinal = view;
            beam.Length = view.Bounds.Width;
            return beam;
        }

        private static Bounds2 AssemblyBounds(BeamAssembly beam)
        {
            double minX = beam.Parts.Min(p => p.Bounds.Left);
            double minY = beam.Parts.Min(p => p.Bounds.Bottom);
            double maxX = beam.Parts.Max(p => p.Bounds.Right);
            double maxY = beam.Parts.Max(p => p.Bounds.Top);
            return new Bounds2(minX, minY, maxX, maxY);
        }

        private static PartInfo Rib(int id, double axis)
        {
            return new PartInfo
            {
                Id = id,
                Name = "Ребро",
                Profile = "PL8",
                IsRib = true,
                IsPlate = true,
                Bounds = new Bounds2(axis - 4, 16, axis + 4, 374),
                Side = WebSide.Near,
                Role = "Rib"
            };
        }

        private static PartInfo Plate(int id, string profile, Bounds2 bounds)
        {
            return new PartInfo
            {
                Id = id,
                Name = "Пластина",
                Profile = profile,
                IsPlate = true,
                Bounds = bounds,
                Role = "Plate"
            };
        }

        private static BoltInfo WebHoles(int id, double x)
        {
            var bolt = Bolt(id, x, 110, 0, 0, 1, true, 3);
            bolt.Centers.Clear();
            bolt.Centers.Add(new XY(x, 110));
            bolt.Centers.Add(new XY(x, 195));
            bolt.Centers.Add(new XY(x, 280));
            bolt.Count = 3;
            return bolt;
        }

        private static BoltInfo Bolt(int id, double x, double y, double nx, double ny, double nz, bool main, int count)
        {
            var bolt = new BoltInfo
            {
                Id = id,
                Diameter = 14,
                HoleDiameter = 14,
                Count = count,
                NormalX = nx,
                NormalY = ny,
                NormalZ = nz,
                NormalKnown = true,
                IsMainPartBolt = main
            };
            for (int i = 0; i < count; i++)
                bolt.Centers.Add(new XY(x, y));
            return bolt;
        }

        private static double Span(ViewPlan view, string tier, Axis axis)
        {
            return SpanOf(view.Dimensions.First(d => d.Tier == tier && d.Axis == axis));
        }

        private static double SpanOf(DimensionRow row)
        {
            return row.Axis == Axis.X
                ? Math.Abs(row.Points.Last().X - row.Points.First().X)
                : Math.Abs(row.Points.Last().Y - row.Points.First().Y);
        }

        private static double[] Steps(ViewPlan view, string tier, Axis axis)
        {
            return StepsOf(view.Dimensions.Single(d => d.Tier == tier && d.Axis == axis));
        }

        private static double[] StepsOf(DimensionRow row)
        {
            var ordered = DimensionGeometry.OrderAlongAxis(row.Points, row.Axis);
            var steps = new List<double>();
            for (int i = 0; i < ordered.Count - 1; i++)
            {
                double a = row.Axis == Axis.X ? ordered[i].X : ordered[i].Y;
                double b = row.Axis == Axis.X ? ordered[i + 1].X : ordered[i + 1].Y;
                steps.Add(Math.Round(Math.Abs(b - a), 3));
            }
            return steps.ToArray();
        }

        private static double[] StepsOfStations(IList<double> stations)
        {
            var steps = new List<double>();
            for (int i = 0; i < stations.Count - 1; i++)
                steps.Add(stations[i + 1] - stations[i]);
            return steps.ToArray();
        }

        private static void AssertIntegerDimensions(ViewPlan view)
        {
            foreach (var row in view.Dimensions)
            {
                foreach (var point in row.Points)
                {
                    Assert.Equal(Math.Round(point.X, MidpointRounding.AwayFromZero), point.X);
                    Assert.Equal(Math.Round(point.Y, MidpointRounding.AwayFromZero), point.Y);
                }
            }
        }
    }
}
