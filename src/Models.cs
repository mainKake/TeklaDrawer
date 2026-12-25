using System;
using System.Collections.Generic;

namespace TeklaDrawer
{
    public struct XY
    {
        public readonly double X, Y;
        public XY(double x, double y) { X = x; Y = y; }
        public bool IsValid { get { return !double.IsNaN(X) && !double.IsInfinity(X) && !double.IsNaN(Y) && !double.IsInfinity(Y); } }
    }

    public enum Axis { X, Y }

    public struct Bounds2
    {
        public readonly double Left, Bottom, Right, Top;
        public Bounds2(double l, double b, double r, double t) { Left = l; Bottom = b; Right = r; Top = t; }
        public double Width { get { return Right - Left; } }
        public double Height { get { return Top - Bottom; } }
        public bool Valid { get { return Width > 0 && Height > 0; } }
    }

    public sealed class PartInfo
    {
        public int Id;
        public string Position;
        public Bounds2 Bounds;
        public List<XY> Points = new List<XY>();
        public bool IsRib;
        public bool IsMain;
    }

    public sealed class BoltInfo
    {
        public int Id;
        public List<XY> Centers = new List<XY>();
    }

    public sealed class ViewGeometry
    {
        public Bounds2 Bounds;
        public List<PartInfo> Parts = new List<PartInfo>();
        public List<BoltInfo> Bolts = new List<BoltInfo>();
        public int MainPartId;
    }

    public sealed class DimensionRow
    {
        public Axis Axis;
        public List<XY> Points = new List<XY>();
        public double Offset;
        public string Kind;
    }

    public sealed class SectionRequest
    {
        public double Position;
        public string Reason;
        public int Score;
    }

    public sealed class DrawingPlan
    {
        public List<DimensionRow> Dimensions = new List<DimensionRow>();
        public List<SectionRequest> Sections = new List<SectionRequest>();
        public List<string> Warnings = new List<string>();
    }
}
