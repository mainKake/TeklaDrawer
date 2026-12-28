using System;
using System.Collections.Generic;

namespace TeklaDrawer.Core.Tests
{
    internal static class TestBeams
    {
        public static BeamAssembly SampleKmdBeam()
        {
            var beam = new BeamAssembly
            {
                Name = "Б1",
                Length = 4254,
                Height = 200,
                FlangeWidth = 100,
                WebThickness = 6,
                FlangeThickness = 8
            };

            var web = CreateMain(1, "1175", new Bounds2(0, 0, 4254, 200));
            beam.MainParts.Add(web);
            beam.Parts.Add(web);

            beam.Parts.Add(Plate(10, "1175", new Bounds2(0, 0, 25, 200), WebSide.Center));
            beam.Parts.Add(Plate(11, "1175", new Bounds2(4229, 0, 4254, 200), WebSide.Center));

            beam.Parts.Add(Rib(20, "1555", 1131, WebSide.Near));
            beam.Parts.Add(Rib(21, "1555", 2131, WebSide.Near));
            beam.Parts.Add(Rib(22, "1555", 3131, WebSide.Near));
            beam.Parts.Add(Rib(23, "1555", 4131, WebSide.Near));

            beam.Parts.Add(Rib(30, "1695", 1674, WebSide.Far));
            beam.Parts.Add(Rib(31, "1695", 2274, WebSide.Far));
            beam.Parts.Add(Rib(32, "1695", 3474, WebSide.Far));

            beam.Bolts.Add(Holes(100, 14, WebSide.Near, new XY(12, 70), new XY(12, 130)));
            beam.Bolts.Add(Holes(101, 14, WebSide.Far, new XY(4242, 103)));

            var view = new ViewGeometry
            {
                Bounds = new Bounds2(0, 0, 4254, 200),
                MainPartId = 1,
                ViewRole = "Front"
            };
            view.MainPartIds.Add(1);
            view.Parts.AddRange(beam.Parts);
            view.Bolts.AddRange(beam.Bolts);
            beam.Front = view;
            beam.Longitudinal = view;
            return beam;
        }

        public static BeamAssembly WeldedMultiMainBeam()
        {
            var beam = new BeamAssembly
            {
                Name = "Б2",
                Length = 4340,
                Height = 320,
                FlangeWidth = 320,
                WebThickness = 10,
                FlangeThickness = 16
            };

            beam.MainParts.Add(CreateMain(1, "1124", new Bounds2(0, 0, 4340, 320)));
            beam.MainParts.Add(CreateMain(2, "1283", new Bounds2(0, 0, 4340, 16)));
            beam.MainParts.Add(CreateMain(3, "1441", new Bounds2(0, 304, 4340, 320)));
            beam.Parts.AddRange(beam.MainParts);

            beam.Parts.Add(Rib(40, "1283", 794, WebSide.Near));
            beam.Parts.Add(Plate(41, "1243", new Bounds2(0, 0, 104, 320), WebSide.Far));
            beam.Parts.Add(Plate(42, "1244", new Bounds2(2000, 80, 2100, 240), WebSide.Far));
            beam.Bolts.Add(Holes(200, 22, WebSide.Near, new XY(50, 110), new XY(50, 160), new XY(50, 210)));

            var view = new ViewGeometry
            {
                Bounds = new Bounds2(0, 0, 4340, 320),
                MainPartId = 1,
                ViewRole = "Front"
            };
            view.MainPartIds.AddRange(new[] { 1, 2, 3 });
            view.Parts.AddRange(beam.Parts);
            view.Bolts.AddRange(beam.Bolts);
            beam.Front = view;
            beam.Longitudinal = view;
            return beam;
        }

        public static BeamAssembly ChannelI3()
        {
            var beam = new BeamAssembly
            {
                Name = "и-3",
                Mark = "и-3",
                Profile = "[ 20П",
                Length = 2310,
                Height = 200,
                FlangeWidth = 76,
                SheetFormat = "A3"
            };

            var web = CreateMain(1, "и-3", new Bounds2(0, 0, 2310, 200));
            web.Profile = "[ 20П";
            beam.MainParts.Add(web);
            beam.Parts.Add(web);
            beam.Parts.Add(Plate(10, "1284", new Bounds2(0, 0, 10, 200), WebSide.Center));
            beam.Parts.Add(Plate(11, "1284", new Bounds2(2300, 0, 2310, 200), WebSide.Center));
            beam.Bolts.Add(Holes(100, 14, WebSide.Near, new XY(40, 60), new XY(40, 140)));
            beam.Bolts.Add(Holes(101, 14, WebSide.Far, new XY(2270, 100)));

            var front = new ViewGeometry
            {
                Bounds = new Bounds2(0, 0, 2310, 200),
                MainPartId = 1,
                ViewRole = "Front"
            };
            front.MainPartIds.Add(1);
            front.Parts.AddRange(beam.Parts);
            front.Bolts.AddRange(beam.Bolts);

            var longitudinal = new ViewGeometry
            {
                Bounds = new Bounds2(0, 0, 2310, 76),
                MainPartId = 1,
                ViewRole = "Longitudinal"
            };
            longitudinal.MainPartIds.Add(1);
            longitudinal.Parts.Add(CreateMain(1, "и-3", new Bounds2(0, 0, 2310, 76)));
            longitudinal.Bolts.Add(Holes(100, 14, WebSide.Near, new XY(40, 20), new XY(40, 50)));

            beam.Front = front;
            beam.Longitudinal = longitudinal;
            return beam;
        }

