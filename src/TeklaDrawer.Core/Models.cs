using System;
using System.Collections.Generic;

namespace TeklaDrawer
{
    public struct XY
    {
        public double X;
        public double Y;

        public XY(double x, double y)
        {
            X = x;
            Y = y;
        }

        public bool IsValid
        {
            get
            {
                return !double.IsNaN(X) && !double.IsInfinity(X) && !double.IsNaN(Y) && !double.IsInfinity(Y);
            }
        }
    }

    public enum Axis
    {
        X,
        Y
    }

    public enum WebSide
    {
        Unknown = 0,
        Near = 1,
        Far = 2,
        Both = 3,
        Center = 4
    }

    public enum DimensionTier
    {
        A = 0,
        B = 1,
        C = 2
    }

    public enum ReferenceKind
    {
        Face = 0,
        Axis = 1
    }

    public struct Bounds2
    {
        public double Left;
        public double Bottom;
        public double Right;
        public double Top;

        public Bounds2(double l, double b, double r, double t)
        {
            Left = l;
            Bottom = b;
            Right = r;
            Top = t;
        }

        public double Width { get { return Right - Left; } }
        public double Height { get { return Top - Bottom; } }
        public bool Valid { get { return Width > 0 && Height > 0; } }
        public double CenterX { get { return (Left + Right) * 0.5; } }
        public double CenterY { get { return (Bottom + Top) * 0.5; } }
    }

    public enum DimensionStyle
    {
        Chain = 0,
        Ordinate = 1
    }

    public sealed class PartInfo
    {
        public int Id;
        public string Position;
        public string Name;
        public string Profile;
        public string Material;
        public Bounds2 Bounds;
        public List<XY> Points = new List<XY>();
        public bool IsRib;
        public bool IsMain;
        public bool IsPlate;
        public WebSide Side;
        public string Role;
        public double Thickness;
        public double HeelX;
        public bool HasHeel;
        public double MinZ;
        public double MaxZ;
        public bool HasZBounds;
    }

    public sealed class BoltInfo
    {
        public int Id;
        public List<XY> Centers = new List<XY>();
        public double Diameter;
        public double BoltSize;
        public double HoleDiameter;
        public string HoleType;
        public int Count;
        public WebSide Side;
        public string Position;
        public double NormalX;
        public double NormalY;
        public double NormalZ;
        public bool NormalKnown;
        public double FrontNormal;
        public bool FrontNormalKnown;
        public bool IsMainPartBolt;
    }

    public sealed class ViewGeometry
    {
        public Bounds2 Bounds;
        public List<PartInfo> Parts = new List<PartInfo>();
        public List<BoltInfo> Bolts = new List<BoltInfo>();
        public int MainPartId;
        public List<int> MainPartIds = new List<int>();
        public string ViewRole;
        public double FlangeWidth;
    }

    public sealed class DimensionRow
    {
        public Axis Axis;
        public List<XY> Points = new List<XY>();
        public double Offset;
        public string Kind;
        public string ViewRole;
        public WebSide Side;
        public ReferenceKind Reference;
        public string Tier;
        public DimensionStyle Style;
        public string AttributeFile;
    }

    public sealed class SectionRequest
    {
        public double Position;
        public string Reason;
        public int Score;
        public string Signature;
        public string Label;
        public WebSide Side;
        public double SheetX;
        public double SheetY;
    }

    public sealed class HoleMark
    {
        public int Count;
        public double Diameter;
        public string Text;
        public XY Location;
        public XY LeaderStart;
        public XY Insertion;
        public int BoltId;
    }

    public sealed class ScaleChoice
    {
        public string Label;
        public double Denominator;
        public double Numerator;
    }

    public sealed class ViewShortening
    {
        public bool Applied;
        public double OriginalLength;
        public double RemainingLength;
        public double RemovedLength;
        public double BreakStart;
        public double BreakEnd;
        public string Reason;
        public bool CutParts;
        public bool SkewParts;
        public double Offset;
        public string CutPartType;
        public double MinimumLength;
    }

    public sealed class ViewPlan
    {
        public string Role;
        public string Title;
        public Bounds2 ModelBounds;
        public List<DimensionRow> Dimensions = new List<DimensionRow>();
        public List<SectionRequest> Sections = new List<SectionRequest>();
        public List<HoleMark> HoleMarks = new List<HoleMark>();
        public ViewShortening Shortening;
        public ViewPlacement Placement;
        public double ScaleDenominator;
    }

    public sealed class DrawingPlan
    {
        public List<DimensionRow> Dimensions = new List<DimensionRow>();
        public List<SectionRequest> Sections = new List<SectionRequest>();
        public List<string> Warnings = new List<string>();
        public List<HoleMark> HoleMarks = new List<HoleMark>();
        public List<ViewPlan> Views = new List<ViewPlan>();
        public List<string> MainPartPositions = new List<string>();
        public ScaleChoice Scale;
        public string SheetFormat;
        public bool ShorteningApplied;
        public ViewShortening Shortening;
        public string RulesName;
        public SheetRect FreeArea;
        public double SheetWidthMm;
        public double SheetHeightMm;
        public bool ViewsInsideFreeArea;
    }

    public sealed class BeamAssembly
    {
        public string Name;
        public string Mark;
        public string Profile;
        public string SheetFormat;
        public double Length;
        public double MainPartLength;
        public double Height;
        public double FlangeWidth;
        public double WebThickness;
        public double FlangeThickness;
        public ViewGeometry Front;
        public ViewGeometry Longitudinal;
        public List<PartInfo> MainParts = new List<PartInfo>();
        public List<PartInfo> Parts = new List<PartInfo>();
        public List<BoltInfo> Bolts = new List<BoltInfo>();

        public static BeamAssembly FromView(ViewGeometry view)
        {
            if (view == null) throw new ArgumentNullException("view");

            var beam = new BeamAssembly();
            beam.Front = view;
            beam.Longitudinal = view;
            beam.Parts = view.Parts ?? new List<PartInfo>();
            beam.Bolts = view.Bolts ?? new List<BoltInfo>();
            beam.Length = view.Bounds.Valid ? view.Bounds.Width : 0;
            beam.MainPartLength = beam.Length;
            beam.Height = view.Bounds.Valid ? view.Bounds.Height : 0;
            beam.FlangeWidth = view.FlangeWidth > 0 ? view.FlangeWidth : 0;

            if (view.Parts != null)
            {
                foreach (var part in view.Parts)
                {
                    if (part != null && part.IsMain)
                        beam.MainParts.Add(part);
                }
            }

            if (beam.MainParts.Count == 0 && view.MainPartId != 0 && view.Parts != null)
            {
                foreach (var part in view.Parts)
                {
                    if (part != null && part.Id == view.MainPartId)
                    {
                        part.IsMain = true;
                        beam.MainParts.Add(part);
                    }
                }
            }

            return beam;
        }
    }
}
