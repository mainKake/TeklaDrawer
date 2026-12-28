using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace TeklaDrawer.Core.Tests
{
    public sealed class V16DimensionTests
    {
        [Fact]
        public void V16_KeepsMainViewRulesAndUsesRealFlangeWidth()
        {
            var beam = V16Beam();
            var plan = new DrawingPlanner().PlanBeam(beam);
            var front = plan.Views.Single(v => v.Role == "Front");

            Assert.Equal(299, beam.FlangeWidth, 1);
            Assert.Equal(383, beam.Height, 1);
            Assert.Equal(5990, Span(front, "A", Axis.X), 1);
            Assert.Equal(383, Span(front, "A", Axis.Y), 1);
            Assert.Equal(new[] { 20.0, 50.0, 5850.0, 50.0, 20.0 }, Steps(front, "B", Axis.X));
            Assert.DoesNotContain(front.Dimensions, d => d.Tier == "C" && d.Axis == Axis.X);
        }

        [Fact]
        public void V16_PlacesFourCrossSectionsThroughHolePlanes()
        {
            var plan = new DrawingPlanner().PlanBeam(V16Beam());
            var sections = plan.Sections.OrderBy(s => s.Position).ToList();

            Assert.Equal(4, sections.Count);
            Assert.DoesNotContain(sections, s => s.Reason == "Торец");
            Assert.Equal(new[] { "2-2", "3-3", "4-4", "5-5" }, plan.Views.Where(v => v.Role == "Section").Select(v => v.Title).ToArray());
            Assert.InRange(sections[0].Position, 74.5, 75.5);
            Assert.InRange(sections[1].Position, 540.4, 541.0);
            Assert.InRange(sections[2].Position, 746.0, 747.0);
            Assert.InRange(sections[3].Position, 1954.0, 1955.0);
        }

        [Fact]
        public void V16_LongitudinalChainsStayOnOneWebSideAndSumToOverall()
        {
            var plan = new DrawingPlanner().PlanBeam(V16Beam());
            var longitudinal = plan.Views.Single(v => v.Role == "Longitudinal");

            Assert.Equal(5990, Span(longitudinal, "A", Axis.X), 1);
            Assert.Equal(new[] { 20.0, 5950.0, 20.0 }, Steps(longitudinal, "A", Axis.X));
            Assert.Equal(299, Span(longitudinal, "A", Axis.Y), 1);

            var plusZ = longitudinal.Dimensions.Single(d => d.Tier == "C" && d.Side == WebSide.Near);
            var minusZ = longitudinal.Dimensions.Single(d => d.Tier == "C" && d.Side == WebSide.Far);
            Assert.Equal(new[] { 20.0, 105.0, 615.0, 1000.0, 1000.0, 1000.0, 1000.0, 1000.0, 125.0, 105.0, 20.0 }, StepsOf(plusZ));
            Assert.Equal(new[] { 20.0, 520.0, 1405.0, 2100.0, 805.0, 1120.0, 20.0 }, StepsOf(minusZ));
            Assert.Equal(5990, StepsOf(plusZ).Sum());
            Assert.Equal(5990, StepsOf(minusZ).Sum());
            Assert.Empty(longitudinal.HoleMarks);
        }

        [Fact]
        public void V16_CrossSectionsKeepHoleChainsAndProfileTies()
        {
            var plan = new DrawingPlanner().PlanBeam(V16Beam());
            var sections = plan.Views.Where(v => v.Role == "Section").OrderBy(v => v.Title).ToList();

            AssertSection(sections[0], new[] { 107.0, 85.0, 85.0, 106.0 }, null, "3 отв. Ø14");
            AssertSection(sections[1], new[] { 107.0, 85.0, 85.0, 106.0 }, new[] { 75.0 }, "3 отв. Ø14");
            AssertSection(sections[2], new[] { 291.0, 50.0, 42.0 }, new[] { 185.0 }, "2 отв. Ø14");
            AssertSection(sections[3], new[] { 303.0, 80.0 }, new[] { 75.0 }, "1 отв. Ø14");
            Assert.All(sections, v => Assert.Equal(299, Span(v, "A", Axis.X), 1));
            Assert.All(sections, v => Assert.Equal(383, Span(v, "A", Axis.Y), 1));
            Assert.All(sections, v => Assert.DoesNotContain(v.Dimensions, d => d.Tier == "C" && d.Axis == Axis.X && d.Points.Count > 2));
        }

        [Fact]
        public void ChannelSection_TiesHolesToTheHeel()
        {
            var beam = ChannelWithHole();
            var plan = new DrawingPlanner().PlanBeam(beam);
            var section = plan.Views.First(v => v.Role == "Section" && v.HoleMarks.Count > 0);
            var tie = section.Dimensions.Single(d => d.Tier == "C" && d.Axis == Axis.X);
            Assert.Equal(0, tie.Points.Min(p => p.X), 1);
            Assert.Equal(40, SpanOf(tie), 1);
            Assert.Equal(76, Span(section, "A", Axis.X), 1);
        }

        [Fact]
        public void V16_FitsSheetAtScale10WithoutLayoutWarning()
        {
            var plan = new DrawingPlanner().PlanBeam(V16Beam());
            Assert.Equal("1:10", plan.Scale.Label);
            Assert.Contains(plan.SheetFormat, new[] { "A3", "A2", "A1", "A0" });
            Assert.True(plan.ViewsInsideFreeArea);
            Assert.DoesNotContain(plan.Warnings, w => (w ?? string.Empty).IndexOf("не поместилась", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        [Fact]
        public void ChannelWebHoleNearHeel_DoesNotEmitThreeMillimetreTie()
        {
            var beam = ChannelWithHole();
            beam.Longitudinal.Parts[0].Bounds = new Bounds2(0, -32, 1200, 44);
            beam.Longitudinal.Bounds = new Bounds2(0, -32, 1200, 44);
            beam.Longitudinal.Bolts[0].Centers[0] = new XY(200, -29);
            var plan = new DrawingPlanner().PlanBeam(beam);
            var section = plan.Views.First(v => v.Role == "Section" && v.HoleMarks.Count > 0);
            Assert.DoesNotContain(section.Dimensions, d => d.Tier == "C" && d.Axis == Axis.X);
        }

        [Fact]
        public void BottomPlate_DoesNotShiftSectionHoleStations()
        {
            var beam = N1WithBottomPlate();
            var plan = new DrawingPlanner().PlanBeam(beam);
            var section = plan.Views.First(v => v.Role == "Section" && v.HoleMarks.Count > 0);
            var vertical = section.Dimensions.Single(d => d.Tier == "C" && d.Axis == Axis.Y);
            Assert.Equal(390, vertical.Points.Max(p => p.Y) - vertical.Points.Min(p => p.Y), 1);
            Assert.Contains(vertical.Points, p => Math.Abs(p.Y - 110) < 1.5);
        }

        [Fact]
        public void RotatedProfile_UsesLongitudinalViewNormalForFlangeMarks()
        {
            var beam = V16Beam();
            var flange = new BoltInfo
            {
                Id = 301,
                Diameter = 14,
                HoleDiameter = 14,
                Count = 1,
                NormalY = 0,
                NormalZ = 1,
                NormalKnown = true,
                IsMainPartBolt = true
            };
            flange.Centers.Add(new XY(3000, 40));
            beam.Bolts.Add(flange);
            beam.Front.Bolts.Add(flange);
            var longitudinal = new BoltInfo { Id = 301, FrontNormal = 1, FrontNormalKnown = true, IsMainPartBolt = true, Count = 1 };
            longitudinal.Centers.Add(new XY(3000, 80));
            beam.Longitudinal.Bolts.Add(longitudinal);

            var plan = new DrawingPlanner().PlanBeam(beam);
            var view = plan.Views.Single(v => v.Role == "Longitudinal");
            Assert.Contains(view.HoleMarks, m => m.BoltId == 301);
            Assert.DoesNotContain(view.HoleMarks, m => m.BoltId == 201);
        }

        [Fact]
        public void CyrillicChannelAndAngleProfiles_AreRecognized()
        {
            var channel = ChannelWithHole();
            channel.Profile = "Ш20";
            channel.MainParts[0].Profile = "Ш20";
            var channelPlan = new DrawingPlanner().PlanBeam(channel);
            var channelSection = channelPlan.Views.First(v => v.Role == "Section");
            Assert.Equal(0, channelSection.Dimensions.First(d => d.Tier == "A" && d.Axis == Axis.X).Points.Min(p => p.X), 1);

            var angle = V16Beam();
            angle.Profile = "У125X9";
            var anglePlan = new DrawingPlanner().PlanBeam(angle);
            Assert.Contains(anglePlan.Sections, s => Math.Abs(s.Position - 540.75) < 0.4);
        }

        [Fact]
        public void FitOnLargerSheet_PreservesCustomRules()
        {
            var rules = DrawingRules.DefaultBeamV1();
            rules.SheetFormat = "A3";
            rules.IncludeHoleMarks = false;
            rules.DimensionReserveMm = 90;
            rules.PreferredScaleDenominator = 10;
            var plan = DrawingPlanner.PlanBeam(V16Beam(), rules);
            Assert.False(rules.IncludeHoleMarks);
            Assert.Equal(90, rules.DimensionReserveMm);
            Assert.Empty(plan.HoleMarks);
            Assert.True(plan.ViewsInsideFreeArea);
        }

        [Fact]
        public void FromView_DoesNotTreatFrontHeightAsFlangeWidth()
        {
            var view = V16Beam().Front;
            var beam = BeamAssembly.FromView(view);
            Assert.Equal(0, beam.FlangeWidth);
            Assert.NotEqual(beam.Height, beam.FlangeWidth);
        }

        private static void AssertSection(ViewPlan section, double[] vertical, double[] horizontal, string mark)
        {
            var y = section.Dimensions.Single(d => d.Tier == "C" && d.Axis == Axis.Y);
            Assert.Equal(vertical, StepsOf(y));
            Assert.Equal(383, StepsOf(y).Sum());
            if (horizontal == null)
                Assert.DoesNotContain(section.Dimensions, d => d.Tier == "C" && d.Axis == Axis.X);
            else
                Assert.Equal(horizontal, StepsOf(section.Dimensions.Single(d => d.Tier == "C" && d.Axis == Axis.X)));
            Assert.Contains(section.HoleMarks, m => m.Text == mark);
        }

        private static BeamAssembly V16Beam()
        {
            var beam = new BeamAssembly
            {
                Mark = "в-16",
                Profile = "I40H1_57837_2017",
                Length = 5990,
                Height = 383,
                FlangeWidth = 299,
                SheetFormat = "A3"
            };

            var main = Part(1, "в-16", "I40H1_57837_2017", new Bounds2(25, -191.5, 5975, 191.5), true, false, false, WebSide.Center);
            beam.MainParts.Add(main);
            beam.Parts.Add(main);
            beam.Parts.Add(Part(1245, "1245", "PL10", new Bounds2(5, -191.5, 130, 191.5), false, false, true, WebSide.Unknown));
            beam.Parts.Add(Part(1246, "1246", "PL10", new Bounds2(5870, -191.5, 5995, 191.5), false, false, true, WebSide.Unknown));

            beam.Parts.Add(Angle(1244, 420.25, 545.25, 270, WebSide.Far));
            beam.Parts.Add(Angle(1257, 1950, 2075, 80, WebSide.Far));
            beam.Parts.Add(Angle(1258, 4050, 4175, 80, WebSide.Far, "1257"));
            beam.Parts.Add(Angle(1259, 4729.75, 4854.75, 270, WebSide.Far, "1244"));

            foreach (var left in new[] { 744.5, 1744.5, 2744.5, 3744.5, 4744.5, 5744.5 })
                beam.Parts.Add(Rib(1600 + (int)left, left, WebSide.Near));

            beam.Bolts.Add(WebGroup(201, 75, true, -84.5, 0.5, 85.5));
            beam.Bolts.Add(WebGroup(202, 5925, true, -84.5, 0.5, 85.5));
            beam.Bolts.Add(WebGroup(203, 555, false, -84.5, 0.5, 85.5));
            beam.Bolts.Add(WebGroup(204, 746.5, false, 99.5, 149.5));
            beam.Bolts.Add(WebGroup(205, 1950, false, 111.5));

            var front = View("Front", new Bounds2(5, -191.5, 5995, 191.5), beam.Parts, beam.Bolts);
            var longitudinalParts = beam.Parts.Select(ClonePart).ToList();
            var longitudinalBolts = new List<BoltInfo>
            {
                LongBolt(201, 75, 5),
                LongBolt(202, 5925, -5),
                LongBolt(203, 555, -75),
                LongBolt(204, 746.5, 184.5),
                LongBolt(205, 1950, -74.76)
            };
            foreach (var part in longitudinalParts)
            {
                if (part.IsMain)
                    part.Bounds = new Bounds2(25, -149.5, 5975, 149.5);
                else if (part.IsRib)
                    part.Bounds = new Bounds2(part.Bounds.Left, 149.5, part.Bounds.Right, 219.5);
                else if (part.IsPlate && (part.Position == "1245" || part.Position == "1246"))
                    part.Bounds = new Bounds2(part.Bounds.Left, 4.75, part.Bounds.Right, 14.75);
                else if (part.Side == WebSide.Far)
                    part.Bounds = new Bounds2(part.Bounds.Left, -149.5, part.Bounds.Right, -80);
                else
                    part.Bounds = new Bounds2(part.Bounds.Left, -149.5, part.Bounds.Right, 149.5);
                part.MinZ = part.Bounds.Bottom;
                part.MaxZ = part.Bounds.Top;
                part.HasZBounds = true;
            }

            beam.Front = front;
            beam.Longitudinal = View("Longitudinal", new Bounds2(5, -149.5, 5995, 219.5), longitudinalParts, longitudinalBolts);
            return beam;
        }

        private static BeamAssembly N1WithBottomPlate()
        {
            var beam = new BeamAssembly
            {
                Mark = "н-1",
                Profile = "I40H2_57837_2017",
                Length = 4340,
                Height = 390,
                FlangeWidth = 300,
                SheetFormat = "A3"
            };
            var main = Part(1, "н-1", beam.Profile, new Bounds2(0, 0, 4340, 390), true, false, false, WebSide.Center);
            beam.MainParts.Add(main);
            beam.Parts.Add(main);
            beam.Parts.Add(Part(20, "20", "PL10", new Bounds2(200, -10, 1800, 0), false, false, true, WebSide.Center));
            beam.Bolts.Add(WebGroup(11, 600, true, 110, 195, 280));
            beam.Front = View("Front", new Bounds2(0, -10, 4340, 390), beam.Parts, beam.Bolts);
            beam.Longitudinal = View("Longitudinal", new Bounds2(0, -150, 4340, 150), new[] { Part(1, "н-1", beam.Profile, new Bounds2(0, -150, 4340, 150), true, false, false, WebSide.Center) }, new[] { LongBolt(11, 600, 0) });
            return beam;
        }

        private static BeamAssembly ChannelWithHole()
        {
            var beam = new BeamAssembly
            {
                Mark = "ш-1",
                Profile = "[ 20П",
                Length = 1200,
                Height = 200,
                FlangeWidth = 76,
                SheetFormat = "A3"
            };
            var main = Part(1, "ш-1", "[ 20П", new Bounds2(0, 0, 1200, 200), true, false, false, WebSide.Center);
            beam.MainParts.Add(main);
            beam.Parts.Add(main);
            beam.Bolts.Add(WebGroup(10, 200, true, 80));
            beam.Front = View("Front", new Bounds2(0, 0, 1200, 200), beam.Parts, beam.Bolts);
            var longBolt = LongBolt(10, 200, 40);
            beam.Longitudinal = View("Longitudinal", new Bounds2(0, 0, 1200, 76), new[] { Part(1, "ш-1", "[ 20П", new Bounds2(0, 0, 1200, 76), true, false, false, WebSide.Center) }, new[] { longBolt });
            return beam;
        }

        private static PartInfo Angle(int id, double left, double right, double height, WebSide side, string position = null)
        {
            var part = Part(id, position ?? id.ToString(), "L125X9_8509_93", new Bounds2(left, -40, right, -40 + height), false, false, false, side);
            part.Thickness = 125;
            part.HasHeel = true;
            part.HeelX = id == 1257 || id == 1258 ? left : right;
            return part;
        }

        private static PartInfo Rib(int id, double left, WebSide side)
        {
            var part = Part(id, "1559", "PL4", new Bounds2(left, -170, left + 4, 170), false, true, true, side);
            part.Thickness = 4;
            return part;
        }

        private static PartInfo Part(int id, string position, string profile, Bounds2 bounds, bool main, bool rib, bool plate, WebSide side)
        {
            return new PartInfo
            {
                Id = id,
                Position = position,
                Profile = profile,
                Bounds = bounds,
                IsMain = main,
                IsRib = rib,
                IsPlate = plate,
                Side = side,
                Role = main ? "Main" : (rib ? "Rib" : (plate ? "Plate" : "Part"))
            };
        }

        private static PartInfo ClonePart(PartInfo part)
        {
            var clone = Part(part.Id, part.Position, part.Profile, part.Bounds, part.IsMain, part.IsRib, part.IsPlate, part.Side);
            clone.Thickness = part.Thickness;
            return clone;
        }

        private static BoltInfo WebGroup(int id, double x, bool web, params double[] ys)
        {
            var bolt = new BoltInfo
            {
                Id = id,
                Diameter = 14,
                HoleDiameter = 14,
                Count = ys.Length,
                NormalX = web ? 0 : 1,
                NormalZ = web ? 1 : 0,
                NormalKnown = true,
                FrontNormal = web ? 1 : 0,
                FrontNormalKnown = true,
                IsMainPartBolt = web,
                Side = WebSide.Center
            };
            foreach (var y in ys)
                bolt.Centers.Add(new XY(x, y));
            return bolt;
        }

        private static BoltInfo LongBolt(int id, double x, double z)
        {
            var bolt = new BoltInfo { Id = id, Diameter = 14, HoleDiameter = 14, Count = 1 };
            bolt.Centers.Add(new XY(x, z));
            return bolt;
        }

        private static ViewGeometry View(string role, Bounds2 bounds, IEnumerable<PartInfo> parts, IEnumerable<BoltInfo> bolts)
        {
            var view = new ViewGeometry { Bounds = bounds, MainPartId = 1, ViewRole = role };
            view.MainPartIds.Add(1);
            view.Parts.AddRange(parts);
            view.Bolts.AddRange(bolts);
            return view;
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
                steps.Add(Math.Abs(b - a));
            }
            return steps.ToArray();
        }
    }
}