        public static ViewGeometry SampleView()
        {
            return SampleKmdBeam().Front;
        }

        public static BeamAssembly ShortBeamThatFitsAtScale10()
        {
            var beam = SampleKmdBeam();
            beam.Length = 1800;
            beam.Front.Bounds = new Bounds2(0, 0, 1800, 200);
            beam.Longitudinal.Bounds = beam.Front.Bounds;
            foreach (var part in beam.Parts)
            {
                if (part.IsMain)
                    part.Bounds = new Bounds2(0, 0, 1800, 200);
                else if (part.Bounds.Valid && part.Bounds.Right > 1800)
                    part.Bounds = new Bounds2(Math.Min(part.Bounds.Left, 1775), part.Bounds.Bottom, 1800, part.Bounds.Top);
            }
            foreach (var bolt in beam.Bolts)
            {
                for (int i = 0; i < bolt.Centers.Count; i++)
                {
                    if (bolt.Centers[i].X > 1800)
                        bolt.Centers[i] = new XY(1788, bolt.Centers[i].Y);
                }
            }
            return beam;
        }

        public static BeamAssembly TallBeamThatNeedsLargerSheet()
        {
            var beam = SampleKmdBeam();
            beam.Length = 1800;
            beam.Height = 600;
            beam.FlangeWidth = 300;
            beam.Front.Bounds = new Bounds2(0, 0, 1800, 600);
            beam.Longitudinal.Bounds = new Bounds2(0, 0, 1800, 300);
            foreach (var part in beam.Parts)
            {
                if (part.IsMain)
                    part.Bounds = new Bounds2(0, 0, 1800, 600);
                else if (part.Bounds.Valid && part.Bounds.Right > 1800)
                    part.Bounds = new Bounds2(Math.Min(part.Bounds.Left, 1775), part.Bounds.Bottom, 1800, Math.Min(part.Bounds.Top, 600));
            }
            return beam;
        }

        public static BeamAssembly LongBeamThatNeedsShortening()
        {
            var beam = SampleKmdBeam();
            beam.Length = 18000;
            beam.Front.Bounds = new Bounds2(0, 0, 18000, 200);
            beam.Longitudinal.Bounds = beam.Front.Bounds;
            foreach (var part in beam.Parts)
            {
                if (part.IsMain)
                    part.Bounds = new Bounds2(0, 0, 18000, 200);
                else if (part.Bounds.Valid && part.Bounds.Right > 4254)
                    part.Bounds = new Bounds2(part.Bounds.Left, part.Bounds.Bottom, 18000, part.Bounds.Top);
                else if (part.IsPlate && part.Bounds.Left > 4000)
                    part.Bounds = new Bounds2(17975, part.Bounds.Bottom, 18000, part.Bounds.Top);
            }
            return beam;
        }

        private static PartInfo CreateMain(int id, string position, Bounds2 bounds)
        {
            return new PartInfo
            {
                Id = id,
                Position = position,
                Bounds = bounds,
                IsMain = true,
                Side = WebSide.Center,
                Role = "Main"
            };
        }

        private static PartInfo Rib(int id, string position, double x, WebSide side)
        {
            return new PartInfo
            {
                Id = id,
                Position = position,
                Bounds = new Bounds2(x - 4, 8, x + 4, 192),
                IsRib = true,
                Side = side,
                Role = "Rib",
                Thickness = 8
            };
        }

        private static PartInfo Plate(int id, string position, Bounds2 bounds, WebSide side)
        {
            return new PartInfo
            {
                Id = id,
                Position = position,
                Bounds = bounds,
                IsPlate = true,
                Side = side,
                Role = "Plate",
                Thickness = bounds.Width
            };
        }

        private static BoltInfo Holes(int id, double diameter, WebSide side, params XY[] centers)
        {
            var bolt = new BoltInfo
            {
                Id = id,
                Diameter = diameter,
                Side = side,
                Count = centers.Length
            };
            bolt.Centers.AddRange(centers);
            return bolt;
        }
    }
}
